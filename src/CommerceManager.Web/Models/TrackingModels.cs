namespace CommerceManager.Web.Models;

public sealed class PublicTrackingDto
{
    public bool Found { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? TrackingNumber { get; set; }
    public DateTimeOffset? PreparedAt { get; set; }
}

public sealed class TrackingViewModel
{
    public string OrderCode { get; set; } = string.Empty;
    public PublicTrackingDto? Result { get; set; }
    public bool Unavailable { get; set; }
    public string Brand { get; set; } = "Kargo Takip";
}
