namespace Wardrobe.Api.Application;

public sealed class WardrobeCalendarSettings(string timeZoneId = "Europe/Madrid")
{
    public TimeZoneInfo TimeZone { get; } = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
    public DateOnly Today(DateTimeOffset utcNow) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, TimeZone).DateTime);
}
