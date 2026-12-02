using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Microsoft.Extensions.Configuration;

namespace CommerceManager.Infrastructure.Integrations.Aras;

public sealed record ArasPiece(
    string Barcode,
    decimal Weight,
    decimal Desi,
    string? Description = null);

public sealed record ArasShipment(
    string IntegrationCode,
    string WaybillNumber,
    string? InvoiceNumber,
    string ReceiverName,
    string ReceiverAddress,
    string Phone,
    string City,
    string Town,
    IReadOnlyList<ArasPiece> Pieces,
    string? Description = null,
    decimal? CodAmount = null,
    bool CodByCard = false);

public sealed record ArasResult(bool Success, string Code, string Message);

/// <summary>
/// Aras Kargo sevkiyat web servisi (SetOrder / CancelDispatch / GetOrderWithIntegrationCode).
/// Ayarlar: Aras:ServiceUrl, Aras:UserName, Aras:Password.
/// Tahsilatlı (kapıda ödeme) gönderi: CodAmount verilirse IsCod=1 gönderilir.
/// </summary>
public sealed class ArasCargoClient(HttpClient http, IConfiguration configuration)
{
    private static readonly XNamespace Tns = "http://tempuri.org/";
    private static readonly XNamespace Soap = "http://schemas.xmlsoap.org/soap/envelope/";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(configuration["Aras:ServiceUrl"]) &&
        !string.IsNullOrWhiteSpace(configuration["Aras:UserName"]) &&
        !string.IsNullOrWhiteSpace(configuration["Aras:Password"]);

    public async Task<ArasResult> SetOrderAsync(
        ArasShipment shipment,
        CancellationToken cancellationToken)
    {
        var problem = Validate(shipment);
        if (problem is not null)
            return new ArasResult(false, "LOCAL", problem);

        var user = Required("Aras:UserName");
        var pass = Required("Aras:Password");
        var inv = CultureInfo.InvariantCulture;
        var totalWeight = shipment.Pieces.Sum(x => x.Weight);
        var totalDesi = shipment.Pieces.Sum(x => x.Desi);
        var isCod = shipment.CodAmount is > 0;

        var order = new XElement(Tns + "Order",
            El("UserName", user),
            El("Password", pass),
            El("TradingWaybillNumber", shipment.WaybillNumber),
            El("InvoiceNumber", shipment.InvoiceNumber),
            El("ReceiverName", Cut(shipment.ReceiverName, 100)),
            El("ReceiverAddress", Cut(shipment.ReceiverAddress, 250)),
            El("ReceiverPhone1", NormalizePhone(shipment.Phone)),
            El("ReceiverCityName", Cut(shipment.City, 40)),
            El("ReceiverTownName", Cut(shipment.Town, 16)),
            El("VolumetricWeight", totalDesi.ToString("0.###", inv)),
            El("Weight", totalWeight.ToString("0.###", inv)),
            El("PieceCount", shipment.Pieces.Count.ToString(inv)),
            isCod ? El("CodAmount", shipment.CodAmount!.Value.ToString("0.00", inv)) : null,
            isCod ? El("CodCollectionType", shipment.CodByCard ? "1" : "0") : null,
            isCod ? El("CodBillingType", "0") : null,
            El("IntegrationCode", shipment.IntegrationCode),
            El("Description", Cut(shipment.Description, 255)),
            El("PayorTypeCode", "1"), // gönderici öder
            El("IsWorldWide", "0"),
            El("IsCod", isCod ? "1" : "0"),
            new XElement(Tns + "PieceDetails",
                shipment.Pieces.Select(p => new XElement(Tns + "PieceDetail",
                    El("VolumetricWeight", p.Desi.ToString("0.###", inv)),
                    El("Weight", p.Weight.ToString("0.###", inv)),
                    El("BarcodeNumber", p.Barcode),
                    El("ProductNumber", ""),
                    El("Description", Cut(p.Description, 64))))));

        var body = new XElement(Tns + "SetOrder",
            new XElement(Tns + "orderInfo", order),
            El("userName", user),
            El("password", pass));

        var response = await SendAsync("SetOrder", body, cancellationToken);
        var info = response.Descendants(Tns + "OrderResultInfo").FirstOrDefault();
        if (info is null)
            return new ArasResult(false, "NO_RESULT", "Aras yanıtı okunamadı.");

        var code = Value(info, "ResultCode") ?? "";
        var message = Value(info, "ResultMessage") ?? "";
        return new ArasResult(code == "0", code, message);
    }

