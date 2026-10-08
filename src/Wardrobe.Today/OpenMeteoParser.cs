using System.Globalization;
using System.Text.Json;
using Wardrobe.Today.Models;

namespace Wardrobe.Today;

public static class OpenMeteoParser
{
    public static ForecastSnapshot ParseForecast(string json, WeatherArea area, DateTimeOffset downloadedAt)
    {
        using var document = JsonDocument.Parse(json); var root = document.RootElement;
        _ = GeoCell.Approximate(root.GetProperty("latitude").GetDouble(), root.GetProperty("longitude").GetDouble());
        var zone = root.GetProperty("timezone").GetString(); if (string.IsNullOrWhiteSpace(zone)) throw Invalid();
        var daily = root.GetProperty("daily"); var dates = daily.GetProperty("time");
        if (dates.ValueKind != JsonValueKind.Array || dates.GetArrayLength() != 1) throw Invalid();
        var dailyUnits = root.GetProperty("daily_units");
        ValidateTimeUnit(dates[0],dailyUnits);
        var day=LocalDay(dates[0],zone,true);
        var min = Number(daily, dailyUnits, "temperature_2m_min", "°C", true, -100, 70);
        var max = Number(daily, dailyUnits, "temperature_2m_max", "°C", true, -100, 70);
        if (min > max) throw Invalid();
        var rain = Number(daily, dailyUnits, "precipitation_probability_max", "%", true, 0, 100);
        var dailyCode=Code(Number(daily,dailyUnits,"weather_code","wmo code",true,0,999));
        var dailyWind=Number(daily,dailyUnits,"wind_speed_10m_max","km/h",true,0,400);
        double? temperature = null, apparent = null, wind = null; int? code = null;
        if (root.TryGetProperty("current", out var current) && current.ValueKind == JsonValueKind.Object)
        {
            var units = root.GetProperty("current_units");
            temperature = Number(current, units, "temperature_2m", "°C", false, -100, 70);
            apparent = Number(current, units, "apparent_temperature", "°C", false, -100, 70);
            wind = Number(current, units, "wind_speed_10m", "km/h", false, 0, 400);
            var weather = Number(current, units, "weather_code", "wmo code", false, 0, 999);
            if (weather is { } w) { if (w != Math.Truncate(w)) throw Invalid(); code = (int)w; }
            if (!current.TryGetProperty("time", out var time)) throw Invalid();
            ValidateTimeUnit(time,units);
            if (LocalDay(time,zone,false) != day) { temperature = apparent = wind = null; code = null; }
        }
        return new(area, day, zone, downloadedAt, temperature, apparent, min, max, code, wind, rain)
        { DailyWeatherCode=dailyCode,DailyWindMaxKmh=dailyWind,Hourly=Hourly(root,zone,day) };
    }

