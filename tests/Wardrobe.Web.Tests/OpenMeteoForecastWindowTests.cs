using System.Net;
using System.Text.Json.Nodes;
using Wardrobe.Today;
using Wardrobe.Today.Models;
using Xunit;
using WebWeatherClient = Wardrobe.Web.Today.OpenMeteoWeatherClient;

namespace Wardrobe.Web.Tests;

public sealed class OpenMeteoForecastWindowTests
{
    private static readonly WeatherArea Area = new(new(40.4, -3.7), "Madrid");
    private static readonly DateTimeOffset DownloadedAt = new(2026, 11, 4, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task FourDayRequestUsesOnePublicDailyAndHourlyQueryWithoutBrowserIdentity()
    {
        var handler = new WindowHandler(Payload().ToJsonString());
        using var client = new WebWeatherClient(new HttpClient(handler), new TodayClock { Now = DownloadedAt });

        var result = await ((IForecastWindowClient)client).GetFourDayForecastAsync(Area, default);

        Assert.Equal(4, result.Count);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("https", request.RequestUri!.Scheme);
        Assert.Equal("api.open-meteo.com", request.RequestUri.Host);
        var query = request.RequestUri.Query;
        foreach (var part in new[] { "latitude=40.4", "longitude=-3.7", "forecast_days=4", "timezone=auto",
            "timeformat=unixtime", "temperature_unit=celsius", "wind_speed_unit=kmh",
            "daily=temperature_2m_min,temperature_2m_max,precipitation_probability_max,weather_code,wind_speed_10m_max",
            "hourly=temperature_2m,apparent_temperature,weather_code,precipitation_probability,wind_speed_10m" })
            Assert.Contains(part, query);
        Assert.DoesNotContain("&current=", query);
        Assert.False(request.Headers.Contains("Authorization"));
        Assert.False(request.Headers.Contains("Cookie"));
        Assert.Null(request.Headers.Referrer);
        var options = Assert.IsAssignableFrom<IDictionary<string, object>>(
            request.Options.Single(option => option.Key == "WebAssemblyFetchOptions").Value);
        Assert.Equal("omit", options["credentials"]);
        Assert.Equal("no-referrer", options["referrerPolicy"]);
    }

    [Fact]
    public async Task SharedClientConfiguresBothOperationsAndKeepsDailyRequestUnchanged()
    {
        var handler = new WindowHandler(Payload().ToJsonString());
        var configured = new List<HttpRequestMessage>();
        using var client = new Wardrobe.Today.OpenMeteoWeatherClient(new HttpClient(handler),
            new TodayClock { Now = DownloadedAt }, configured.Add);

        var window = await ((IForecastWindowClient)client).GetFourDayForecastAsync(Area, default);
        handler.Body = TodayFixtures.Forecast;
        var daily = await client.GetForecastAsync(Area, default);

        Assert.Equal(4, window.Count);
        Assert.Equal(21, daily.TemperatureC);
        Assert.Equal(new DateOnly(2026, 10, 5), daily.Day);
        Assert.Equal(handler.Requests, configured);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains("forecast_days=1&timezone=auto&timeformat=unixtime", handler.Requests[1].RequestUri!.Query);
        Assert.Contains("&current=temperature_2m,apparent_temperature,weather_code,wind_speed_10m", handler.Requests[1].RequestUri!.Query);
    }

    [Fact]
    public void ParseFourDayForecastPreservesDailyValuesAndLocalHourlyBuckets()
    {
        var result = Parse(Payload());

        Assert.Equal(new[] { new DateOnly(2026, 11, 4), new(2026, 11, 5), new(2026, 11, 6), new(2026, 11, 7) }, result.Select(day => day.Day));
        Assert.Equal(new double?[] { 4, 5, 6, 7 }, result.Select(day => day.MinC));
        Assert.Equal(new double?[] { 14, 15, 16, 17 }, result.Select(day => day.MaxC));
        Assert.Equal(new double?[] { 10, 20, 30, 40 }, result.Select(day => day.RainProbability));
        Assert.Equal(new int?[] { 0, 3, 61, 95 }, result.Select(day => day.DailyWeatherCode));
        Assert.Equal(new double?[] { 11, 22, 33, 44 }, result.Select(day => day.DailyWindMaxKmh));
        for (var index = 0; index < 4; index++)
        {
            var forecast = result[index];
            Assert.Equal(Area, forecast.Area);
            Assert.Equal("Europe/Madrid", forecast.TimeZone);
            Assert.Equal(DownloadedAt, forecast.DownloadedAtUtc);
            Assert.NotNull(forecast.Hourly);
            Assert.Equal(24, forecast.Hourly.Count);
            Assert.Equal(8 + index, forecast.Hourly[0].TemperatureC);
            Assert.Equal(7 + index, forecast.Hourly[0].ApparentC);
            Assert.Equal(index, forecast.Hourly[0].WeatherCode);
            Assert.Equal(index * 10, forecast.Hourly[0].RainProbability);
            Assert.Equal(5 + index, forecast.Hourly[0].WindKmh);
            Assert.Equal(new DateTimeOffset(2026, 11, 3 + index, 23, 0, 0, TimeSpan.Zero), forecast.Hourly[0].InstantUtc);
            Assert.All(forecast.Hourly, point => Assert.Equal(forecast.Day,
                DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(point.InstantUtc, forecast.TimeZone).DateTime)));
        }
    }

