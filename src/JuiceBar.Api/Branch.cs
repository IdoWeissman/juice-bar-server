namespace JuiceBar.Api;

/// <summary>The single branch's local clock. Slots are stored in branch local time.</summary>
public sealed class Branch(TimeProvider time, IConfiguration config)
{
    private readonly TimeZoneInfo _zone =
        TimeZoneInfo.FindSystemTimeZoneById(config["Branch:TimeZone"] ?? "Asia/Jerusalem");

    public DateTime Now => TimeZoneInfo.ConvertTime(time.GetUtcNow(), _zone).DateTime;
}
