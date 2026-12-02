using System.Net.Http.Json;
using CommerceManager.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CommerceManager.Web.Controllers;

/// <summary>
/// Müşterinin SMS'teki bağlantıdan açtığı, girişsiz kargo takip sayfası.
/// Aras hesap kodunu ve alıcı bilgilerini göstermez.
/// </summary>
[AllowAnonymous]
public sealed class TrackingController(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration) : Controller
{
    [HttpGet("takip/{orderCode}")]
    public async Task<IActionResult> Show(string orderCode, CancellationToken cancellationToken)
    {
        Response.Headers["X-Robots-Tag"] = "noindex, nofollow";

        var model = new TrackingViewModel
        {
            OrderCode = orderCode,
            Brand = configuration["Tracking:Brand"] is { Length: > 0 } b ? b : "Kargo Takip"
        };

        try
        {
            model.Result = await httpClientFactory.CreateClient("api")
                .GetFromJsonAsync<PublicTrackingDto>(
                    $"api/cargo/aras/track?orderCode={Uri.EscapeDataString(orderCode)}",
                    cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            model.Unavailable = true;
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        }

        return View(model);
    }
}
