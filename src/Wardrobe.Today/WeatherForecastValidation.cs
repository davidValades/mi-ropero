using System.Text.Json;
using System.Text.Json.Nodes;
using Wardrobe.Today.Models;

namespace Wardrobe.Today;

/// <summary>Optional cache extensions may be discarded in memory, never by rewriting the cache.</summary>
public static class WeatherForecastValidation
{
    public static bool IsKnownCode(int? code)=>code is null or 0 or 1 or 2 or 3 or 45 or 48 or 51 or 53 or 55 or 56 or 57 or 61 or 63 or 65 or 66 or 67 or 71 or 73 or 75 or 77 or 80 or 81 or 82 or 85 or 86 or 95 or 96 or 99;
    private static bool InRange(double? value,double min,double max)=>value is null || double.IsFinite(value.Value) && value>=min && value<=max;
    public static ForecastSnapshot NormalizeOptional(ForecastSnapshot forecast)
    {
        var hourly=ValidatedHourly(forecast);
        var code=IsKnownCode(forecast.DailyWeatherCode)?forecast.DailyWeatherCode:null;
        var wind=InRange(forecast.DailyWindMaxKmh,0,400)?forecast.DailyWindMaxKmh:null;
        return ReferenceEquals(hourly,forecast.Hourly) && code==forecast.DailyWeatherCode && wind==forecast.DailyWindMaxKmh
            ? forecast : forecast with {Hourly=hourly,DailyWeatherCode=code,DailyWindMaxKmh=wind};
    }
    public static IReadOnlyList<HourlyWeatherPoint>? ValidatedHourly(ForecastSnapshot forecast)
    {
        if(forecast.Hourly is null || DailyWeatherSummary.GetZone(forecast.TimeZone) is not { } zone) return null;
        DateTimeOffset? previous=null;
        foreach(var point in forecast.Hourly)
        {
            if(point is null || !InRange(point.TemperatureC,-100,70) || !InRange(point.ApparentC,-100,70) ||
                !InRange(point.WindKmh,0,400) || !InRange(point.RainProbability,0,100) || !IsKnownCode(point.WeatherCode) ||
                previous is { } before && point.InstantUtc<=before ||
                DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(point.InstantUtc,zone).DateTime)!=forecast.Day) return null;
            previous=point.InstantUtc;
        }
        return forecast.Hourly;
    }
    public static TodayWeatherRecord? DecodeRecord(string json,JsonSerializerOptions options)
    {
        var node=JsonNode.Parse(json);
        if(node is JsonObject root && root.FirstOrDefault(p=>p.Key.Equals("forecast",StringComparison.OrdinalIgnoreCase)).Value is JsonObject forecast)
        {
            foreach(var (name,type) in new[]{("hourly",typeof(IReadOnlyList<HourlyWeatherPoint>)),("dailyWeatherCode",typeof(int?)),("dailyWindMaxKmh",typeof(double?))})
            {
                var property=forecast.FirstOrDefault(p=>p.Key.Equals(name,StringComparison.OrdinalIgnoreCase));
                if(property.Value is null) continue;
                try { _=JsonSerializer.Deserialize(property.Value.ToJsonString(),type,options); }
                catch(JsonException){forecast.Remove(property.Key);}
            }
        }
        var record=JsonSerializer.Deserialize<TodayWeatherRecord>(node?.ToJsonString()??json,options);
        return record?.Forecast is { } snapshot ? record with {Forecast=NormalizeOptional(snapshot)} : record;
    }
}