    [Fact]
    public void ParseFourDayForecastDoesNotReuseCurrentWeatherForAnyDay()
    {
        var payload = Payload();
        payload["current_units"] = JsonNode.Parse("""{"time":"unixtime","temperature_2m":"°C","apparent_temperature":"°C","weather_code":"wmo code","wind_speed_10m":"km/h"}""");
        payload["current"] = JsonNode.Parse("""{"time":1793793600,"temperature_2m":60,"apparent_temperature":59,"weather_code":0,"wind_speed_10m":80}""");

        Assert.All(Parse(payload), day =>
        {
            Assert.Null(day.TemperatureC);
            Assert.Null(day.ApparentC);
            Assert.Null(day.WeatherCode);
            Assert.Null(day.WindKmh);
        });
    }

    [Fact]
    public void ParseFourDayForecastPreservesMissingWeatherAsNull()
    {
        var payload = Payload();
        payload["daily"]!["temperature_2m_min"]![2] = null;
        payload["daily"]!.AsObject().Remove("wind_speed_10m_max");
        payload["hourly"]!["temperature_2m"]![48] = null;
        payload["hourly"]!.AsObject().Remove("apparent_temperature");

        var result = Parse(payload);

        Assert.Null(result[2].MinC);
        Assert.Equal(16, result[2].MaxC);
        Assert.All(result, day => Assert.Null(day.DailyWindMaxKmh));
        Assert.Null(result[2].Hourly![0].TemperatureC);
        Assert.All(result.SelectMany(day => day.Hourly!), point => Assert.Null(point.ApparentC));
    }

    [Theory]
    [InlineData(2026, 3, 28, 23)]
    [InlineData(2026, 10, 24, 25)]
    public void ParseFourDayForecastUsesLocalDaysAcrossDaylightSavingTransitions(int year, int month, int day, int transitionHours)
    {
        var result = Parse(Payload(firstDay: new DateOnly(year, month, day)));

        Assert.Equal(new DateOnly(year, month, day).AddDays(1), result[1].Day);
        Assert.Equal(transitionHours, result[1].Hourly!.Count);
        Assert.Equal(24, result[0].Hourly!.Count);
        Assert.Equal(24, result[2].Hourly!.Count);
        Assert.Equal(24, result[3].Hourly!.Count);
        var instants = result.SelectMany(forecast => forecast.Hourly!).Select(point => point.InstantUtc).ToArray();
        Assert.Equal(instants.Length, instants.Distinct().Count());
        Assert.Equal(instants.Order(), instants);
    }

    [Theory]
    [InlineData("Pacific/Kiritimati", 14)]
    [InlineData("America/Los_Angeles", -8)]
    public void ParseFourDayForecastUsesResponseTimezoneRatherThanUtcDates(string zone, int offsetHours)
    {
        var result = Parse(Payload(zone));

        Assert.Equal(new DateOnly(2026, 11, 4), result[0].Day);
        Assert.Equal(new DateTimeOffset(2026, 11, 4, 0, 0, 0, TimeSpan.FromHours(offsetHours)).ToUniversalTime(), result[0].Hourly![0].InstantUtc);
        Assert.All(result, day => Assert.Equal(zone, day.TimeZone));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(5)]
    public void ParseFourDayForecastRejectsDailyCountOtherThanFour(int count)
    {
        var payload = Payload();
        payload["daily"]!["time"] = new JsonArray(Enumerable.Range(0, count).Select(index => JsonValue.Create(1793746800L + index * 86400L)).ToArray());
        Assert.Throws<InvalidDataException>(() => Parse(payload));
    }

    [Theory]
    [InlineData("temperature_2m_min")]
    [InlineData("temperature_2m_max")]
    [InlineData("precipitation_probability_max")]
    [InlineData("weather_code")]
    [InlineData("wind_speed_10m_max")]
    public void ParseFourDayForecastRejectsInconsistentDailyArrays(string field)
    {
        var payload = Payload();
        payload["daily"]![field]!.AsArray().RemoveAt(3);
        Assert.Throws<InvalidDataException>(() => Parse(payload));
    }

