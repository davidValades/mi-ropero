using Wardrobe.Today.Models;

namespace Wardrobe.Today;

public enum WeatherPeriod { Morning, Afternoon, Night }
public sealed record WeatherPeriodSummary(WeatherPeriod Period, double? MinC, double? MaxC,
    int? WeatherCode, double? RainProbability, double? WindMaxKmh);

public static class DailyWeatherSummary
{
    public static TimeZoneInfo? GetZone(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (TimeZoneNotFoundException) { return null; }
        catch (InvalidTimeZoneException) { return null; }
    }
    public static IReadOnlyList<WeatherPeriodSummary> BuildPeriods(ForecastSnapshot forecast)
    {
        if (GetZone(forecast.TimeZone) is not { } zone || WeatherForecastValidation.ValidatedHourly(forecast) is not { } hourly) return [];
        var points=hourly.Select(p=>new {Point=p,Local=TimeZoneInfo.ConvertTime(p.InstantUtc,zone)})
            .Where(p=>DateOnly.FromDateTime(p.Local.DateTime)==forecast.Day).ToArray();
        var result=new List<WeatherPeriodSummary>();
        foreach(var (period,start,end) in new[]{(WeatherPeriod.Morning,6,12),(WeatherPeriod.Afternoon,12,20),(WeatherPeriod.Night,20,24)})
        {
            var bucket=points.Where(p=>p.Local.Hour>=start && p.Local.Hour<end).Select(p=>p.Point).ToArray();
            if(bucket.Length==0) continue;
            var temperatures=bucket.Select(p=>p.TemperatureC).Where(v=>v.HasValue && double.IsFinite(v.Value)).Select(v=>v!.Value).ToArray();
            var code=bucket.Select(p=>p.WeatherCode).Where(c=>c.HasValue).OrderByDescending(c=>Severity(c!.Value)).ThenByDescending(c=>c).FirstOrDefault();
            result.Add(new(period,temperatures.Length==0?null:temperatures.Min(),temperatures.Length==0?null:temperatures.Max(),code,
                Max(bucket.Select(p=>p.RainProbability)),Max(bucket.Select(p=>p.WindKmh))));
        }
        return result;
    }
    private static double? Max(IEnumerable<double?> values) => values.Where(v=>v.HasValue && double.IsFinite(v.Value)).DefaultIfEmpty().Max();
    private static int Severity(int code) => code switch {95 or 96 or 99=>7,71 or 73 or 75 or 77 or 85 or 86=>6,
        51 or 53 or 55 or 56 or 57 or 61 or 63 or 65 or 66 or 67 or 80 or 81 or 82=>5,45 or 48=>4,3=>3,2=>2,1=>1,_=>0};
}
