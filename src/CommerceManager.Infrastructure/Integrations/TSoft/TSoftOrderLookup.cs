using System.Globalization;
using System.Text.Json;

namespace CommerceManager.Infrastructure.Integrations.TSoft;

public sealed record TSoftOrderLine(string ProductId, int Quantity);

public sealed record TSoftCargoOrder(
    string OrderCode,
    string StatusId,
    string Status,
    bool IsCancelled,
    string Name,
    string Phone,
    string Address,
    string City,
    string Town,
    string PaymentTypeId,
    string PaymentType,
    string PaymentSubMethod,
    decimal Total,
    string CargoName,
    string? CargoTrackingCode,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<TSoftOrderLine> Lines)
{
    /// <summary>T-Soft'ta kapıda ödeme tipleri PaymentTypeId = -3.</summary>
    public bool IsCashOnDelivery =>
        PaymentTypeId == "-3" ||
        PaymentType.Contains("kapıda", StringComparison.OrdinalIgnoreCase);

    /// <summary>Kapıda ödemede kuryeye kartla ödeniyorsa true; boşsa nakit varsayılır.</summary>
    public bool CollectsByCard =>
        PaymentSubMethod.Contains("kredi", StringComparison.OrdinalIgnoreCase) ||
        PaymentSubMethod.Contains("kart", StringComparison.OrdinalIgnoreCase);
}

/// <summary>T-Soft siparişlerini kargo için okur (en yeni önce gelir).</summary>
public sealed class TSoftOrderLookup(TSoftClient client)
{
    public async Task<TSoftCargoOrder?> FindAsync(
        string orderCode,
        CancellationToken cancellationToken)
    {
        var orders = await ListRecentAsync(1000, cancellationToken);
        return orders.FirstOrDefault(x =>
            string.Equals(x.OrderCode, orderCode, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<IReadOnlyList<TSoftCargoOrder>> ListRecentAsync(
        int max,
        CancellationToken cancellationToken)
    {
        var token = await client.LoginAsync(cancellationToken);
        var result = new List<TSoftCargoOrder>();

        for (var start = 0; start < max; start += 50)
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
                break;

            foreach (var item in data.EnumerateArray())
            {
                var order = Map(item);
                if (order is not null)
                    result.Add(order);
            }

            if (data.GetArrayLength() < 50)
                break;
        }

        return result;
    }

    private static TSoftCargoOrder? Map(JsonElement item)
    {
        var code = Text(item, "OrderCode");
        if (code is null)
            return null;

        var status = Text(item, "OrderStatus") ?? "Bilinmiyor";
        var neighbourhood = Text(item, "DeliveryNeighbourhood");
        var address = Text(item, "DeliveryAddress") ?? "";
        if (neighbourhood is not null &&
            !address.Contains(neighbourhood, StringComparison.OrdinalIgnoreCase))
            address = $"{neighbourhood} {address}".Trim();

        var lines = new List<TSoftOrderLine>();
        if (item.TryGetProperty("OrderDetails", out var details) &&
            details.ValueKind == JsonValueKind.Array)
        {
            foreach (var line in details.EnumerateArray())
            {
                var productId = Text(line, "ProductId");
                if (productId is null)
                    continue;
                var qty = int.TryParse(Text(line, "Quantity"), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var q) ? Math.Max(1, q) : 1;
                lines.Add(new TSoftOrderLine(productId, qty));
            }
        }

        var updated =
            ParseDate(Text(item, "UpdateDate")) ??
            ParseDate(Text(item, "OrderDate")) ??
            DateTimeOffset.MinValue;

        return new TSoftCargoOrder(
            code,
            Text(item, "OrderStatusId") ?? "",
            status,
            status.Contains("iptal", StringComparison.OrdinalIgnoreCase),
            Text(item, "DeliveryName") ?? Text(item, "CustomerName") ?? "",
            Text(item, "DeliveryMobile") ?? Text(item, "DeliveryTel") ??
                Text(item, "CustomerPhone") ?? "",
            address,
            Text(item, "DeliveryCity") ?? "",
            Text(item, "DeliveryTown") ?? "",
            Text(item, "PaymentTypeId") ?? "",
            Text(item, "PaymentType") ?? "",
            Text(item, "PaymentSubMethod") ?? "",
            decimal.TryParse(Text(item, "OrderTotalPrice"), NumberStyles.Number,
                CultureInfo.InvariantCulture, out var total) ? total : 0m,
            Text(item, "Cargo") ?? "",
            Text(item, "CargoTrackingCode"),
            updated,
            lines);
    }

    private static DateTimeOffset? ParseDate(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var d) ? d : null;

    private static string? Text(JsonElement item, string name)
    {
        if (!item.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            return null;
        var text = value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString();
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }
}
