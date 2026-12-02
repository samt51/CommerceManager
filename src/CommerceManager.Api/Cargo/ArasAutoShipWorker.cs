using System.Globalization;
using CommerceManager.Infrastructure.Integrations.Aras;
using CommerceManager.Infrastructure.Integrations.TSoft;

namespace CommerceManager.Api.Cargo;

/// <summary>
/// T-Soft'ta bir sipariş "Kargo Hazır" (id 5) durumuna geçince Aras gönderisi açar. Son müşteri kargo
/// seçmez, tüm siparişler Aras ile gider; T-Soft'taki kargo firması alanı bilerek yok sayılır.
///
/// Varsayılan olarak KAPALI. Açmak için:
///   Aras__AutoShip__Enabled=true
///   Aras__AutoShip__Since=2026-12-03T09:00:00+03:00   (bu andan önce güncellenen siparişlere dokunmaz)
/// İsteğe bağlı:
///   Aras__AutoShip__IntervalSeconds=120
///   Aras__AutoShip__TriggerStatusIds=5                (T-Soft durum id'leri, virgülle; 5=Kargo Hazır varsayılan, 6=Kargoya Verildi)
///   Aras__AutoShip__RequireArasCargo=false            (true: T-Soft'ta kargo firması Aras olmalı)
///   Aras__AutoShip__MaxOrders=100
///
/// Ek güvenceler: takip kodu zaten dolu (başka kargoyla gitmiş), iptal edilmiş, aktif veya elle
/// iptal edilmiş siparişe dokunmaz.
/// </summary>
public sealed class ArasAutoShipWorker(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    ILogger<ArasAutoShipWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Aras otomatik gönderi turu hata verdi.");
            }

            var seconds = int.TryParse(configuration["Aras:AutoShip:IntervalSeconds"],
                out var s) ? Math.Clamp(s, 30, 3600) : 120;
            await Task.Delay(TimeSpan.FromSeconds(seconds), stoppingToken);
        }
    }

    private async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        if (!string.Equals(configuration["Aras:AutoShip:Enabled"], "true",
                StringComparison.OrdinalIgnoreCase))
            return;

        if (!DateTimeOffset.TryParse(configuration["Aras:AutoShip:Since"],
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var since))
        {
            logger.LogWarning(
                "Aras otomatik gönderi açık ama Aras:AutoShip:Since tanımlı değil; çalışmıyor.");
            return;
        }

        var triggerStatuses = (configuration["Aras:AutoShip:TriggerStatusIds"] is { Length: > 0 } t ? t : "5")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var requireAras = string.Equals(configuration["Aras:AutoShip:RequireArasCargo"], "true",
            StringComparison.OrdinalIgnoreCase);
        var max = int.TryParse(configuration["Aras:AutoShip:MaxOrders"], out var m)
            ? Math.Clamp(m, 50, 500) : 100;

        using var scope = scopes.CreateScope();
        var aras = scope.ServiceProvider.GetRequiredService<ArasCargoClient>();
        if (!aras.IsConfigured)
        {
            logger.LogWarning("Aras otomatik gönderi açık ama Aras ayarları eksik.");
            return;
        }

        var lookup = scope.ServiceProvider.GetRequiredService<TSoftOrderLookup>();
        var shipments = scope.ServiceProvider.GetRequiredService<ArasShipmentService>();

        IReadOnlyList<TSoftCargoOrder> orders;
        try
        {
            orders = await lookup.ListRecentAsync(max, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            logger.LogWarning("T-Soft siparişleri okunamadı: {Message}", ex.Message);
            return;
        }

        var candidates = orders.Where(o =>
            triggerStatuses.Contains(o.StatusId) &&
            !o.IsCancelled &&
            o.UpdatedAt >= since &&
            string.IsNullOrWhiteSpace(o.CargoTrackingCode) &&
            (!requireAras || o.CargoName.Contains("aras", StringComparison.OrdinalIgnoreCase)))
            .ToList();

        foreach (var order in candidates)
        {
            if (!await shipments.CanAutoAttemptAsync(order.OrderCode, cancellationToken))
                continue;

            var result = await shipments.CreateAutoAsync(order, cancellationToken);
            if (result.Success)
                logger.LogInformation("Aras gönderisi açıldı: sipariş {OrderCode}.", order.OrderCode);
            else
                logger.LogWarning("Aras gönderisi açılamadı: sipariş {OrderCode}: {Error}",
                    order.OrderCode, result.Error);
        }
    }
}
