using System.Net;
using System.Text;
using Wardrobe.Web.Today;

namespace Wardrobe.Web.Tests;

internal sealed class TodayClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = DateTimeOffset.Parse("2026-10-05T12:00:00Z");
    public override DateTimeOffset GetUtcNow() => Now;
}
internal sealed class TodayHttpHandler : HttpMessageHandler
{
    public HttpRequestMessage? LastRequest { get; private set; }
    public string Body { get; set; } = TodayFixtures.Forecast;
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        LastRequest = request;
        return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(Body, Encoding.UTF8, "application/json") });
    }
}
internal static class TodayFixtures
{
    internal const string Forecast = """
        {"latitude":40.4,"longitude":-3.7,"timezone":"Europe/Madrid","utc_offset_seconds":7200,
         "current_units":{"time":"iso8601","interval":"seconds","temperature_2m":"°C","apparent_temperature":"°C","weather_code":"wmo code","wind_speed_10m":"km/h"},
         "current":{"time":"2026-10-05T14:00","interval":900,"temperature_2m":21,"apparent_temperature":20,"weather_code":0,"wind_speed_10m":10},
         "daily_units":{"time":"iso8601","temperature_2m_min":"°C","temperature_2m_max":"°C","precipitation_probability_max":"%"},
         "daily":{"time":["2026-10-05"],"temperature_2m_min":[13],"temperature_2m_max":[25],"precipitation_probability_max":[20]}}
        """;
}

internal sealed class TodayBrowser : IWeatherBrowser
{
    public bool Online { get; set; } = true;
    public int PositionCalls { get; private set; }
    public GeoLocationResult Position { get; set; } = new(new(40.4, -3.7), null);
    public TaskCompletionSource<GeoLocationResult>? Pending { get; set; }
    public DateOnly Day { get; set; } = new(2026, 10, 5);
    public Task<GeoLocationResult> GetPositionAsync(CancellationToken ct) { PositionCalls++; return Pending?.Task ?? Task.FromResult(Position); }
    public Task<DateOnly?> GetDateAsync(string? zone, DateTimeOffset instant, CancellationToken ct) => Task.FromResult<DateOnly?>(zone == "invalid" ? null : Day);
    public Task<bool> IsOnlineAsync(CancellationToken ct) => Task.FromResult(Online);
}
internal sealed class TodayClient : IWeatherClient
{
    public int Calls { get; private set; }
    public TaskCompletionSource<ForecastSnapshot>? Pending { get; set; }
    public string Zone { get; set; } = "Europe/Madrid";
    public TaskCompletionSource<IReadOnlyList<CityChoice>>? PendingCities { get; set; }
    public Task<ForecastSnapshot> GetForecastAsync(WeatherArea area, CancellationToken ct)
    {
        Calls++;
        return Pending?.Task ?? Task.FromResult(new ForecastSnapshot(area, new(2026, 10, 5), Zone, new TodayClock().Now, 21, 20, 13, 25, 0, 10, 20));
    }
    public Task<IReadOnlyList<CityChoice>> SearchCitiesAsync(string query, CancellationToken ct) => PendingCities?.Task ?? Task.FromResult<IReadOnlyList<CityChoice>>([]);
}
internal sealed class TodayStore : ITodayWeatherStore
{
    public TodayWeatherRecord Record { get; set; } = new(1, null, 0, WeatherSelection.None, null);
    public bool FailWrites { get; set; }
    public int Writes { get; private set; }
    public TaskCompletionSource<TodayWeatherRecord>? PendingRead { get; set; }
    public int Reads { get; private set; }
    public Action? AfterRead { get; set; }
    public event Action? Invalidated;
    public void Invalidate() => Invalidated?.Invoke();
    public Task<TodayWeatherRecord> ReadAsync(Guid id, CancellationToken ct)
    {
        Reads++;var result=PendingRead?.Task ?? Task.FromResult(Record with { DeviceId = id });AfterRead?.Invoke();return result;
    }
    public Task<TodayWeatherRecord?> ChangeSelectionAsync(Guid id, long gen, WeatherSelection next, CancellationToken ct)
    {
        if (FailWrites) throw new IOException();
        if (Record.Generation != gen) return Task.FromResult<TodayWeatherRecord?>(null);
        Record = Record with { DeviceId = id, Generation = gen + 1, Selection = next, Forecast = Record.Selection.Area?.Cell == next.Area?.Cell ? Record.Forecast : null };
        return Task.FromResult<TodayWeatherRecord?>(Record);
    }
    public Task<bool> TrySaveForecastAsync(Guid id, long gen, WeatherSelection selection, ForecastSnapshot forecast, CancellationToken ct)
    {
        if (FailWrites) throw new IOException();
        if (gen != Record.Generation || selection != Record.Selection) return Task.FromResult(false);
        Writes++; Record = Record with { Forecast = forecast }; return Task.FromResult(true);
    }
    public Task<TodayWeatherRecord?> ForgetAsync(Guid id, long gen, CancellationToken ct) => ChangeSelectionAsync(id, gen, WeatherSelection.None, ct);
}
