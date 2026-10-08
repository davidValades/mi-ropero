using System.Net;
using Wardrobe.Web.Today;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class OpenMeteoWeatherClientTests
{
    private static readonly WeatherArea Area = new(new(40.4, -3.7), "Madrid");
    [Fact]
    public async Task ForecastRequestHasOnlyPublicWeatherInputs()
    {
        var handler = new TodayHttpHandler();
        var result = await new OpenMeteoWeatherClient(new HttpClient(handler), new TodayClock()).GetForecastAsync(Area, default);
        Assert.Equal(21, result.TemperatureC); Assert.Equal(13, result.MinC);
        var request = handler.LastRequest!;
        Assert.Equal("api.open-meteo.com", request.RequestUri!.Host); Assert.Equal("https", request.RequestUri.Scheme);
        foreach (var part in new[] { "latitude=40.4", "longitude=-3.7", "forecast_days=1", "timezone=auto", "temperature_unit=celsius", "wind_speed_unit=kmh", "precipitation_probability_max", "timeformat=unixtime", "wind_speed_10m_max", "hourly=temperature_2m,apparent_temperature,weather_code,precipitation_probability,wind_speed_10m" })
            Assert.Contains(part, request.RequestUri.Query);
        Assert.False(request.Headers.Contains("Authorization")); Assert.False(request.Headers.Contains("Cookie"));
        var options = Assert.IsAssignableFrom<IDictionary<string, object>>(request.Options.Single(x => x.Key == "WebAssemblyFetchOptions").Value);
        Assert.Equal("omit", options["credentials"]); Assert.Equal("no-referrer", options["referrerPolicy"]);
    }
    [Theory]
    [InlineData("bad-json")]
    [InlineData("{}")]
    [InlineData("units")]
    [InlineData("date")]
    public void BadUnitsOrJsonDoNotBecomeZero(string problem)
    {
        var json = problem switch { "units" => TodayFixtures.Forecast.Replace("°C", "°F"), "date" => TodayFixtures.Forecast.Replace("2026-10-05", "wrong-date"), _ => problem };
        Assert.ThrowsAny<Exception>(() => OpenMeteoParser.ParseForecast(json, Area, new TodayClock().Now));
    }
    [Fact]
    public void MissingFieldsRemainNullAndOldCurrentIsNotToday()
    {
        var missing = TodayFixtures.Forecast.Replace("\"temperature_2m\":21", "\"temperature_2m\":null");
        Assert.Null(OpenMeteoParser.ParseForecast(missing, Area, new TodayClock().Now).TemperatureC);
        var old = TodayFixtures.Forecast.Replace("2026-10-05T14:00", "2026-10-04T14:00");
        Assert.Null(OpenMeteoParser.ParseForecast(old, Area, new TodayClock().Now).ApparentC);
    }
    [Fact]
    public async Task TooManyRequestsIsAnError()
    {
        var handler = new TodayHttpHandler { Status = HttpStatusCode.TooManyRequests };
        await Assert.ThrowsAsync<HttpRequestException>(() => new OpenMeteoWeatherClient(new HttpClient(handler), new TodayClock()).GetForecastAsync(Area, default));
    }
    [Fact]
    public void CitySearchRetainsAmbiguousChoices()
    {
        var cities = OpenMeteoParser.ParseCities("""{"results":[{"id":1,"name":"San José","latitude":40.416775,"longitude":-3.70379,"country":"España","admin1":"Madrid"},{"id":2,"name":"San José","latitude":9.9,"longitude":-84.1,"country":"Costa Rica","admin1":"San José"}]}""");
        Assert.Equal(2, cities.Count); Assert.Equal("España", cities[0].Country);
        Assert.Equal(new GeoCell(40.4, -3.7), cities[0].Cell); Assert.NotEqual(cities[0].Id, cities[1].Id);
    }
}
