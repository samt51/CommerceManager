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

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendSms(
        Guid id,
        string orderCode,
        CancellationToken cancellationToken)
    {
        try
        {
            var response = await httpClientFactory.CreateClient("api")
                .PostAsync($"api/cargo/aras/shipments/{id}/send-sms", null, cancellationToken);
            var result = await response.Content
                .ReadFromJsonAsync<CargoActionResultDto>(cancellationToken);

            if (response.IsSuccessStatusCode && result is { Success: true })
                TempData["SuccessMessage"] = "Müşteriye Aras takip SMS'i gönderildi.";
            else
                TempData["CargoError"] = result?.Error ?? "SMS gönderilemedi.";
        }
        catch (HttpRequestException)
        {
            TempData["CargoError"] = "SMS gönderilirken API bağlantısı kurulamadı.";
        }

        return RedirectToAction(nameof(Order), new { orderCode });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> NotifyTSoft(
        Guid id,
        string orderCode,
        CancellationToken cancellationToken)
    {
        try
        {
            var response = await httpClientFactory.CreateClient("api")
                .PostAsync($"api/cargo/aras/shipments/{id}/notify-tsoft", null, cancellationToken);
            var result = await response.Content
                .ReadFromJsonAsync<CargoActionResultDto>(cancellationToken);

            if (response.IsSuccessStatusCode && result is { Success: true })
                TempData["SuccessMessage"] = "Sipariş T-Soft'ta \"Kargoya verildi\" yapıldı, müşteriye bildirim gider.";
            else
                TempData["CargoError"] = result?.Error ?? "T-Soft güncellenemedi.";
        }
        catch (HttpRequestException)
        {
            TempData["CargoError"] = "T-Soft güncellenirken API bağlantısı kurulamadı.";
        }

        return RedirectToAction(nameof(Order), new { orderCode });
    }

    [HttpGet]
    public Task<IActionResult> Label(Guid id, CancellationToken cancellationToken) =>
        LabelsCore(id.ToString(), cancellationToken);

    [HttpGet]
    public Task<IActionResult> Labels(string ids, CancellationToken cancellationToken) =>
        LabelsCore(ids, cancellationToken);

    private async Task<IActionResult> LabelsCore(string ids, CancellationToken cancellationToken)
    {
        try
        {
            var response = await httpClientFactory.CreateClient("api")
                .GetAsync($"api/cargo/aras/labels?ids={Uri.EscapeDataString(ids ?? "")}", cancellationToken);
            if (!response.IsSuccessStatusCode)
                return NotFound();

            var labels = await response.Content
                .ReadFromJsonAsync<List<CargoLabelDto>>(cancellationToken);
            return labels is null || labels.Count == 0 ? NotFound() : View("Label", labels);
        }
        catch (HttpRequestException)
        {
            return StatusCode(502, "Etiket alınırken API bağlantısı kurulamadı.");
        }
    }

    [HttpGet]
    public async Task<IActionResult> Pending(CancellationToken cancellationToken)
    {
        try
        {
            var response = await httpClientFactory.CreateClient("api")
                .GetAsync("api/cargo/aras/pending", cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                ViewBag.ApiError = "Kargo bekleyen siparişler alınamadı (T-Soft bağlantısını kontrol edin).";
                return View(new List<PendingOrderRow>());
            }

            var rows = await response.Content
                .ReadFromJsonAsync<List<PendingOrderRow>>(cancellationToken);
            return View(rows ?? []);
        }
        catch (HttpRequestException)
        {
            ViewBag.ApiError = "Kargo bekleyen siparişler alınırken API bağlantısı kurulamadı.";
            return View(new List<PendingOrderRow>());
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> BulkCreate(
        List<string> orderCodes,
        CancellationToken cancellationToken)
    {
        if (orderCodes is null || orderCodes.Count == 0)
        {
            TempData["CargoError"] = "En az bir sipariş seçin.";
            return RedirectToAction(nameof(Pending));
        }

        try
        {
            var response = await httpClientFactory.CreateClient("api")
                .PostAsJsonAsync("api/cargo/aras/bulk", new { OrderCodes = orderCodes }, cancellationToken);
            var results = await response.Content
                .ReadFromJsonAsync<List<BulkShipmentResultDto>>(cancellationToken);

            if (!response.IsSuccessStatusCode || results is null)
            {
                TempData["CargoError"] = "Toplu gönderi oluşturulamadı.";
                return RedirectToAction(nameof(Pending));
            }

            var ok = results.Where(r => r.Success && r.ShipmentId is not null).ToList();
            var failed = results.Where(r => !r.Success).ToList();

            if (ok.Count > 0)
            {
                TempData["SuccessMessage"] = $"{ok.Count} Aras gönderisi oluşturuldu.";
                TempData["BulkIds"] = string.Join(",", ok.Select(r => r.ShipmentId));
            }

            if (failed.Count > 0)
                TempData["CargoError"] = string.Join(" | ",
                    failed.Select(r => $"#{r.OrderCode}: {r.Error}"));
        }
        catch (HttpRequestException)
        {
            TempData["CargoError"] = "Toplu gönderi sırasında API bağlantısı kurulamadı.";
        }

        return RedirectToAction(nameof(Pending));
    }
}
