namespace CommerceManager.Web.Models;

public sealed class CargoShipmentRow
{
    public Guid Id { get; set; }
    public string OrderCode { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? Message { get; set; }
    public string ReceiverName { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string Town { get; set; } = string.Empty;
    public int PieceCount { get; set; }
    public string? TrackingNumber { get; set; }
    public string? LastStatus { get; set; }
    public decimal? CodAmount { get; set; }
    public string? CodCollection { get; set; }
    public bool IsAutomatic { get; set; }
    public DateTimeOffset? TSoftNotifiedAt { get; set; }
    public string? TSoftNotifyMessage { get; set; }
    public DateTimeOffset? SmsSentAt { get; set; }
    public string? SmsResult { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class CargoActionResultDto
{
    public bool Success { get; set; }
    public string? Error { get; set; }
    public CargoShipmentRow? Shipment { get; set; }
}

public sealed class CargoLabelPieceDto
{
    public int Index { get; set; }
    public string Barcode { get; set; } = string.Empty;
}

public sealed class CargoLabelDto
{
    public string OrderCode { get; set; } = string.Empty;
    public string ReceiverName { get; set; } = string.Empty;
    public string ReceiverPhone { get; set; } = string.Empty;
    public string ReceiverAddress { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string Town { get; set; } = string.Empty;
    public List<CargoLabelPieceDto> Pieces { get; set; } = [];
    public decimal? CodAmount { get; set; }
    public string? CodCollection { get; set; }
}

public sealed class CreateCargoViewModel
{
    public string OrderCode { get; set; } = string.Empty;
    public int PieceCount { get; set; } = 1;
    public string WeightText { get; set; } = "1";
    public string DesiText { get; set; } = "1";
}

public sealed class PendingOrderRow
{
    public string OrderCode { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Town { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string PaymentType { get; set; } = string.Empty;
    public decimal Total { get; set; }
    public bool IsCashOnDelivery { get; set; }
    public decimal? Desi { get; set; }
    public string ShipmentStatus { get; set; } = string.Empty;
    public Guid? ShipmentId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class BulkShipmentResultDto
{
    public string OrderCode { get; set; } = string.Empty;
    public bool Success { get; set; }
    public string? Error { get; set; }
    public Guid? ShipmentId { get; set; }
}
