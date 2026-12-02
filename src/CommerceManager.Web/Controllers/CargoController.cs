using System.Net.Http.Json;
using CommerceManager.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace CommerceManager.Web.Controllers;

public sealed class CargoController(IHttpClientFactory httpClientFactory) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Order(
        string orderCode,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(orderCode))
            return RedirectToAction("Index", "Orders", new { channel = "website" });

        ViewBag.OrderCode = orderCode.Trim();

        try
        {
            var rows = await httpClientFactory.CreateClient("api")
                .GetFromJsonAsync<List<CargoShipmentRow>>(
                    $"api/cargo/aras/shipments?orderCode={Uri.EscapeDataString(orderCode.Trim())}",
                    cancellationToken);
            return View(rows ?? []);
        }
        catch (HttpRequestException)
        {
            ViewBag.ApiError = "Kargo kayıtları alınırken API bağlantısı kurulamadı.";
            return View(new List<CargoShipmentRow>());
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(
        CreateCargoViewModel model,
        CancellationToken cancellationToken)
    {
        if (!TurkishMoney.TryParse(model.WeightText, out var weight) ||
            !TurkishMoney.TryParse(model.DesiText, out var desi))
        {
            TempData["CargoError"] = "Ağırlık ve desi sayı olmalı. Örnek: 1,5";
            return RedirectToAction(nameof(Order), new { orderCode = model.OrderCode });
        }

        try
        {
            var response = await httpClientFactory.CreateClient("api")
                .PostAsJsonAsync(
                    "api/cargo/aras/shipments",
                    new
                    {
                        model.OrderCode,
                        model.PieceCount,
                        WeightKg = weight,
                        Desi = desi
                    },
                    cancellationToken);

            var result = await response.Content
                .ReadFromJsonAsync<CargoActionResultDto>(cancellationToken);

            if (response.IsSuccessStatusCode && result is { Success: true })
                TempData["SuccessMessage"] = "Aras gönderisi oluşturuldu. Etiketi yazdırabilirsin.";
            else
                TempData["CargoError"] = result?.Error ?? "Gönderi oluşturulamadı.";
        }
        catch (HttpRequestException)
        {
            TempData["CargoError"] = "Gönderi oluşturulurken API bağlantısı kurulamadı.";
        }

        return RedirectToAction(nameof(Order), new { orderCode = model.OrderCode });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(
        Guid id,
        string orderCode,
        CancellationToken cancellationToken)
    {
        try
        {
            var response = await httpClientFactory.CreateClient("api")
                .PostAsync($"api/cargo/aras/shipments/{id}/cancel", null, cancellationToken);
            var result = await response.Content
                .ReadFromJsonAsync<CargoActionResultDto>(cancellationToken);

            if (response.IsSuccessStatusCode && result is { Success: true })
                TempData["SuccessMessage"] = "Gönderi Aras'ta iptal edildi.";
            else
                TempData["CargoError"] = result?.Error ?? "Gönderi iptal edilemedi.";
        }
        catch (HttpRequestException)
        {
            TempData["CargoError"] = "İptal sırasında API bağlantısı kurulamadı.";
        }

        return RedirectToAction(nameof(Order), new { orderCode });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Refresh(
        Guid id,
        string orderCode,
        CancellationToken cancellationToken)
    {
        try
        {
            var response = await httpClientFactory.CreateClient("api")
                .PostAsync($"api/cargo/aras/shipments/{id}/refresh", null, cancellationToken);
            var result = await response.Content
                .ReadFromJsonAsync<CargoActionResultDto>(cancellationToken);

            if (response.IsSuccessStatusCode && result is { Success: true })
                TempData["SuccessMessage"] = "Kargo durumu güncellendi.";
            else
                TempData["CargoError"] = result?.Error ?? "Durum sorgulanamadı.";
        }
        catch (HttpRequestException)
        {
            TempData["CargoError"] = "Durum sorgulanırken API bağlantısı kurulamadı.";
        }

        return RedirectToAction(nameof(Order), new { orderCode });
    }

    [HttpGet]
    public async Task<IActionResult> Label(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var response = await httpClientFactory.CreateClient("api")
                .GetAsync($"api/cargo/aras/shipments/{id}/label", cancellationToken);
            if (!response.IsSuccessStatusCode)
                return NotFound();

            var label = await response.Content
                .ReadFromJsonAsync<CargoLabelDto>(cancellationToken);
            return label is null ? NotFound() : View(label);
        }
        catch (HttpRequestException)
        {
            return StatusCode(502, "Etiket alınırken API bağlantısı kurulamadı.");
        }
    }
}
