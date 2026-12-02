using CommerceManager.Infrastructure.Integrations.Aras;
using Microsoft.AspNetCore.Mvc;

namespace CommerceManager.Api.Controllers;

public sealed record CreateArasShipmentRequest(
    string OrderCode,
    int PieceCount,
    decimal WeightKg,
    decimal Desi);

[ApiController]
[Route("api/cargo/aras")]
public sealed class ArasCargoController(ArasShipmentService shipments) : ControllerBase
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

    [HttpPost("shipments/{id:guid}/refresh")]
    public async Task<IActionResult> Refresh(Guid id, CancellationToken cancellationToken)
    {
        var result = await shipments.RefreshAsync(id, cancellationToken);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    [HttpGet("shipments/{id:guid}/label")]
    public async Task<IActionResult> Label(Guid id, CancellationToken cancellationToken)
    {
        var label = await shipments.LabelAsync(id, cancellationToken);
        return label is null ? NotFound() : Ok(label);
    }
}
