using System.Collections;
using System.Text.Json;
using System.Text.Json.Nodes;
using Wardrobe.Today;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class DailyWeatherSummaryTests
{
    private static readonly WeatherArea Area = new(new(40.4,-3.7),"Madrid");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-10-05T12:00:00Z");
    private static T? Read<T>(object value,string name)
    {
        var property=value.GetType().GetProperty(name); Assert.NotNull(property);
        return (T?)property.GetValue(value);
    }
    private static object[] Periods(ForecastSnapshot forecast)
    {
        var type=typeof(ForecastSnapshot).Assembly.GetType("Wardrobe.Today.DailyWeatherSummary"); Assert.NotNull(type);
        return ((IEnumerable)type.GetMethod("BuildPeriods")!.Invoke(null,[forecast])!).Cast<object>().ToArray();
    }
    internal static string Payload(string zone="Europe/Madrid", string day="2026-10-05", string[]? hours=null)
    {
        var root=JsonNode.Parse(TodayFixtures.Forecast)!.AsObject();
        root["timezone"]=zone;
        root["daily"]!["time"]=new JsonArray(day);
        root["daily"]!["weather_code"]=new JsonArray(61);
        root["daily"]!["wind_speed_10m_max"]=new JsonArray(40);
        root["daily_units"]!["weather_code"]="wmo code";
        root["daily_units"]!["wind_speed_10m_max"]="km/h";
        if(hours is not null)
        {
            var count=hours.Length;
            root["hourly"]=new JsonObject {
                ["time"]=new JsonArray(hours.Select(h=>(JsonNode?)JsonValue.Create(h)).ToArray()),
                ["temperature_2m"]=new JsonArray(Enumerable.Range(0,count).Select(i=>(JsonNode?)JsonValue.Create(18+i)).ToArray()),
                ["apparent_temperature"]=new JsonArray(Enumerable.Range(0,count).Select(i=>(JsonNode?)JsonValue.Create(17+i)).ToArray()),
                ["weather_code"]=new JsonArray(Enumerable.Range(0,count).Select(i=>(JsonNode?)JsonValue.Create(i==0?95:85)).ToArray()),
                ["precipitation_probability"]=new JsonArray(Enumerable.Range(0,count).Select(i=>(JsonNode?)JsonValue.Create(65)).ToArray()),
                ["wind_speed_10m"]=new JsonArray(Enumerable.Range(0,count).Select(i=>(JsonNode?)JsonValue.Create(15)).ToArray())
            };
            root["hourly_units"]=new JsonObject { ["temperature_2m"]="°C",["apparent_temperature"]="°C",["weather_code"]="wmo code",["precipitation_probability"]="%",["wind_speed_10m"]="km/h" };
        }
        return root.ToJsonString();
    }
    [Fact] public void DailyCodeDoesNotUseCurrentCode()
    {
        var forecast=OpenMeteoParser.ParseForecast(Payload(),Area,Now);
        Assert.Equal(61,Read<int?>(forecast,"DailyWeatherCode"));
        Assert.Equal(40,Read<double?>(forecast,"DailyWindMaxKmh"));
        Assert.NotEqual(forecast.WeatherCode,Read<int?>(forecast,"DailyWeatherCode"));
    }
    [Fact] public void MissingHourlyLeavesDailySummary()
    {
        var forecast=OpenMeteoParser.ParseForecast(Payload(),Area,Now);
        Assert.Null(Read<object>(forecast,"Hourly")); Assert.Empty(Periods(forecast));
        Assert.Equal(13,forecast.MinC); Assert.Equal(25,forecast.MaxC);
    }
    [Theory] [InlineData("length")] [InlineData("range")] [InlineData("units")]
    public void MalformedHourlyDoesNotEraseDaily(string problem)
    {
        var json=JsonNode.Parse(Payload(hours:["2026-10-05T06:00","2026-10-05T07:00"]))!;
        if(problem=="length") json["hourly"]!["temperature_2m"]=new JsonArray(15);
        if(problem=="range") json["hourly"]!["temperature_2m"]![0]=999;
        if(problem=="units") json["hourly_units"]!["temperature_2m"]="°F";
        var forecast=OpenMeteoParser.ParseForecast(json.ToJsonString(),Area,Now);
        Assert.Null(Read<object>(forecast,"Hourly")); Assert.Equal(13,forecast.MinC); Assert.Equal(61,Read<int?>(forecast,"DailyWeatherCode"));
    }
    [Fact] public void PeriodsUseForecastTimezoneAndExplicitSeverity()
    {
        var forecast=OpenMeteoParser.ParseForecast(Payload(hours:["2026-10-05T06:00","2026-10-05T07:00","2026-10-05T12:00","2026-10-05T20:00"]),Area,Now);
        var periods=Periods(forecast); Assert.Equal(3,periods.Length);
        Assert.Equal("Morning",Read<object>(periods[0],"Period")!.ToString());
        Assert.Equal(18,Read<double?>(periods[0],"MinC")); Assert.Equal(19,Read<double?>(periods[0],"MaxC"));
        Assert.Equal(95,Read<int?>(periods[0],"WeatherCode"));
        Assert.Equal("Afternoon",Read<object>(periods[1],"Period")!.ToString());
        Assert.Equal(20,Read<double?>(periods[1],"MinC"));
        Assert.Empty(Periods(forecast with {TimeZone="Unknown/Zone"}));
    }
    [Fact] public void RepeatedLocalHourKeepsDistinctInstants()
    {
        var forecast=OpenMeteoParser.ParseForecast(Payload(day:"2026-10-25",hours:["2026-10-25T02:00","2026-10-25T02:00"]),Area,Now);
        var points=Read<IEnumerable>(forecast,"Hourly")!.Cast<object>().ToArray(); Assert.Equal(2,points.Length);
        Assert.Equal(DateTimeOffset.Parse("2026-10-25T00:00:00Z"),Read<DateTimeOffset>(points[0],"InstantUtc"));
        Assert.Equal(DateTimeOffset.Parse("2026-10-25T01:00:00Z"),Read<DateTimeOffset>(points[1],"InstantUtc"));
    }
    [Fact] public void UnixTimestampsKeepProviderLocalDateAndBuckets()
    {
        var json=JsonNode.Parse(Payload(hours:["2026-10-05T06:00","2026-10-05T12:00"]))!;
        json["daily"]!["time"]=new JsonArray(DateTimeOffset.Parse("2026-10-04T22:00:00Z").ToUnixTimeSeconds());
        json["current"]!["time"]=Now.ToUnixTimeSeconds();
        json["hourly"]!["time"]=new JsonArray(Now.AddHours(-8).ToUnixTimeSeconds(),Now.AddHours(-2).ToUnixTimeSeconds());
        json["daily_units"]!["time"]="unixtime"; json["current_units"]!["time"]="unixtime"; json["hourly_units"]!["time"]="unixtime";
        var forecast=OpenMeteoParser.ParseForecast(json.ToJsonString(),Area,Now);
        Assert.Equal(new DateOnly(2026,10,5),forecast.Day);
        Assert.Equal(2,Periods(forecast).Length);
        Assert.NotNull(forecast.TemperatureC);
    }
    [Fact] public void LegacyForecastCacheRoundTrips()
    {
        var original=OpenMeteoParser.ParseForecast(TodayFixtures.Forecast,Area,Now);
        var restored=JsonSerializer.Deserialize<ForecastSnapshot>(JsonSerializer.Serialize(original))!;
        Assert.Equal(original,restored);
        Assert.Null(Read<object>(restored,"Hourly")); Assert.Null(Read<int?>(restored,"DailyWeatherCode"));
    }
}