    private static int? Code(double? number)
    {
        if(number is null) return null;
        if(number!=Math.Truncate(number.Value)) throw Invalid();
        var code=(int)number;
        if(code is not (0 or 1 or 2 or 3 or 45 or 48 or 51 or 53 or 55 or 56 or 57 or 61 or 63 or 65 or 66 or 67 or 71 or 73 or 75 or 77 or 80 or 81 or 82 or 85 or 86 or 95 or 96 or 99)) throw Invalid();
        return code;
    }
    private static void ValidateTimeUnit(JsonElement value,JsonElement units)
    {
        if(units.TryGetProperty("time",out var unit) && unit.GetString()!=(value.ValueKind==JsonValueKind.Number?"unixtime":"iso8601")) throw Invalid();
    }
    private static DateTimeOffset UnixInstant(JsonElement value)
    {
        if(!value.TryGetInt64(out var seconds)) throw Invalid();
        try { return DateTimeOffset.FromUnixTimeSeconds(seconds); } catch(ArgumentOutOfRangeException) { throw Invalid(); }
    }
    private static DateOnly LocalDay(JsonElement value,string zone,bool daily)
    {
        if(value.ValueKind==JsonValueKind.Number)
        {
            if(DailyWeatherSummary.GetZone(zone) is not { } timeZone) throw Invalid();
            return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(UnixInstant(value),timeZone).DateTime);
        }
        if(value.ValueKind!=JsonValueKind.String) throw Invalid();
        if(daily && DateOnly.TryParseExact(value.GetString(),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var day)) return day;
        if(!daily && DateTime.TryParseExact(value.GetString(),["yyyy-MM-ddTHH:mm","yyyy-MM-ddTHH:mm:ss"],CultureInfo.InvariantCulture,DateTimeStyles.None,out var date)) return DateOnly.FromDateTime(date);
        throw Invalid();
    }
    private static IReadOnlyList<HourlyWeatherPoint>? Hourly(JsonElement root,string zone,DateOnly day)
    {
        if(!root.TryGetProperty("hourly",out var hourly) || hourly.ValueKind==JsonValueKind.Null || DailyWeatherSummary.GetZone(zone) is not { } timeZone) return null;
        try
        {
            var units=root.GetProperty("hourly_units"); var times=hourly.GetProperty("time");
            if(times.ValueKind!=JsonValueKind.Array || times.GetArrayLength()==0) return null;
            var count=times.GetArrayLength();
            var fields=new[]{("temperature_2m","°C",-100d,70d),("apparent_temperature","°C",-100d,70d),
                ("weather_code","wmo code",0d,999d),("precipitation_probability","%",0d,100d),("wind_speed_10m","km/h",0d,400d)};
            foreach(var (name,_,_,_) in fields)
                if(hourly.TryGetProperty(name,out var array) && array.ValueKind!=JsonValueKind.Null && (array.ValueKind!=JsonValueKind.Array || array.GetArrayLength()!=count)) throw Invalid();
            var result=new List<HourlyWeatherPoint>(); DateTimeOffset? previous=null;
            for(var index=0;index<count;index++)
            {
                var value=times[index]; ValidateTimeUnit(value,units); DateTimeOffset instant;
                if(value.ValueKind==JsonValueKind.Number) instant=UnixInstant(value);
                else
                {
                    if(value.ValueKind!=JsonValueKind.String || !DateTime.TryParseExact(value.GetString(),["yyyy-MM-ddTHH:mm","yyyy-MM-ddTHH:mm:ss"],CultureInfo.InvariantCulture,DateTimeStyles.None,out var local) || timeZone.IsInvalidTime(local)) throw Invalid();
                    if(timeZone.IsAmbiguousTime(local))
                    {
                        var candidates=timeZone.GetAmbiguousTimeOffsets(local).Select(offset=>new DateTimeOffset(local,offset).ToUniversalTime()).Order().ToArray();
                        if(times.EnumerateArray().Count(t=>t.ValueKind==JsonValueKind.String && t.GetString()==value.GetString())!=candidates.Length) throw Invalid();
                        var next=candidates.Where(c=>previous is null || c>previous).ToArray();
                        if(next.Length==0) throw Invalid(); instant=next[0];
                    }
                    else instant=new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local,timeZone),TimeSpan.Zero);
                }
                if(previous is { } before && instant<=before || DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant,timeZone).DateTime)!=day) throw Invalid();
                double? Read(int field)
                {
                    var (name,unit,min,max)=fields[field];
                    if(!hourly.TryGetProperty(name,out var array) || array.ValueKind==JsonValueKind.Null) return null;
                    return Numeric(array[index],units,name,unit,min,max);
                }
                result.Add(new(instant,Read(0),Read(1),Code(Read(2)),Read(3),Read(4))); previous=instant;
            }
            return result;
        }
        catch(Exception exception) when(exception is InvalidDataException or InvalidOperationException or KeyNotFoundException or FormatException or ArgumentException)
        { return null; }
    }
    private static double? Number(JsonElement section, JsonElement units, string name, string unit, bool array, double min, double max)
    {
        if (!section.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (array) { if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != 1) throw Invalid(); value = value[0]; }
        return Numeric(value,units,name,unit,min,max);
    }
    private static double? Numeric(JsonElement value,JsonElement units,string name,string unit,double min,double max)
    {
        if (value.ValueKind == JsonValueKind.Null) return null;
        if (!units.TryGetProperty(name, out var given) || given.GetString() != unit || value.ValueKind!=JsonValueKind.Number || !value.TryGetDouble(out var number) || !double.IsFinite(number) || number < min || number > max) throw Invalid();
        return number;
    }
    public static IReadOnlyList<CityChoice> ParseCities(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("results", out var cities)) return [];
        var result = new List<CityChoice>();
        foreach (var city in cities.EnumerateArray().Take(5))
        {
            var name = city.GetProperty("name").GetString(); var country = city.GetProperty("country").GetString();
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(country)) continue;
            result.Add(new(city.GetProperty("id").ToString(), name, city.TryGetProperty("admin1", out var region) ? region.GetString() : null, country,
                GeoCell.Approximate(city.GetProperty("latitude").GetDouble(), city.GetProperty("longitude").GetDouble())));
        }
        return result;
    }
    private static InvalidDataException Invalid() => new("La previsión recibida no es válida.");
}
