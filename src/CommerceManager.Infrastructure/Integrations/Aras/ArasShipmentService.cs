using System.Globalization;
using CommerceManager.Domain.Cargo;
using CommerceManager.Infrastructure.Integrations.Netgsm;
using CommerceManager.Infrastructure.Integrations.TSoft;
using CommerceManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace CommerceManager.Infrastructure.Integrations.Aras;

public sealed record CargoShipmentView(
    Guid Id,
    string OrderCode,
    string Status,
    string? Message,
    string ReceiverName,
    string City,
    string Town,
    int PieceCount,
    string? TrackingNumber,
    string? LastStatus,
    decimal? CodAmount,
    string? CodCollection,
    bool IsAutomatic,
    DateTimeOffset? TSoftNotifiedAt,
    string? TSoftNotifyMessage,
    DateTimeOffset? SmsSentAt,
    string? SmsResult,
    DateTimeOffset CreatedAt);

public sealed record CargoActionResult(bool Success, string? Error, CargoShipmentView? Shipment);

public sealed record CargoLabel(
    string OrderCode,
    string ReceiverName,
    string ReceiverPhone,
    string ReceiverAddress,
    string City,
    string Town,
    IReadOnlyList<CargoLabelPiece> Pieces,
    decimal? CodAmount,
    string? CodCollection);

public sealed record CargoLabelPiece(int Index, string Barcode);

/// <summary>Müşteriye gösterilen asgari bilgi: alıcının adı, adresi, telefonu YOKTUR.</summary>
public sealed record PublicTracking(
    bool Found,
    string Status,
    string? TrackingNumber,
    DateTimeOffset? PreparedAt);

public sealed record PendingOrderView(
    string OrderCode,
    string Status,
    string Name,
    string Town,
    string City,
    string PaymentType,
    decimal Total,
    bool IsCashOnDelivery,
    decimal? Desi,
    string ShipmentStatus,
    Guid? ShipmentId,
    DateTimeOffset UpdatedAt);

public sealed record BulkShipmentResult(
    string OrderCode,
    bool Success,
    string? Error,
    Guid? ShipmentId);

