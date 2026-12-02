using CommerceManager.Infrastructure.Integrations.Aras;
using Microsoft.AspNetCore.Mvc;

namespace CommerceManager.Api.Controllers;

public sealed record CreateArasShipmentRequest(
    string OrderCode,
    int PieceCount,
    decimal WeightKg,
    decimal Desi);

public sealed record BulkArasRequest(List<string> OrderCodes);

[ApiController]
[Route("api/cargo/aras")]
public sealed class ArasCargoController(
    ArasShipmentService shipments,
    IConfiguration configuration) : ControllerBase
{
    [HttpGet("shipments")]
    public async Task<IActionResult> List(
        [FromQuery] string orderCode,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(orderCode))
            return BadRequest(new { error = "orderCode gerekli." });

        return Ok(await shipments.ListAsync(orderCode.Trim(), cancellationToken));
    }

    [HttpPost("shipments")]
    public async Task<IActionResult> Create(
        [FromBody] CreateArasShipmentRequest request,
        CancellationToken cancellationToken)
    {
        var result = await shipments.CreateAsync(
            request.OrderCode,
            request.PieceCount,
            request.WeightKg,
            request.Desi,
            cancellationToken);

        return result.Success
            ? Ok(result)
            : BadRequest(result);
    }

    [HttpPost("shipments/{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken cancellationToken)
    {
        var result = await shipments.CancelAsync(id, cancellationToken);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>Siparişi T-Soft'ta "Kargoya verildi" yapar (müşteriye SMS gider).</summary>
    [HttpPost("shipments/{id:guid}/notify-tsoft")]
    public async Task<IActionResult> NotifyTSoft(Guid id, CancellationToken cancellationToken)
    {
        var result = await shipments.NotifyTSoftAsync(id, cancellationToken);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>Müşteriye Aras takip SMS'ini (NetGSM) elle gönderir.</summary>
    [HttpPost("shipments/{id:guid}/send-sms")]
    public async Task<IActionResult> SendSms(Guid id, CancellationToken cancellationToken)
    {
        var result = await shipments.SendCustomerSmsAsync(id, cancellationToken);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    [HttpPost("shipments/{id:guid}/refresh")]
    public async Task<IActionResult> Refresh(Guid id, CancellationToken cancellationToken)
    {
        var result = await shipments.RefreshAsync(id, cancellationToken);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>Kargo bekleyen siparişler. Durumlar Aras:Pending:StatusIds ile ayarlanır (varsayılan 3,5).</summary>
    [HttpGet("pending")]
    public async Task<IActionResult> Pending(CancellationToken cancellationToken)
    {
        var ids = (configuration["Aras:Pending:StatusIds"] is { Length: > 0 } s ? s : "3,5")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        try
        {
            return Ok(await shipments.ListPendingAsync(ids, 300, cancellationToken));
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            return StatusCode(502, new { error = "T-Soft siparişleri okunamadı: " + ex.Message });
        }
    }

    [HttpPost("bulk")]
    public async Task<IActionResult> Bulk(
        [FromBody] BulkArasRequest request,
        CancellationToken cancellationToken)
    {
        if (request.OrderCodes is null || request.OrderCodes.Count == 0)
            return BadRequest(new { error = "En az bir sipariş seçin." });

        return Ok(await shipments.CreateBulkAsync(request.OrderCodes, cancellationToken));
    }

    [HttpGet("labels")]
    public async Task<IActionResult> Labels(
        [FromQuery] string ids,
        CancellationToken cancellationToken)
    {
        var list = (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => Guid.TryParse(x, out var g) ? g : Guid.Empty)
            .Where(g => g != Guid.Empty)
            .Take(100)
            .ToList();
        if (list.Count == 0)
            return BadRequest();

        var labels = await shipments.LabelsAsync(list, cancellationToken);
        return labels.Count == 0 ? NotFound() : Ok(labels);
    }

    /// <summary>Müşteri takip sayfası için asgari bilgi (ad, adres, telefon içermez).</summary>
    [HttpGet("track")]
    public async Task<IActionResult> Track(
        [FromQuery] string orderCode,
        CancellationToken cancellationToken) =>
        Ok(await shipments.TrackPublicAsync(orderCode, cancellationToken));

    [HttpGet("shipments/{id:guid}/label")]
    public async Task<IActionResult> Label(Guid id, CancellationToken cancellationToken)
    {
        var label = await shipments.LabelAsync(id, cancellationToken);
        return label is null ? NotFound() : Ok(label);
    }
}
