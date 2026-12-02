using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace CommerceManager.Infrastructure.Integrations.Aras;

public sealed record ArasTracking(
    bool Found,
    string? TrackingNumber,
    string? StatusCode,
    string? StatusText,
    string? DeliveredAt);

/// <summary>
/// Aras sorgulama servisi (GetQueryJSON, QueryType=1: müşteri özel koduna göre kargo bilgisi).
/// Ayarlar: Aras:QueryUrl, Aras:QueryUserName, Aras:QueryPassword, Aras:CustomerCode.
/// Bu hesap, sevkiyat (SetOrder) hesabından ayrıdır; Esasweb'den oluşturulur.
/// </summary>
public sealed class ArasTrackingClient(
    HttpClient http,
    IConfiguration configuration,
    ILogger<ArasTrackingClient> logger)
{
    private static readonly XNamespace Soap = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace Tns = "http://tempuri.org/";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(configuration["Aras:QueryUrl"]) &&
        !string.IsNullOrWhiteSpace(configuration["Aras:QueryUserName"]) &&
        !string.IsNullOrWhiteSpace(configuration["Aras:QueryPassword"]) &&
        !string.IsNullOrWhiteSpace(configuration["Aras:CustomerCode"]);

    public async Task<ArasTracking> QueryAsync(
        string integrationCode,
        CancellationToken cancellationToken) =>
        Parse(await QueryRawAsync(integrationCode, cancellationToken));

    /// <summary>Servisin ham GetQueryJSON yanıtı (deneme/teşhis için).</summary>
    public async Task<string?> QueryRawAsync(
        string integrationCode,
        CancellationToken cancellationToken)
    {
        var login = new XElement("LoginInfo",
            new XElement("UserName", Required("Aras:QueryUserName")),
            new XElement("Password", Required("Aras:QueryPassword")),
            new XElement("CustomerCode", Required("Aras:CustomerCode")));
        var query = new XElement("QueryInfo",
            new XElement("QueryType", "1"),
            new XElement("IntegrationCode", integrationCode));

        var envelope = new XDocument(
            new XElement(Soap + "Envelope",
                new XAttribute(XNamespace.Xmlns + "s", Soap),
                new XElement(Soap + "Body",
                    new XElement(Tns + "GetQueryJSON",
                        new XElement(Tns + "loginInfo", login.ToString(SaveOptions.DisableFormatting)),
                        new XElement(Tns + "queryInfo", query.ToString(SaveOptions.DisableFormatting))))));

        using var request = new HttpRequestMessage(HttpMethod.Post, Required("Aras:QueryUrl"))
        {
            Content = new StringContent(
                envelope.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "text/xml")
        };
        request.Headers.TryAddWithoutValidation(
            "SOAPAction", "\"http://tempuri.org/IArasCargoIntegrationService/GetQueryJSON\"");

        using var response = await http.SendAsync(request, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!text.TrimStart().StartsWith('<'))
            throw new InvalidOperationException(
                $"Aras sorgulama servisi beklenmeyen yanıt verdi (HTTP {(int)response.StatusCode}).");

        var doc = XDocument.Parse(text);
        if (doc.Descendants(Soap + "Fault").Any())
            throw new InvalidOperationException(
                "Aras sorgulama servisi hata döndü (kullanıcı/şifre ya da müşteri kodunu kontrol edin).");

        return doc.Descendants(Tns + "GetQueryJSONResult").FirstOrDefault()?.Value;
    }

    public ArasTracking Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new ArasTracking(false, null, null, null, null);

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            // Aras veriyi {"QueryResult": ...} içinde verir; kayıt yoksa QueryResult null'dır.
            JsonDocument? inner = null;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("QueryResult", out var queryResult))
            {
                if (queryResult.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                    return new ArasTracking(false, null, null, null, null);

                if (queryResult.ValueKind == JsonValueKind.String)
                {
                    var text = queryResult.GetString();
                    if (string.IsNullOrWhiteSpace(text))
                        return new ArasTracking(false, null, null, null, null);
                    inner = JsonDocument.Parse(text);
                    root = inner.RootElement;
                }
                else
                {
                    root = queryResult;
                }
            }

            using var _ = inner;
            var row = FirstObject(root);
            if (row is null)
                return new ArasTracking(false, null, null, null, null);

            var fields = new Dictionary<string, string>();
            foreach (var p in row.Value.EnumerateObject())
                fields[Norm(p.Name)] = p.Value.ValueKind == JsonValueKind.String
                    ? p.Value.GetString() ?? ""
                    : p.Value.ToString();

            string? Pick(params string[] names) =>
                names.Select(n => fields.GetValueOrDefault(n))
                    .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();

            var tracking = Pick("KARGOTAKIPNO", "TRACKINGNUMBER");
            var status = Pick("DURUMU");
            var code = Pick("DURUMKODU");
            var delivered = Pick("TESLIMTARIHI");

            if (tracking is null && status is null && code is null)
            {
                logger.LogWarning(
                    "Aras sorgulama yanıtı tanınmadı. Alanlar: {Fields}",
                    string.Join(", ", row.Value.EnumerateObject().Select(p => p.Name)));
                return new ArasTracking(true, null, null, "Yanıt okunamadı", null);
            }

            return new ArasTracking(true, tracking, code, status, delivered);
        }
        catch (JsonException)
        {
            logger.LogWarning("Aras sorgulama yanıtı JSON değil.");
            return new ArasTracking(true, null, null, "Yanıt okunamadı", null);
        }
    }

    private static JsonElement? FirstObject(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in e.EnumerateObject())
                    if (p.Value.ValueKind == JsonValueKind.Array)
                        return FirstObject(p.Value);
                return e;
            case JsonValueKind.Array:
                foreach (var item in e.EnumerateArray())
                    if (item.ValueKind == JsonValueKind.Object)
                        return item;
                return null;
            default:
                return null;
        }
    }

    private static string Norm(string name) =>
        new(name.ToUpperInvariant()
            .Replace('İ', 'I').Replace('Ş', 'S').Replace('Ğ', 'G')
            .Replace('Ü', 'U').Replace('Ö', 'O').Replace('Ç', 'C')
            .Where(char.IsLetterOrDigit).ToArray());

    private string Required(string key) =>
        configuration[key] is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"Eksik ayar: {key}");
}
