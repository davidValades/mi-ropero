namespace Wardrobe.Api.Application;

public static class TodayReminderSchedule
{
    public static TimeZoneInfo ResolveZone(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 64 ||
            (id != "UTC" && !TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out _)))
            throw new ArgumentException("La zona horaria no es válida.");
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (TimeZoneNotFoundException) { throw new ArgumentException("La zona horaria no es válida."); }
        catch (InvalidTimeZoneException) { throw new ArgumentException("La zona horaria no es válida."); }
    }

    public static DateOnly LocalDate(DateTimeOffset instant, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);

    public static DateTimeOffset Next(DateTimeOffset now, int minuteOfDay, TimeZoneInfo zone, DateOnly? handledDay = null)
    {
        var day = LocalDate(now, zone);
        var next = OnDay(day, minuteOfDay, zone);
        if (next <= now || day == handledDay)
            next = OnDay(day.AddDays(1), minuteOfDay, zone);
        return next;
    }

    private static DateTimeOffset OnDay(DateOnly day, int minute, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(new TimeOnly(minute / 60, minute % 60));
        while (zone.IsInvalidTime(local)) local = local.AddMinutes(1);
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }
}
