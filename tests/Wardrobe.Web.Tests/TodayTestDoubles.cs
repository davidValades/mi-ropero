using System.Net;
using System.Text;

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
