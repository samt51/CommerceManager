namespace CommerceManager.Domain.Cargo;

public sealed class CargoShipmentPiece
{
    private CargoShipmentPiece()
    {
    }

    public Guid Id { get; private set; }

    public Guid CargoShipmentId { get; private set; }

    public int Index { get; private set; }

    /// <summary>Aras şubesinin okuttuğu koli barkodu (Aras genelinde tekil olmalı).</summary>
    public string Barcode { get; private set; } = string.Empty;

    public decimal Weight { get; private set; }

    public decimal Desi { get; private set; }

    public static CargoShipmentPiece Create(
        Guid shipmentId,
        int index,
        string barcode,
        decimal weight,
        decimal desi)
    {
        if (string.IsNullOrWhiteSpace(barcode))
            throw new ArgumentException("Barcode is required.", nameof(barcode));

        return new CargoShipmentPiece
        {
            Id = Guid.NewGuid(),
            CargoShipmentId = shipmentId,
            Index = index,
            Barcode = barcode,
            Weight = weight,
            Desi = desi
        };
    }
}
