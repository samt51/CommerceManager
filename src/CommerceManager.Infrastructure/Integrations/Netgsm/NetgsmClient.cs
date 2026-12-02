using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace CommerceManager.Infrastructure.Integrations.Netgsm;

public sealed record NetgsmResult(bool Success, string Code, string Message);

public sealed record NetgsmHeaders(bool Success, string Code, string Message, IReadOnlyList<string> Headers);

/// <summary>
/// NetGSM SMS REST v2 (POST /sms/rest/v2/send, Basic yetkilendirme).
/// Ayarlar: Netgsm:UserCode (abone no), Netgsm:Password (API alt kullanıcı şifresi),
/// Netgsm:Header (onaylı gönderici adı, 3-11 karakter). Bilgilendirme amaçlı gönderir (iysfilter 0).
/// </summary>
public sealed class NetgsmClient(HttpClient http, IConfiguration configuration)
{
    private const string DefaultUrl = "https://api.netgsm.com.tr/sms/rest/v2/send";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(configuration["Netgsm:UserCode"]) &&
        !string.IsNullOrWhiteSpace(configuration["Netgsm:Password"]) &&
        !string.IsNullOrWhiteSpace(configuration["Netgsm:Header"]);

    public async Task<NetgsmResult> SendAsync(
        string phone,
        string message,
        CancellationToken cancellationToken)
    {
        var user = Required("Netgsm:UserCode");
        var pass = Required("Netgsm:Password");
        var url = configuration["Netgsm:ServiceUrl"] is { Length: > 0 } u ? u : DefaultUrl;

        var body = JsonSerializer.Serialize(new
        {
            msgheader = Required("Netgsm:Header"),
            messages = new[] { new { msg = message, no = phone } },
            encoding = "TR",
            iysfilter = "0",
            appname = "CommerceManager"
        });

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{pass}")));

        using var response = await http.SendAsync(request, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var code = root.TryGetProperty("code", out var c) ? c.ToString() : "";
            var description = root.TryGetProperty("description", out var d) ? d.ToString() : "";
            return new NetgsmResult(code == "00", code, description);
        }
        catch (JsonException)
        {
            return new NetgsmResult(false, ((int)response.StatusCode).ToString(),
                "NetGSM beklenmeyen yanıt verdi.");
        }
    }

    /// <summary>
    /// Hesaptaki onaylı gönderici adlarını (mesaj başlıkları) listeler. SMS göndermez; kullanıcı
    /// adı/şifre ve IP kısıtının doğru olduğunu denemek için kullanılır (kod 30 = giriş/IP sorunu).
    /// </summary>
    public async Task<NetgsmHeaders> ListHeadersAsync(CancellationToken cancellationToken)
    {
        var user = Required("Netgsm:UserCode");
        var pass = Required("Netgsm:Password");
        var send = configuration["Netgsm:ServiceUrl"] is { Length: > 0 } u ? u : DefaultUrl;
        var url = send.EndsWith("/send", StringComparison.Ordinal)
            ? send[..^"/send".Length] + "/msgheader"
            : "https://api.netgsm.com.tr/sms/rest/v2/msgheader";

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{pass}")));

        using var response = await http.SendAsync(request, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var code = root.TryGetProperty("code", out var c) ? c.ToString() : "";
            var description = root.TryGetProperty("description", out var d) ? d.ToString() : "";
            var headers = new List<string>();
            if (root.TryGetProperty("msgheaders", out var h) && h.ValueKind == JsonValueKind.Array)
                headers.AddRange(h.EnumerateArray().Select(x => x.ToString()));
            return new NetgsmHeaders(code == "00", code, description, headers);
        }
        catch (JsonException)
        {
            return new NetgsmHeaders(false, ((int)response.StatusCode).ToString(),
                "NetGSM beklenmeyen yanıt verdi.", []);
        }
    }

    private string Required(string key) =>
        configuration[key] is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"Eksik ayar: {key}");
}
