using CommerceManager.Infrastructure.Integrations.Aras;

namespace CommerceManager.Api.Cargo;

/// <summary>
/// Aras takip numarasını bekleyen gönderileri sorgular; numara gelince (istenirse) T-Soft'ta siparişi
/// "Kargoya verildi" yapar, böylece T-Soft'un mevcut SMS şablonu doğru firma/numara/bağlantıyla gider.
///
/// ÜÇ AYRI ANAHTAR, hepsi varsayılan KAPALI:
///   Aras__TrackingSync__Enabled=true   Aras'tan numara sorgular (salt okunur, güvenli)
///   Aras__TSoftSync__Enabled=true      numara gelince T-Soft'u günceller; T-Soft kendi SMS'ini gönderir
///   Aras__Sms__Enabled=true            personel T-Soft'ta "Kargoya Verildi" yapınca NetGSM'den biz SMS göndeririz
/// TSoftSync ile Sms birlikte AÇILAMAZ (müşteriye çift SMS gider); ikisi açıksa Sms çalışmaz.
/// NetGSM ayarları: Netgsm__UserCode, Netgsm__Password, Netgsm__Header
/// Ek ayarlar: Aras__TSoftCargoCode=T2 (T-Soft'taki "aras kargo" yöntem kodu),
///             Aras__TrackingSync__IntervalSeconds=600
/// </summary>
public sealed class ArasTrackingSyncWorker(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    ILogger<ArasTrackingSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(60), stoppingToken);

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
                logger.LogError(ex, "Aras takip senkron turu hata verdi.");
            }

            var seconds = int.TryParse(configuration["Aras:TrackingSync:IntervalSeconds"], out var s)
                ? Math.Clamp(s, 60, 3600) : 600;
            await Task.Delay(TimeSpan.FromSeconds(seconds), stoppingToken);
        }
    }

    private async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        if (!IsOn("Aras:TrackingSync:Enabled"))
            return;

        var notify = IsOn("Aras:TSoftSync:Enabled");
        var sms = IsOn("Aras:Sms:Enabled");
        if (notify && sms)
        {
            logger.LogWarning(
                "Aras:TSoftSync ve Aras:Sms birlikte açık; çift SMS olmaması için SMS gönderilmiyor.");
            sms = false;
        }

        using var scope = scopes.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ArasShipmentService>();
        var (refreshed, notified, smsSent) = await service.SyncAsync(notify, sms, cancellationToken);

        if (refreshed > 0 || notified > 0 || smsSent > 0)
            logger.LogInformation(
                "Aras senkron: {Refreshed} gönderi sorgulandı, {Notified} sipariş T-Soft'ta Kargoya Verildi yapıldı, {Sms} müşteri SMS'i gönderildi.",
                refreshed, notified, smsSent);
    }

    private bool IsOn(string key) =>
        string.Equals(configuration[key], "true", StringComparison.OrdinalIgnoreCase);
}
