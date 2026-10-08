using Wardrobe.Today.Models;

namespace Wardrobe.Today;

public static class TodayWeatherRules
{
    public static ThermalBand Classify(double? apparentC, double? temperatureC)
    {
        var value = Finite(apparentC) ?? Finite(temperatureC);
        return value switch { null => ThermalBand.None, < 12 => ThermalBand.Cold, < 20 => ThermalBand.Cool, < 27 => ThermalBand.Mild, _ => ThermalBand.Hot };
    }
    public static bool CanReuseOnline(ForecastSnapshot forecast, WeatherArea area, DateOnly? localDay, DateTimeOffset now) =>
        SameDayAndArea(forecast, area, localDay) && now >= forecast.DownloadedAtUtc && now - forecast.DownloadedAtUtc <= TimeSpan.FromMinutes(30);
    public static bool CanGuideOutfits(ForecastSnapshot forecast, WeatherArea area, DateOnly? localDay, DateTimeOffset now, bool locationConfirmed) =>
        locationConfirmed && SameDayAndArea(forecast, area, localDay) && now >= forecast.DownloadedAtUtc && now - forecast.DownloadedAtUtc < TimeSpan.FromHours(24);
    public static TodayClimateContext BuildContext(ForecastSnapshot forecast, bool isSaved)
        // Legacy callers evaluate at the snapshot's explicit download instant.
        => BuildContext(forecast,isSaved,forecast.DownloadedAtUtc);
    public static TodayClimateContext BuildContext(ForecastSnapshot forecast, bool isSaved,DateTimeOffset now)
    {
        forecast=WeatherForecastValidation.NormalizeOptional(forecast);
        if(DailyWeatherSummary.GetZone(forecast.TimeZone) is not { } zone ||
            DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now,zone).DateTime)!=forecast.Day ||
            now<forecast.DownloadedAtUtc || now-forecast.DownloadedAtUtc>=TimeSpan.FromHours(24)) return TodayClimateContext.Empty;
        var localNow=TimeZoneInfo.ConvertTime(now,zone);
        var night=localNow.Hour>=20;
        var points=(forecast.Hourly??[]).Where(p=>p.InstantUtc>=now)
            .Select(p=>new{Point=p,Local=TimeZoneInfo.ConvertTime(p.InstantUtc,zone),Temperature=Finite(p.ApparentC)??Finite(p.TemperatureC)})
            .Where(p=>DateOnly.FromDateTime(p.Local.DateTime)==forecast.Day && p.Temperature is >= -100 and <=70).ToArray();
        var values=points.Where(p=>night ? p.Local.Hour>=20 : p.Local.Hour>=6 && p.Local.Hour<20)
            .Select(p=>p.Temperature!.Value).Order().ToArray();
        var representative=values.Length==0?Finite(forecast.ApparentC)??Finite(forecast.TemperatureC):
            values.Length%2==1?values[values.Length/2]:(values[values.Length/2-1]+values[values.Length/2])/2;
        if(representative is null && Finite(forecast.MinC) is { } min && Finite(forecast.MaxC) is { } max && min<=max)
            representative=(min+max)/2;
        var band=Classify(null,representative);
        var coolLater=values.Length>0 && !night && band is ThermalBand.Mild or ThermalBand.Hot &&
            points.Any(p=>p.Local.Hour>=20 && p.Temperature<14);
        return new(band,isSaved,Finite(forecast.RainProbability)>=60,Finite(forecast.DailyWindMaxKmh??forecast.WindKmh)>=35,coolLater)
        {IsApproximate=values.Length==0 && band!=ThermalBand.None};
    }
    private static double? Finite(double? value) => value is { } number && double.IsFinite(number) ? number : null;
    private static bool SameDayAndArea(ForecastSnapshot forecast, WeatherArea area, DateOnly? day) =>
        area.Cell.IsValid && forecast.Area.Cell.IsValid && forecast.Area.Cell == area.Cell && day == forecast.Day;
}
