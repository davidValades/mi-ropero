namespace Wardrobe.Web.Today;

/// <summary>Availability context for an unsaved future preview; actual wear uses the real date provider.</summary>
public sealed class ForecastPreviewClock(DateOnly day, string? timeZone) : TimeProvider
{
    public override TimeZoneInfo LocalTimeZone { get; } = timeZone is null ? TimeZoneInfo.Local
        : Wardrobe.Today.DailyWeatherSummary.GetZone(timeZone) ?? TimeZoneInfo.Local;
    public override DateTimeOffset GetUtcNow() => new(TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(12, 0)), LocalTimeZone), TimeSpan.Zero);
}
