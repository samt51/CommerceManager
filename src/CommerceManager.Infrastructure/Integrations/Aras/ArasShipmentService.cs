using System.Globalization;
using CommerceManager.Domain.Cargo;
using CommerceManager.Infrastructure.Integrations.TSoft;
using CommerceManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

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
    DateTimeOffset CreatedAt);

public sealed record CargoActionResult(bool Success, string? Error, CargoShipmentView? Shipment);

public sealed record CargoLabel(
    string OrderCode,
    string ReceiverName,
    string ReceiverPhone,
    string ReceiverAddress,
    string City,
    string Town,
    IReadOnlyList<CargoLabelPiece> Pieces);

public sealed record CargoLabelPiece(int Index, string Barcode);

public sealed class ArasShipmentService(
    AppDbContext db,
    ArasCargoClient aras,
    TSoftOrderLookup tsoft)
{
    private const string Carrier = "Aras";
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
        if (!aras.IsConfigured)
            return Fail("Aras Kargo ayarları yapılmamış (Aras:ServiceUrl, UserName, Password).");

        var previous = await db.CargoShipments
            .Where(x => x.OrderCode == orderCode)
            .Select(x => x.Status)
            .ToListAsync(cancellationToken);
        if (previous.Contains(CargoShipmentStatus.Sent))
            return Fail("Bu sipariş için aktif bir Aras gönderisi var. Yeniden oluşturmadan önce iptal edin.");

        TSoftDelivery? order;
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
        if (order.IsCancelled)
            return Fail("İptal edilmiş sipariş için gönderi oluşturulamaz.");

        var now = DateTime.UtcNow;
        var stamp = now.ToString("yyMMddHHmmss", CultureInfo.InvariantCulture);
        var attempt = previous.Count;
        var integrationCode = Cut(attempt == 0 ? orderCode : $"{orderCode}-{attempt + 1}", 32);
        var waybill = $"CM{stamp}";
        var salt = Random.Shared.Next(100, 1000);

        var city = order.City.Trim().ToUpper(Tr);
        var town = order.Town.Trim().ToUpper(Tr);
        var phone = ArasCargoClient.NormalizePhone(order.Phone);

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
            Cut($"Sipariş {orderCode}", 255)), cancellationToken);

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
            Cut(result.Message, 500));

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
            s.Pieces.OrderBy(p => p.Index).Select(p => new CargoLabelPiece(p.Index, p.Barcode)).ToList());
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
        s.CreatedAt);
}
