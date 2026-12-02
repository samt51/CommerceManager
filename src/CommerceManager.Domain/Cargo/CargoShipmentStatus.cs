namespace CommerceManager.Domain.Cargo;

public enum CargoShipmentStatus
{
    /// <summary>Aras'a başarıyla iletildi, şube henüz irsaliye kesmedi.</summary>
    Sent = 1,

    /// <summary>Aras reddetti; <see cref="CargoShipment.ResultMessage"/> nedenini içerir.</summary>
    Failed = 2,

    /// <summary>Aras'ta iptal edildi (CancelDispatch).</summary>
    Cancelled = 3
}
