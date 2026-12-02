using System.Globalization;
using System.Text.Json;

namespace CommerceManager.Infrastructure.Integrations.TSoft;

public sealed record TSoftDelivery(
    string OrderCode,
    string Status,
    bool IsCancelled,
    string Name,
    string Phone,
    string Address,
    string City,
    string Town);

/// <summary>Tek bir T-Soft siparişinin teslimat bilgisini sipariş koduyla bulur.</summary>
public sealed class TSoftOrderLookup(TSoftClient client)
{
    public async Task<TSoftDelivery?> FindAsync(
        string orderCode,
        CancellationToken cancellationToken)
    {
        var token = await client.LoginAsync(cancellationToken);

        for (var start = 0; start < 1000; start += 50)
        {
            using var page = await client.PostAsync(
                "order2/getOrders",
                token,
                new Dictionary<string, string>
                {
                    ["start"] = start.ToString(CultureInfo.InvariantCulture),
                    ["limit"] = "50"
                },
                cancellationToken);

            if (!page.RootElement.TryGetProperty("data", out var data) ||
                data.ValueKind != JsonValueKind.Array ||
                data.GetArrayLength() == 0)
                return null;

            foreach (var item in data.EnumerateArray())
            {
                var code = Text(item, "OrderCode");
                if (!string.Equals(code, orderCode, StringComparison.OrdinalIgnoreCase))
                    continue;

                var status = Text(item, "OrderStatus") ?? "Bilinmiyor";
                var neighbourhood = Text(item, "DeliveryNeighbourhood");
                var address = Text(item, "DeliveryAddress") ?? "";
                if (neighbourhood is not null &&
                    !address.Contains(neighbourhood, StringComparison.OrdinalIgnoreCase))
                    address = $"{neighbourhood} {address}".Trim();

                return new TSoftDelivery(
                    code!,
                    status,
                    status.Contains("iptal", StringComparison.OrdinalIgnoreCase),
                    Text(item, "DeliveryName") ?? Text(item, "CustomerName") ?? "",
                    Text(item, "DeliveryMobile") ?? Text(item, "DeliveryTel") ??
                        Text(item, "CustomerPhone") ?? "",
                    address,
                    Text(item, "DeliveryCity") ?? "",
                    Text(item, "DeliveryTown") ?? "");
            }

            if (data.GetArrayLength() < 50)
                return null;
        }

        return null;
    }

    private static string? Text(JsonElement item, string name)
    {
        if (!item.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            return null;
        var text = value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString();
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }
}
