using System.Text.Json;

namespace CommerceManager.Infrastructure.Integrations.TSoft;

public sealed record TSoftUpdateResult(bool Success, string Message);

/// <summary>
/// T-Soft REST1 order2/updateOrderStatusAsSentToCargo: siparişi "Kargoya verildi" durumuna
/// çeker ve kargo yöntemi + takip bilgisini yazar. T-Soft'un "Kargoya Verildi" bildirimi
/// (SMS/e-posta) bu geçişte gönderilir.
/// </summary>
public sealed class TSoftOrderUpdater(TSoftClient client)
{
    public async Task<TSoftUpdateResult> MarkSentToCargoAsync(
        string orderCode,
        string cargoCode,
        string trackingNumber,
        string trackingUrl,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Serialize(new[]
        {
            new
            {
                OrderCode = orderCode,
                CargoCode = cargoCode,
                CargoTrackingCode = trackingNumber,
                Shipment = new
                {
                    CargoKey = trackingNumber,
                    CargoTrackingNo = trackingNumber,
                    CargoTrackingUrl = trackingUrl,
                    BarcodeLink = trackingUrl
                }
            }
        });

        var token = await client.LoginAsync(cancellationToken);
        using var doc = await client.PostAsync(
            "order2/updateOrderStatusAsSentToCargo",
            token,
            new Dictionary<string, string> { ["data"] = payload },
            cancellationToken);

        var root = doc.RootElement;
        var success = root.TryGetProperty("success", out var s) &&
                      (s.ValueKind == JsonValueKind.True ||
                       (s.ValueKind == JsonValueKind.String &&
                        string.Equals(s.GetString(), "true", StringComparison.OrdinalIgnoreCase)));

        // Kalem bazında başarısızlık varsa onu da yakala.
        if (success && root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            foreach (var item in data.EnumerateArray())
                if (item.ValueKind == JsonValueKind.Object &&
                    item.TryGetProperty("success", out var itemSuccess) &&
                    itemSuccess.ValueKind == JsonValueKind.False)
                    success = false;

        return new TSoftUpdateResult(success, Describe(root));
    }

    private static string Describe(JsonElement root)
    {
        // Yanıt biçimi: { success, data, message:[{code,text:[...],type}], summary }
        if (root.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Array)
        {
            var parts = new List<string>();
            foreach (var m in message.EnumerateArray())
            {
                if (m.ValueKind != JsonValueKind.Object) continue;
                if (m.TryGetProperty("text", out var text))
                {
                    if (text.ValueKind == JsonValueKind.Array)
                        parts.AddRange(text.EnumerateArray().Select(t => t.ToString()));
                    else
                        parts.Add(text.ToString());
                }
            }

            var joined = string.Join(" ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
            if (joined.Length > 0)
                return joined.Length > 400 ? joined[..400] : joined;
        }

        return "";
    }
}