    public async Task<ArasResult> CancelAsync(
        string integrationCode,
        CancellationToken cancellationToken)
    {
        var body = new XElement(Tns + "CancelDispatch",
            El("userName", Required("Aras:UserName")),
            El("password", Required("Aras:Password")),
            El("integrationCode", integrationCode));

        var response = await SendAsync("CancelDispatch", body, cancellationToken);
        var info = response.Descendants(Tns + "CancelDispatchResult").FirstOrDefault();
        if (info is null)
            return new ArasResult(false, "NO_RESULT", "Aras yanıtı okunamadı.");

        var code = Value(info, "ResultCode") ?? "";
        // Dokümana göre 0 ve 1 başarılı.
        return new ArasResult(code is "0" or "1", code, Value(info, "ResultMessage") ?? "");
    }

    /// <summary>SetOrder ile gönderilen bilginin Aras'ta kayıtlı olup olmadığını döner.</summary>
    public async Task<bool> ExistsAsync(
        string integrationCode,
        CancellationToken cancellationToken)
    {
        var body = new XElement(Tns + "GetOrderWithIntegrationCode",
            El("userName", Required("Aras:UserName")),
            El("password", Required("Aras:Password")),
            El("integrationCode", integrationCode));

        var response = await SendAsync("GetOrderWithIntegrationCode", body, cancellationToken);
        return response.Descendants(Tns + "Order").Any();
    }

    private async Task<XDocument> SendAsync(
        string action,
        XElement body,
        CancellationToken cancellationToken)
    {
        var envelope = new XDocument(
            new XElement(Soap + "Envelope",
                new XAttribute(XNamespace.Xmlns + "soap", Soap),
                new XElement(Soap + "Body", body)));

        using var request = new HttpRequestMessage(HttpMethod.Post, Required("Aras:ServiceUrl"))
        {
            Content = new StringContent(
                envelope.ToString(SaveOptions.DisableFormatting),
                Encoding.UTF8,
                "text/xml")
        };
        request.Headers.TryAddWithoutValidation("SOAPAction", $"\"http://tempuri.org/{action}\"");

        using var response = await http.SendAsync(request, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!text.TrimStart().StartsWith('<'))
            throw new InvalidOperationException(
                $"Aras servisi beklenmeyen yanıt verdi (HTTP {(int)response.StatusCode}).");

        var doc = XDocument.Parse(text);
        var fault = doc.Descendants(Soap + "Fault").FirstOrDefault();
        if (fault is not null)
            throw new InvalidOperationException(
                $"Aras servis hatası: {fault.Element("faultstring")?.Value}");
        return doc;
    }

    private static string? Validate(ArasShipment s)
    {
        if (string.IsNullOrWhiteSpace(s.IntegrationCode) || s.IntegrationCode.Length > 32)
            return "Sipariş (entegrasyon) kodu gerekli ve en fazla 32 karakter olmalı.";
        if (string.IsNullOrWhiteSpace(s.WaybillNumber) || s.WaybillNumber.Length > 16)
            return "Sevk irsaliye no gerekli ve en fazla 16 karakter olmalı.";
        if (string.IsNullOrWhiteSpace(s.ReceiverName))
            return "Alıcı adı gerekli.";
        if (string.IsNullOrWhiteSpace(s.ReceiverAddress))
            return "Alıcı adresi gerekli.";
        if (string.IsNullOrWhiteSpace(s.City))
            return "İl gerekli.";
        if (string.IsNullOrWhiteSpace(s.Town))
            return "İlçe gerekli.";
        if (NormalizePhone(s.Phone).Length < 10)
            return "Geçerli bir alıcı telefonu gerekli.";
        if (s.Pieces.Count is < 1 or > 99)
            return "Koli sayısı 1-99 arasında olmalı.";
        if (s.Pieces.Any(p => string.IsNullOrWhiteSpace(p.Barcode) || p.Barcode.Length > 64))
            return "Her koli için en fazla 64 karakterlik barkod gerekli.";
        if (s.Pieces.Select(p => p.Barcode).Distinct().Count() != s.Pieces.Count)
            return "Koli barkodları birbirinden farklı olmalı.";
        return null;
    }

    /// <summary>Yalnızca rakam; +90 / 90 / baştaki 0 atılır, 10 hane bırakılır.</summary>
    public static string NormalizePhone(string? phone)
    {
        var digits = new string((phone ?? "").Where(char.IsDigit).ToArray());
        if (digits.StartsWith("90") && digits.Length >= 12) digits = digits[2..];
        if (digits.StartsWith('0') && digits.Length >= 11) digits = digits[1..];
        return digits.Length > 10 ? digits[^10..] : digits;
    }

    private static XElement El(string name, string? value) => new(Tns + name, value ?? "");

    private static string? Cut(string? value, int max)
    {
        if (value is null) return null;
        value = value.Trim();
        return value.Length <= max ? value : value[..max];
    }

    private static string? Value(XElement parent, string name) =>
        parent.Element(Tns + name)?.Value;

    private string Required(string key) =>
        configuration[key] is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"Eksik ayar: {key}");
}
