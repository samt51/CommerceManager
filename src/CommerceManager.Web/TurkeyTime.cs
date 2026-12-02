namespace CommerceManager.Web;

/// <summary>
/// Görünümlerde saatleri Türkiye saatine (UTC+3) çevirir. Sunucu UTC çalıştığı için
/// ToLocalTime() Türkiye saatini vermiyordu. Türkiye 2016'dan beri yaz saati uygulamıyor.
/// </summary>
public static class TurkeyTime
{
    private static readonly TimeSpan Offset = TimeSpan.FromHours(3);

    public static DateTimeOffset ToTurkeyTime(this DateTimeOffset value) =>
        value.ToOffset(Offset);

    /// <summary>DateTime UTC kabul edilir (Local ise önce UTC'ye çevrilir).</summary>
    public static DateTimeOffset ToTurkeyTime(this DateTime value)
    {
        var utc = value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);
        return new DateTimeOffset(utc).ToOffset(Offset);
    }
}