    [Theory]
    [InlineData("temperature_2m")]
    [InlineData("apparent_temperature")]
    [InlineData("weather_code")]
    [InlineData("precipitation_probability")]
    [InlineData("wind_speed_10m")]
    public void ParseFourDayForecastRejectsInconsistentHourlyArrays(string field)
    {
        var payload = Payload();
        payload["hourly"]![field]!.AsArray().RemoveAt(95);
        Assert.Throws<InvalidDataException>(() => Parse(payload));
    }

    [Theory]
    [InlineData("daily_units", "time")]
    [InlineData("daily_units", "temperature_2m_min")]
    [InlineData("daily_units", "temperature_2m_max")]
    [InlineData("daily_units", "precipitation_probability_max")]
    [InlineData("daily_units", "weather_code")]
    [InlineData("daily_units", "wind_speed_10m_max")]
    [InlineData("hourly_units", "time")]
    [InlineData("hourly_units", "temperature_2m")]
    [InlineData("hourly_units", "apparent_temperature")]
    [InlineData("hourly_units", "weather_code")]
    [InlineData("hourly_units", "precipitation_probability")]
    [InlineData("hourly_units", "wind_speed_10m")]
    public void ParseFourDayForecastRejectsUnknownUnits(string section, string field)
    {
        var payload = Payload();
        payload[section]![field] = "unknown";
        Assert.Throws<InvalidDataException>(() => Parse(payload));
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("gap")]
    [InlineData("reversed")]
    public void ParseFourDayForecastRejectsDuplicateOrNonconsecutiveDays(string problem)
    {
        var payload = Payload();
        var days = payload["daily"]!["time"]!.AsArray();
        days[1] = days[0]!.GetValue<long>() + (problem == "duplicate" ? 0 : problem == "gap" ? 172800 : -86400);
        Assert.Throws<InvalidDataException>(() => Parse(payload));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Unknown/Zone")]
    public void ParseFourDayForecastRejectsInvalidTimezone(string zone)
    {
        var payload = Payload();
        payload["timezone"] = zone;
        Assert.Throws<InvalidDataException>(() => Parse(payload));
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("reversed")]
    [InlineData("outside-window")]
    public void ParseFourDayForecastRejectsInvalidHourlyTimeline(string problem)
    {
        var payload = Payload();
        var hours = payload["hourly"]!["time"]!.AsArray();
        hours[1] = hours[0]!.GetValue<long>() + (problem == "duplicate" ? 0 : problem == "reversed" ? -3600 : 345600);
        Assert.Throws<InvalidDataException>(() => Parse(payload));
    }

    [Fact]
    public void ParseFourDayForecastRejectsDayWithoutHourlyPoints()
    {
        var payload = Payload();
        foreach (var field in payload["hourly"]!.AsObject())
            for (var index = 0; index < 24; index++) field.Value!.AsArray().RemoveAt(24);
        Assert.Throws<InvalidDataException>(() => Parse(payload));
    }

    [Theory]
    [InlineData("temperature_2m", 71)]
    [InlineData("apparent_temperature", -101)]
    [InlineData("weather_code", 4)]
    [InlineData("precipitation_probability", 101)]
    [InlineData("wind_speed_10m", -1)]
    public void ParseFourDayForecastRejectsInvalidHourlyValuesInsteadOfDiscardingHours(string field, int value)
    {
        var payload = Payload();
        payload["hourly"]![field]![25] = value;
        Assert.Throws<InvalidDataException>(() => Parse(payload));
    }

    [Fact]
    public async Task FourDayRequestUsesNewAreaAndResponseTimezoneOnEveryCall()
    {
        var handler = new WindowHandler(Payload().ToJsonString());
        using var client = new WebWeatherClient(new HttpClient(handler), new TodayClock { Now = DownloadedAt });
        IForecastWindowClient forecastClient = client;
        var madrid = await forecastClient.GetFourDayForecastAsync(Area, default);
        handler.Body = Payload("America/Los_Angeles").ToJsonString();
        var nextArea = new WeatherArea(new(34.1, -118.2), "Los Angeles");
        var losAngeles = await forecastClient.GetFourDayForecastAsync(nextArea, default);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains("latitude=34.1&longitude=-118.2", handler.Requests[1].RequestUri!.Query);
        Assert.All(madrid, day => Assert.Equal(Area, day.Area));
        Assert.All(losAngeles, day => { Assert.Equal(nextArea, day.Area); Assert.Equal("America/Los_Angeles", day.TimeZone); });
        Assert.NotEqual(madrid[0].Hourly![0].InstantUtc, losAngeles[0].Hourly![0].InstantUtc);
    }

    [Fact]
    public async Task FourDayRequestRejectsInvalidAreaBeforeSending()
    {
        var handler = new WindowHandler(Payload().ToJsonString());
        using var client = new WebWeatherClient(new HttpClient(handler), new TodayClock());
        await Assert.ThrowsAsync<ArgumentException>(() => ((IForecastWindowClient)client)
            .GetFourDayForecastAsync(new(new(40.41, -3.7), "Invalid"), default));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task FourDayRequestPropagatesHttpFailure()
    {
        var handler = new WindowHandler(Payload().ToJsonString()) { Status = HttpStatusCode.TooManyRequests };
        using var client = new WebWeatherClient(new HttpClient(handler), new TodayClock());
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => ((IForecastWindowClient)client).GetFourDayForecastAsync(Area, default));
        Assert.Equal(HttpStatusCode.TooManyRequests, error.StatusCode);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task FourDayRequestPropagatesCancellationToTransport()
    {
        using var cancellation = new CancellationTokenSource();
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new WindowHandler(Payload().ToJsonString()) { Pending = pending };
        using var client = new WebWeatherClient(new HttpClient(handler), new TodayClock());
        var request = ((IForecastWindowClient)client).GetFourDayForecastAsync(Area, cancellation.Token);
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        Assert.True(handler.RequestToken.IsCancellationRequested);
    }

    private static IReadOnlyList<ForecastSnapshot> Parse(JsonObject payload) =>
        OpenMeteoForecastWindowParser.ParseForecast(payload.ToJsonString(), Area, DownloadedAt);

    private static JsonObject Payload(string zoneId = "Europe/Madrid", DateOnly? firstDay = null)
    {
        var day = firstDay ?? new DateOnly(2026, 11, 4);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        DateTimeOffset Midnight(DateOnly date) => new(TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(TimeOnly.MinValue), zone), TimeSpan.Zero);
        var dailyTimes = new JsonArray();
        for (var index = 0; index < 4; index++) dailyTimes.Add(Midnight(day.AddDays(index)).ToUnixTimeSeconds());
        var hourly = new JsonObject();
        foreach (var field in new[] { "time", "temperature_2m", "apparent_temperature", "weather_code", "precipitation_probability", "wind_speed_10m" })
            hourly[field] = new JsonArray();
        for (var instant = Midnight(day); instant < Midnight(day.AddDays(4)); instant = instant.AddHours(1))
        {
            var localDay = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);
            var index = localDay.DayNumber - day.DayNumber;
            hourly["time"]!.AsArray().Add(instant.ToUnixTimeSeconds());
            hourly["temperature_2m"]!.AsArray().Add(8 + index);
            hourly["apparent_temperature"]!.AsArray().Add(7 + index);
            hourly["weather_code"]!.AsArray().Add(index);
            hourly["precipitation_probability"]!.AsArray().Add(index * 10);
            hourly["wind_speed_10m"]!.AsArray().Add(5 + index);
        }
        return new JsonObject
        {
            ["latitude"] = 40.4, ["longitude"] = -3.7, ["timezone"] = zoneId,
            ["daily_units"] = JsonNode.Parse("""{"time":"unixtime","temperature_2m_min":"°C","temperature_2m_max":"°C","precipitation_probability_max":"%","weather_code":"wmo code","wind_speed_10m_max":"km/h"}"""),
            ["daily"] = new JsonObject
            {
                ["time"] = dailyTimes,
                ["temperature_2m_min"] = new JsonArray(4, 5, 6, 7),
                ["temperature_2m_max"] = new JsonArray(14, 15, 16, 17),
                ["precipitation_probability_max"] = new JsonArray(10, 20, 30, 40),
                ["weather_code"] = new JsonArray(0, 3, 61, 95),
                ["wind_speed_10m_max"] = new JsonArray(11, 22, 33, 44)
            },
            ["hourly_units"] = JsonNode.Parse("""{"time":"unixtime","temperature_2m":"°C","apparent_temperature":"°C","weather_code":"wmo code","precipitation_probability":"%","wind_speed_10m":"km/h"}"""),
            ["hourly"] = hourly
        };
    }

    private sealed class WindowHandler(string body) : HttpMessageHandler
    {
        public string Body { get; set; } = body;
        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;
        public List<HttpRequestMessage> Requests { get; } = [];
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource? Pending { get; init; }
        public CancellationToken RequestToken { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            RequestToken = cancellationToken;
            Started.TrySetResult();
            if (Pending is not null) await Pending.Task.WaitAsync(cancellationToken);
            return new HttpResponseMessage(Status) { Content = new StringContent(Body) };
        }
    }
}
