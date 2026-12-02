using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;

namespace CommerceManager.Infrastructure.Integrations.TSoft;

/// <summary>
/// Ürün desisini T-Soft'tan okur. T-Soft ürününde desi, "CBM" alanında tutuluyor
/// (Width/Height/Depth/Weight boş). Katalog 15 dakika önbelleğe alınır.
/// </summary>
public sealed class TSoftProductDesi(TSoftClient client, IMemoryCache cache)
{
    private const string CacheKey = "tsoft-product-desi-v1";

    public async Task<decimal> TotalForAsync(
        IEnumerable<TSoftOrderLine> lines,
        CancellationToken cancellationToken)
    {
        var map = await LoadAsync(cancellationToken);
        decimal total = 0;
        foreach (var line in lines)
        {
            var one = map.TryGetValue(line.ProductId, out var d) && d > 0 ? d : 1m;
            total += one * line.Quantity;
        }

        return total;
    }

    private async Task<Dictionary<string, decimal>> LoadAsync(CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(CacheKey, out Dictionary<string, decimal>? cached) && cached is not null)
            return cached;

        var token = await client.LoginAsync(cancellationToken);
        var map = new Dictionary<string, decimal>();

        for (var start = 0; start < 5000; start += 50)
        {
            using var page = await client.PostAsync(
                "product/getProducts",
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

            foreach (var p in data.EnumerateArray())
            {
                var id = Text(p, "ProductId");
                if (id is null)
                    continue;
                map[id] = decimal.TryParse(Text(p, "CBM"), NumberStyles.Number,
                    CultureInfo.InvariantCulture, out var cbm) ? cbm : 0m;
            }

            if (data.GetArrayLength() < 50)
                break;
        }

        if (map.Count == 0)
            throw new InvalidOperationException("T-Soft ürün listesi boş geldi; desi hesaplanamadı.");

        cache.Set(CacheKey, map, TimeSpan.FromMinutes(15));
        return map;
    }

    private static string? Text(JsonElement item, string name)
    {
        if (!item.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            return null;
        var text = value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString();
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }
}