public sealed class ArasShipmentService(
    AppDbContext db,
    ArasCargoClient aras,
    ArasTrackingClient tracking,
    TSoftOrderLookup tsoft,
    TSoftProductDesi productDesi,
    TSoftOrderUpdater tsoftUpdater,
    NetgsmClient netgsm,
    IConfiguration configuration)
{
    private const string DefaultSmsTemplate =
        "Sayin {AD}, {SIPARIS_NO} numarali siparisiniz Aras Kargo ile kargoya teslim edilmistir. " +
        "Takip No: {TAKIP_NO} Kargo takibi: {TAKIP_URL} {MARKA}";

    private const string Carrier = "Aras";
    private const int MaxAutoFailures = 5;
    private static readonly TimeSpan AutoRetryGap = TimeSpan.FromMinutes(10);
    private static readonly CultureInfo Tr = new("tr-TR");

    public async Task<IReadOnlyList<CargoShipmentView>> ListAsync(
        string orderCode,
        CancellationToken cancellationToken)
    {
        var rows = await db.CargoShipments.AsNoTracking()
            .Include(x => x.Pieces)
            .Where(x => x.OrderCode == orderCode)
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync(cancellationToken);
        return rows.Select(View).ToList();
    }

    /// <summary>Elle: kullanıcının girdiği koli sayısı, kg ve desi ile.</summary>
    public async Task<CargoActionResult> CreateAsync(
        string orderCode,
        int pieceCount,
        decimal weightPerPiece,
        decimal desiPerPiece,
        CancellationToken cancellationToken)
    {
        orderCode = (orderCode ?? "").Trim();
        if (orderCode.Length == 0 || orderCode.Length > 64)
            return Fail("Sipariş kodu geçersiz.");
        if (pieceCount is < 1 or > 20)
            return Fail("Koli sayısı 1 ile 20 arasında olmalı.");
        if (weightPerPiece <= 0 || weightPerPiece > 999)
            return Fail("Koli ağırlığı (kg) 0'dan büyük olmalı.");
        if (desiPerPiece < 0 || desiPerPiece > 999)
            return Fail("Desi 0 ile 999 arasında olmalı.");

        TSoftCargoOrder? order;
        try
        {
            order = await tsoft.FindAsync(orderCode, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            return Fail("T-Soft'tan sipariş okunamadı: " + ex.Message);
        }

        if (order is null)
            return Fail($"T-Soft'ta {orderCode} kodlu sipariş bulunamadı.");

        return await CreateCoreAsync(
            order, pieceCount, weightPerPiece, desiPerPiece, automatic: false, cancellationToken);
    }

    /// <summary>
    /// Otomatik: tek koli, desi = T-Soft ürünlerindeki desilerin (adetle çarpılmış) toplamı.
    /// Ağırlık için ürün kg'ı T-Soft'ta boş olduğundan desi değeri kullanılır.
    /// </summary>
    public async Task<CargoActionResult> CreateAutoAsync(
        TSoftCargoOrder order,
        CancellationToken cancellationToken,
        bool automatic = true)
    {
        decimal total;
        try
        {
            total = await productDesi.TotalForAsync(order.Lines, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            return Fail("Ürün desisi okunamadı: " + ex.Message);
        }

        var desi = Math.Max(1m, Math.Round(total, 2));
        return await CreateCoreAsync(order, 1, desi, desi, automatic, cancellationToken);
    }

    /// <summary>
    /// Otomatik denemeye izin var mı? Aktif ya da kullanıcının elle iptal ettiği siparişe
    /// dokunmaz; hatalı denemeleri 10 dakika arayla en fazla 5 kez tekrarlar.
    /// </summary>
    public async Task<bool> CanAutoAttemptAsync(string orderCode, CancellationToken cancellationToken)
    {
        var rows = await db.CargoShipments.AsNoTracking()
            .Where(x => x.OrderCode == orderCode)
            .Select(x => new { x.Status, x.CreatedAt })
            .ToListAsync(cancellationToken);

        if (rows.Any(x => x.Status is CargoShipmentStatus.Sent or CargoShipmentStatus.Cancelled))
            return false;

        var failed = rows.Where(x => x.Status == CargoShipmentStatus.Failed).ToList();
        if (failed.Count >= MaxAutoFailures)
            return false;

        return failed.Count == 0 ||
               DateTimeOffset.UtcNow - failed.Max(x => x.CreatedAt) >= AutoRetryGap;
    }

    private async Task<CargoActionResult> CreateCoreAsync(
        TSoftCargoOrder order,
        int pieceCount,
        decimal weightPerPiece,
        decimal desiPerPiece,
        bool automatic,
        CancellationToken cancellationToken)
    {
        if (!aras.IsConfigured)
            return Fail("Aras Kargo ayarları yapılmamış (Aras:ServiceUrl, UserName, Password).");
        if (order.IsCancelled)
            return Fail("İptal edilmiş sipariş için gönderi oluşturulamaz.");

        var orderCode = order.OrderCode;
        var previous = await db.CargoShipments
            .Where(x => x.OrderCode == orderCode)
            .Select(x => x.Status)
            .ToListAsync(cancellationToken);
        if (previous.Contains(CargoShipmentStatus.Sent))
            return Fail("Bu sipariş için aktif bir Aras gönderisi var. Yeniden oluşturmadan önce iptal edin.");

        var stamp = DateTime.UtcNow.ToString("yyMMddHHmmss", CultureInfo.InvariantCulture);
        var attempt = previous.Count;
        var integrationCode = Cut(attempt == 0 ? orderCode : $"{orderCode}-{attempt + 1}", 32);
        var waybill = $"CM{stamp}";
        var salt = Random.Shared.Next(100, 1000);

        var city = order.City.Trim().ToUpper(Tr);
        var town = order.Town.Trim().ToUpper(Tr);
        var phone = ArasCargoClient.NormalizePhone(order.Phone);

        decimal? codAmount = order.IsCashOnDelivery && order.Total > 0
            ? Math.Round(order.Total, 2)
            : null;
        var codByCard = order.CollectsByCard;

        var pieces = Enumerable.Range(1, pieceCount)
            .Select(i => new ArasPiece(
                $"{stamp}{salt}{i:00}",
                weightPerPiece,
                desiPerPiece,
                Cut($"{orderCode} koli {i}/{pieceCount}", 64)))
            .ToList();

        var result = await SafeSendAsync(new ArasShipment(
            integrationCode,
            waybill,
            null,
            order.Name,
            order.Address,
            phone,
            city,
            town,
            pieces,
            Cut($"Sipariş {orderCode}", 255),
            codAmount,
            codByCard), cancellationToken);

        // Geçici bağlantı hatasında kayıt yazma; otomatik tur bir sonraki turda yeniden dener.
        if (result.Code == "ERR")
            return Fail(result.Message);

        var shipment = CargoShipment.Create(
            Carrier,
            orderCode,
            integrationCode,
            waybill,
            Cut(order.Name, 100),
            phone,
            Cut(order.Address, 250),
            Cut(city, 40),
            Cut(town, 40),
            result.Success,
            Cut(result.Code, 20),
            Cut(result.Message, 500),
            codAmount,
            codAmount is null ? null : codByCard ? "Kredi Kartı" : "Nakit",
            automatic);

        for (var i = 0; i < pieces.Count; i++)
            shipment.AddPiece(i + 1, pieces[i].Barcode, pieces[i].Weight, pieces[i].Desi);

        db.CargoShipments.Add(shipment);
        await db.SaveChangesAsync(cancellationToken);

        return result.Success
            ? new CargoActionResult(true, null, View(shipment))
            : new CargoActionResult(false,
                $"Aras gönderiyi reddetti ({result.Code}): {result.Message}", View(shipment));
    }

    public async Task<CargoActionResult> CancelAsync(
        Guid id,
        CancellationToken cancellationToken)
    {
        var shipment = await db.CargoShipments
            .Include(x => x.Pieces)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (shipment is null)
            return Fail("Gönderi bulunamadı.");
        if (shipment.Status != CargoShipmentStatus.Sent)
            return Fail("Yalnızca Aras'a iletilmiş gönderiler iptal edilebilir.");

        ArasResult result;
        try
        {
            result = await aras.CancelAsync(shipment.IntegrationCode, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException
                                       or TaskCanceledException)
        {
            return Fail("Aras'a ulaşılamadı: " + ex.Message);
        }

        if (!result.Success)
            return Fail($"Aras iptal etmedi ({result.Code}): {result.Message}");

        shipment.MarkCancelled(Cut(result.Code, 20), Cut(result.Message, 500));
        await db.SaveChangesAsync(cancellationToken);
        return new CargoActionResult(true, null, View(shipment));
    }

    public async Task<CargoActionResult> RefreshAsync(
        Guid id,
        CancellationToken cancellationToken)
    {
        var shipment = await db.CargoShipments
            .Include(x => x.Pieces)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (shipment is null)
            return Fail("Gönderi bulunamadı.");
        if (shipment.Status != CargoShipmentStatus.Sent)
            return Fail("Yalnızca Aras'a iletilmiş gönderilerin durumu sorgulanabilir.");
        if (!tracking.IsConfigured)
            return Fail("Aras sorgulama ayarları yapılmamış (Aras:QueryUrl, QueryUserName, QueryPassword, CustomerCode).");

        ArasTracking result;
        try
        {
            result = await tracking.QueryAsync(shipment.IntegrationCode, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException
                                       or TaskCanceledException)
        {
            return Fail("Aras sorgulama servisine ulaşılamadı: " + ex.Message);
        }

        var status = result.Found
            ? result.StatusText ?? "Durum bilgisi yok"
            : "Aras şubesi henüz irsaliye kesmedi";
        if (result.Found && !string.IsNullOrWhiteSpace(result.DeliveredAt))
            status = $"{status} ({result.DeliveredAt})";

        shipment.ApplyTracking(Cut(result.TrackingNumber, 64), Cut(status, 200));
        await db.SaveChangesAsync(cancellationToken);
        return new CargoActionResult(true, null, View(shipment));
    }

    /// <summary>
    /// Kargo bekleyen siparişler: verilen T-Soft durumlarında, iptal olmayan ve takip kodu boş olanlar.
    /// Aras gönderisi varsa durumuyla birlikte gelir.
    /// </summary>
    public async Task<IReadOnlyList<PendingOrderView>> ListPendingAsync(
        IReadOnlyCollection<string> statusIds,
        int max,
        CancellationToken cancellationToken)
    {
        var orders = await tsoft.ListRecentAsync(max, cancellationToken);
        var pending = orders
            .Where(o => statusIds.Contains(o.StatusId) &&
                        !o.IsCancelled &&
                        string.IsNullOrWhiteSpace(o.CargoTrackingCode))
            .ToList();

        var codes = pending.Select(o => o.OrderCode).ToList();
        var shipments = await db.CargoShipments.AsNoTracking()
            .Where(x => codes.Contains(x.OrderCode))
            .Select(x => new { x.OrderCode, x.Id, x.Status, x.CreatedAt })
            .ToListAsync(cancellationToken);

        var result = new List<PendingOrderView>();
        foreach (var o in pending)
        {
            decimal? desi = null;
            try
            {
                desi = Math.Max(1m, Math.Round(
                    await productDesi.TotalForAsync(o.Lines, cancellationToken), 2));
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
            {
                // desi gösterilemezse satır yine listelenir
            }

            // Aktif (Sent) varsa o, yoksa en son kayıt
            var rows = shipments.Where(s => s.OrderCode == o.OrderCode).ToList();
            var active = rows.FirstOrDefault(s => s.Status == CargoShipmentStatus.Sent)
                         ?? rows.OrderByDescending(s => s.CreatedAt).FirstOrDefault();

            result.Add(new PendingOrderView(
                o.OrderCode, o.Status, o.Name, o.Town, o.City, o.PaymentType, o.Total,
                o.IsCashOnDelivery, desi,
                active?.Status.ToString() ?? "",
                active?.Id,
                o.UpdatedAt));
        }

        return result;
    }

    /// <summary>Seçilen siparişler için tek koli, T-Soft desisiyle gönderi açar (elle toplu).</summary>
    public async Task<IReadOnlyList<BulkShipmentResult>> CreateBulkAsync(
        IReadOnlyCollection<string> orderCodes,
        CancellationToken cancellationToken)
    {
        var codes = orderCodes.Select(c => (c ?? "").Trim())
            .Where(c => c.Length > 0).Distinct().Take(50).ToList();
        var results = new List<BulkShipmentResult>();
        if (codes.Count == 0)
            return results;

        IReadOnlyList<TSoftCargoOrder> orders;
        try
        {
            orders = await tsoft.ListRecentAsync(500, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            return codes.Select(c => new BulkShipmentResult(
                c, false, "T-Soft'tan siparişler okunamadı: " + ex.Message, null)).ToList();
        }

        foreach (var code in codes)
        {
            var order = orders.FirstOrDefault(o =>
                string.Equals(o.OrderCode, code, StringComparison.OrdinalIgnoreCase));
            if (order is null)
            {
                results.Add(new BulkShipmentResult(code, false, "T-Soft'ta bulunamadı.", null));
                continue;
            }

            var r = await CreateAutoAsync(order, cancellationToken, automatic: false);
            results.Add(new BulkShipmentResult(code, r.Success, r.Error, r.Shipment?.Id));
        }

        return results;
    }

    public async Task<IReadOnlyList<CargoLabel>> LabelsAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
    {
        var rows = await db.CargoShipments.AsNoTracking()
            .Include(x => x.Pieces)
            .Where(x => ids.Contains(x.Id) && x.Status == CargoShipmentStatus.Sent)
            .OrderBy(x => x.CreatedAt)
            .ToListAsync(cancellationToken);

        return rows.Select(s => new CargoLabel(
            s.OrderCode, s.ReceiverName, s.ReceiverPhone, s.ReceiverAddress,
            s.ReceiverCity, s.ReceiverTown,
            s.Pieces.OrderBy(p => p.Index)
                .Select(p => new CargoLabelPiece(p.Index, p.Barcode)).ToList(),
            s.CodAmount,
            s.CodCollection)).ToList();
    }

    /// <summary>
    /// Herkese açık takip: yalnızca durum ve Aras takip numarası döner. Aras'a en fazla
    /// 10 dakikada bir sorulur (sorgulama hesabı tanımlıysa).
    /// </summary>
    public async Task<PublicTracking> TrackPublicAsync(
        string orderCode,
        CancellationToken cancellationToken)
    {
        orderCode = (orderCode ?? "").Trim();
        if (orderCode.Length is 0 or > 64)
            return new PublicTracking(false, "", null, null);

        var shipment = await db.CargoShipments
            .Include(x => x.Pieces)
            .Where(x => x.OrderCode == orderCode && x.Status == CargoShipmentStatus.Sent)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (shipment is null)
            return new PublicTracking(false, "", null, null);

        var stale = shipment.LastCheckedAt is null ||
                    DateTimeOffset.UtcNow - shipment.LastCheckedAt > TimeSpan.FromMinutes(10);
        if (stale && tracking.IsConfigured)
            await RefreshAsync(shipment.Id, cancellationToken); // hata olursa mevcut bilgiyle devam

        var status = !string.IsNullOrWhiteSpace(shipment.LastStatus)
            ? shipment.LastStatus!
            : "Kargonuz hazırlandı. Aras Kargo şubesi paketi teslim aldığında durum burada görünecek.";

        return new PublicTracking(true, status, shipment.TrackingNumber, shipment.CreatedAt);
    }

    /// <summary>
    /// Siparişi T-Soft'ta "Kargoya verildi" yapar ve Aras takip bilgisini yazar; T-Soft'un
    /// "Kargoya Verildi" SMS'i bu geçişte gider. Aras takip numarası oluşmadan yapılamaz.
    /// </summary>
    public async Task<CargoActionResult> NotifyTSoftAsync(
        Guid id,
        CancellationToken cancellationToken)
    {
        var shipment = await db.CargoShipments
            .Include(x => x.Pieces)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (shipment is null)
            return Fail("Gönderi bulunamadı.");
        if (shipment.Status != CargoShipmentStatus.Sent)
            return Fail("Yalnızca Aras'a iletilmiş gönderiler T-Soft'a bildirilebilir.");
        if (string.IsNullOrWhiteSpace(shipment.TrackingNumber))
            return Fail("Aras takip numarası henüz oluşmadı. Şube irsaliye kesince 'Durumu yenile' ile numarayı alın.");
        if (shipment.TSoftNotifiedAt is not null)
            return Fail("Bu gönderi T-Soft'a zaten bildirildi.");

        TSoftCargoOrder? order;
        try
        {
            order = (await tsoft.ListRecentAsync(400, cancellationToken))
                .FirstOrDefault(o => string.Equals(
                    o.OrderCode, shipment.OrderCode, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            return Fail("T-Soft'tan sipariş okunamadı: " + ex.Message);
        }

        if (order is null)
            return Fail($"T-Soft'ta {shipment.OrderCode} kodlu sipariş bulunamadı.");

        // Zaten kargoya verilmiş / teslim edilmişse yeniden bildirme (çift SMS olmasın).
        if (order.StatusId is "6" or "8")
        {
            shipment.RecordTSoftNotify(true,
                $"Sipariş T-Soft'ta zaten '{order.Status}' durumunda; yeniden bildirilmedi.");
            await db.SaveChangesAsync(cancellationToken);
            return new CargoActionResult(true, null, View(shipment));
        }

        var cargoCode = configuration["Aras:TSoftCargoCode"] is { Length: > 0 } c ? c : "T2";
        var trackingUrl =
            $"https://kargotakip.araskargo.com.tr/mainpage.aspx?code={Uri.EscapeDataString(shipment.TrackingNumber)}";

        TSoftUpdateResult result;
        try
        {
            result = await tsoftUpdater.MarkSentToCargoAsync(
                shipment.OrderCode, cargoCode, shipment.TrackingNumber, trackingUrl, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException
                                       or TaskCanceledException)
        {
            shipment.RecordTSoftNotify(false, "T-Soft'a ulaşılamadı: " + ex.Message);
            await db.SaveChangesAsync(cancellationToken);
            return Fail("T-Soft'a ulaşılamadı: " + ex.Message);
        }

        shipment.RecordTSoftNotify(result.Success, result.Message);
        await db.SaveChangesAsync(cancellationToken);

        return result.Success
            ? new CargoActionResult(true, null, View(shipment))
            : Fail("T-Soft güncellemeyi kabul etmedi" +
                   (string.IsNullOrWhiteSpace(result.Message) ? "." : ": " + result.Message));
    }

    /// <summary>
    /// Arka plan turu: takip numarası henüz gelmemiş gönderileri Aras'tan sorgular (en sık 4 dakikada
    /// bir), numara gelmiş ve T-Soft'a bildirilmemiş olanları (en çok 5 deneme) bildirir.
    /// </summary>
    public async Task<(int Refreshed, int Notified, int SmsSent)> SyncAsync(
        bool notifyTSoft,
        bool sendSms,
        CancellationToken cancellationToken)
    {
        var since = DateTimeOffset.UtcNow.AddDays(-14);
        // Tur aralığı (Aras:TrackingSync:IntervalSeconds, varsayılan 10 dk) kısaltılırsa her turda sorulabilsin diye 4 dk.
        var staleBefore = DateTimeOffset.UtcNow.AddMinutes(-4);

        var rows = await db.CargoShipments.AsNoTracking()
            .Where(x => x.Status == CargoShipmentStatus.Sent && x.CreatedAt >= since &&
                        (x.TrackingNumber == null ||
                         (x.TSoftNotifiedAt == null && x.TSoftNotifyAttempts < 5)))
            .Select(x => new { x.Id, x.TrackingNumber, x.LastCheckedAt, x.TSoftNotifiedAt })
            .ToListAsync(cancellationToken);

        int refreshed = 0, notified = 0;
        foreach (var row in rows)
        {
            var hasTracking = !string.IsNullOrWhiteSpace(row.TrackingNumber);

            if (!hasTracking && tracking.IsConfigured &&
                (row.LastCheckedAt is null || row.LastCheckedAt < staleBefore))
            {
                var r = await RefreshAsync(row.Id, cancellationToken);
                if (r.Success)
                {
                    refreshed++;
                    hasTracking = !string.IsNullOrWhiteSpace(r.Shipment?.TrackingNumber);
                }
            }

            if (notifyTSoft && hasTracking && row.TSoftNotifiedAt is null)
            {
                var n = await NotifyTSoftAsync(row.Id, cancellationToken);
                if (n.Success)
                    notified++;
            }
        }

        var smsSent = sendSms ? await SendPendingSmsAsync(since, cancellationToken) : 0;
        return (refreshed, notified, smsSent);
    }

    /// <summary>
    /// Takip numarası oluşmuş gönderilerden, T-Soft'ta sipariş "Kargoya Verildi" (6) durumundakilere
    /// müşteri SMS'i gönderir. Teslim edilmiş ya da iptal edilmiş siparişlere göndermez.
    /// </summary>
    private async Task<int> SendPendingSmsAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        var pending = await db.CargoShipments
            .Where(x => x.Status == CargoShipmentStatus.Sent && x.CreatedAt >= since &&
                        x.TrackingNumber != null && x.SmsSentAt == null && x.SmsAttempts < 5)
            .ToListAsync(cancellationToken);
        if (pending.Count == 0)
            return 0;

        IReadOnlyList<TSoftCargoOrder> orders;
        try
        {
            orders = await tsoft.ListRecentAsync(400, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            return 0;
        }

        var sent = 0;
        foreach (var shipment in pending)
        {
            var order = orders.FirstOrDefault(o => string.Equals(
                o.OrderCode, shipment.OrderCode, StringComparison.OrdinalIgnoreCase));
            if (order is null)
                continue;

            if (order.IsCancelled || order.StatusId == "8")
            {
                shipment.SkipSms("Sipariş teslim edilmiş ya da iptal; SMS gönderilmedi.");
                await db.SaveChangesAsync(cancellationToken);
                continue;
            }

            if (order.StatusId != "6")
                continue; // personel henüz "Kargoya Verildi" yapmadı

            var (success, message) = await TrySendSmsAsync(shipment, order, cancellationToken);
            shipment.RecordSms(success, message);
            await db.SaveChangesAsync(cancellationToken);
            if (success)
                sent++;
        }

        return sent;
    }

    private async Task<(bool Success, string Message)> TrySendSmsAsync(
        CargoShipment shipment,
        TSoftCargoOrder order,
        CancellationToken cancellationToken)
    {
        if (!netgsm.IsConfigured)
            return (false, "NetGSM ayarları yapılmamış (Netgsm:UserCode, Password, Header).");

        var phone = ArasCargoClient.NormalizePhone(order.Phone);
        if (phone.Length != 10 || phone[0] != '5')
            return (false, "Alıcı telefonu bir cep telefonu değil; SMS gönderilemedi.");

        var template = configuration["Aras:Sms:Template"] is { Length: > 0 } t ? t : DefaultSmsTemplate;
        var brand = configuration["Aras:Sms:Brand"] is { Length: > 0 } b ? b : "Zegpar Home";
        var trackingUrl =
            $"https://kargotakip.araskargo.com.tr/mainpage.aspx?code={Uri.EscapeDataString(shipment.TrackingNumber!)}";

        var message = template
            .Replace("{AD}", order.Name.Trim())
            .Replace("{SIPARIS_NO}", shipment.OrderCode)
            .Replace("{TAKIP_NO}", shipment.TrackingNumber)
            .Replace("{TAKIP_URL}", trackingUrl)
            .Replace("{MARKA}", brand);

        try
        {
            var result = await netgsm.SendAsync(phone, message, cancellationToken);
            return result.Success
                ? (true, "Gönderildi")
                : (false, $"NetGSM reddetti ({result.Code}): {result.Message}");
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException
                                       or TaskCanceledException)
        {
            return (false, "NetGSM'e ulaşılamadı: " + ex.Message);
        }
    }

    /// <summary>Elle: müşteriye Aras takip SMS'ini şimdi gönderir (durum kontrolü yapmaz).</summary>
    public async Task<CargoActionResult> SendCustomerSmsAsync(
        Guid id,
        CancellationToken cancellationToken)
    {
        var shipment = await db.CargoShipments
            .Include(x => x.Pieces)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (shipment is null)
            return Fail("Gönderi bulunamadı.");
        if (shipment.Status != CargoShipmentStatus.Sent)
            return Fail("Yalnızca Aras'a iletilmiş gönderiler için SMS gönderilebilir.");
        if (string.IsNullOrWhiteSpace(shipment.TrackingNumber))
            return Fail("Aras takip numarası henüz oluşmadı. Şube irsaliye kesince 'Durumu yenile' ile numarayı alın.");
        if (shipment.SmsSentAt is not null)
            return Fail("Bu gönderi için müşteriye SMS zaten gönderildi.");

        TSoftCargoOrder? order;
        try
        {
            order = (await tsoft.ListRecentAsync(400, cancellationToken))
                .FirstOrDefault(o => string.Equals(
                    o.OrderCode, shipment.OrderCode, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            return Fail("T-Soft'tan sipariş okunamadı: " + ex.Message);
        }

        if (order is null)
            return Fail($"T-Soft'ta {shipment.OrderCode} kodlu sipariş bulunamadı.");

        var (success, message) = await TrySendSmsAsync(shipment, order, cancellationToken);
        shipment.RecordSms(success, message);
        await db.SaveChangesAsync(cancellationToken);

        return success
            ? new CargoActionResult(true, null, View(shipment))
            : Fail(message);
    }

    public async Task<CargoLabel?> LabelAsync(Guid id, CancellationToken cancellationToken)
    {
        var s = await db.CargoShipments.AsNoTracking()
            .Include(x => x.Pieces)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (s is null || s.Status != CargoShipmentStatus.Sent)
            return null;

        return new CargoLabel(
            s.OrderCode, s.ReceiverName, s.ReceiverPhone, s.ReceiverAddress,
            s.ReceiverCity, s.ReceiverTown,
            s.Pieces.OrderBy(p => p.Index)
                .Select(p => new CargoLabelPiece(p.Index, p.Barcode)).ToList(),
            s.CodAmount,
            s.CodCollection);
    }

    private async Task<ArasResult> SafeSendAsync(
        ArasShipment shipment,
        CancellationToken cancellationToken)
    {
        try
        {
            return await aras.SetOrderAsync(shipment, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException
                                       or TaskCanceledException)
        {
            return new ArasResult(false, "ERR", "Aras'a ulaşılamadı: " + ex.Message);
        }
    }

    private static CargoActionResult Fail(string error) => new(false, error, null);

    private static string Cut(string? value, int max)
    {
        value = (value ?? "").Trim();
        return value.Length <= max ? value : value[..max];
    }

    private static CargoShipmentView View(CargoShipment s) => new(
        s.Id,
        s.OrderCode,
        s.Status.ToString(),
        s.ResultMessage,
        s.ReceiverName,
        s.ReceiverCity,
        s.ReceiverTown,
        s.Pieces.Count,
        s.TrackingNumber,
        s.LastStatus,
        s.CodAmount,
        s.CodCollection,
        s.IsAutomatic,
        s.TSoftNotifiedAt,
        s.TSoftNotifyMessage,
        s.SmsSentAt,
        s.SmsResult,
        s.CreatedAt);
}
