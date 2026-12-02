namespace CommerceManager.Domain.Cargo;

public sealed class CargoShipment
{
    private CargoShipment()
    {
    }

    public Guid Id { get; private set; }

    public string Carrier { get; private set; } = string.Empty;

    /// <summary>Kaynak siparişin kodu (T-Soft OrderCode).</summary>
    public string OrderCode { get; private set; } = string.Empty;

    /// <summary>Aras'a giden sipariş/entegrasyon kodu (en fazla 32 karakter).</summary>
    public string IntegrationCode { get; private set; } = string.Empty;

    public string WaybillNumber { get; private set; } = string.Empty;

    public string ReceiverName { get; private set; } = string.Empty;

    public string ReceiverPhone { get; private set; } = string.Empty;

    public string ReceiverAddress { get; private set; } = string.Empty;

    public string ReceiverCity { get; private set; } = string.Empty;

    public string ReceiverTown { get; private set; } = string.Empty;

    public CargoShipmentStatus Status { get; private set; }

    public string? ResultCode { get; private set; }

    public string? ResultMessage { get; private set; }

    /// <summary>Şube irsaliye kesince oluşur; sorgulama servisinden alınır.</summary>
    public string? TrackingNumber { get; private set; }

    public string? LastStatus { get; private set; }

    public DateTimeOffset? LastCheckedAt { get; private set; }

    /// <summary>Kapıda ödeme tutarı; tahsilatsız gönderide boş.</summary>
    public decimal? CodAmount { get; private set; }

    /// <summary>Kapıda tahsilat şekli: "Nakit" veya "Kredi Kartı".</summary>
    public string? CodCollection { get; private set; }

    /// <summary>Gönderi otomatik mi açıldı, elle mi?</summary>
    public bool IsAutomatic { get; private set; }

    /// <summary>T-Soft siparişi "Kargoya verildi" yaptığımız an (müşteri SMS'i bu geçişte gider).</summary>
    public DateTimeOffset? TSoftNotifiedAt { get; private set; }

    public string? TSoftNotifyMessage { get; private set; }

    public int TSoftNotifyAttempts { get; private set; }

    /// <summary>Müşteriye Aras takip SMS'i gönderildiği an (NetGSM).</summary>
    public DateTimeOffset? SmsSentAt { get; private set; }

    public string? SmsResult { get; private set; }

    public int SmsAttempts { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public List<CargoShipmentPiece> Pieces { get; private set; } = [];

    public static CargoShipment Create(
        string carrier,
        string orderCode,
        string integrationCode,
        string waybillNumber,
        string receiverName,
        string receiverPhone,
        string receiverAddress,
        string receiverCity,
        string receiverTown,
        bool success,
        string? resultCode,
        string? resultMessage,
        decimal? codAmount = null,
        string? codCollection = null,
        bool isAutomatic = false)
    {
        if (string.IsNullOrWhiteSpace(orderCode))
            throw new ArgumentException("Order code is required.", nameof(orderCode));

        return new CargoShipment
        {
            Id = Guid.NewGuid(),
            Carrier = carrier,
            OrderCode = orderCode.Trim(),
            IntegrationCode = integrationCode,
            WaybillNumber = waybillNumber,
            ReceiverName = receiverName,
            ReceiverPhone = receiverPhone,
            ReceiverAddress = receiverAddress,
            ReceiverCity = receiverCity,
            ReceiverTown = receiverTown,
            Status = success ? CargoShipmentStatus.Sent : CargoShipmentStatus.Failed,
            ResultCode = resultCode,
            ResultMessage = resultMessage,
            CodAmount = codAmount,
            CodCollection = codCollection,
            IsAutomatic = isAutomatic,
            CreatedAt = DateTimeOffset.UtcNow
        };
    }

    public void AddPiece(int index, string barcode, decimal weight, decimal desi) =>
        Pieces.Add(CargoShipmentPiece.Create(Id, index, barcode, weight, desi));

    public void MarkCancelled(string? code, string? message)
    {
        Status = CargoShipmentStatus.Cancelled;
        ResultCode = code;
        ResultMessage = message;
        CancelledAt = DateTimeOffset.UtcNow;
    }

    public void RecordSms(bool success, string? result)
    {
        SmsAttempts++;
        SmsResult = string.IsNullOrWhiteSpace(result)
            ? null
            : result.Length > 500 ? result[..500] : result;
        if (success)
            SmsSentAt = DateTimeOffset.UtcNow;
    }

    /// <summary>SMS gönderilmeyecek (ör. sipariş teslim edilmiş); otomatik denemeler durur.</summary>
    public void SkipSms(string reason)
    {
        SmsAttempts = 5;
        SmsResult = reason.Length > 500 ? reason[..500] : reason;
    }

    public void RecordTSoftNotify(bool success, string? message)
    {
        TSoftNotifyAttempts++;
        TSoftNotifyMessage = string.IsNullOrWhiteSpace(message)
            ? null
            : message.Length > 500 ? message[..500] : message;
        if (success)
            TSoftNotifiedAt = DateTimeOffset.UtcNow;
    }

    public void ApplyTracking(string? trackingNumber, string? status)
    {
        if (!string.IsNullOrWhiteSpace(trackingNumber))
            TrackingNumber = trackingNumber.Trim();
        LastStatus = status;
        LastCheckedAt = DateTimeOffset.UtcNow;
    }
}
