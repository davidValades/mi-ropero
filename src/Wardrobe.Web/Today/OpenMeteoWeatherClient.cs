using Microsoft.AspNetCore.Components.WebAssembly.Http;
namespace Wardrobe.Web.Today;

public sealed class OpenMeteoWeatherClient : IWeatherClient, Wardrobe.Today.IForecastWindowClient, IDisposable
{
    private readonly Wardrobe.Today.OpenMeteoWeatherClient _shared;
    public OpenMeteoWeatherClient(HttpClient client, TimeProvider clock) => _shared = new(client, clock, request =>
    {
        request.SetBrowserRequestCredentials(BrowserRequestCredentials.Omit);
        request.SetBrowserRequestOption("referrerPolicy", "no-referrer");
    });
    public Task<ForecastSnapshot> GetForecastAsync(WeatherArea area, CancellationToken ct) => _shared.GetForecastAsync(area, ct);
    public Task<IReadOnlyList<ForecastSnapshot>> GetFourDayForecastAsync(WeatherArea area, CancellationToken cancellationToken) => _shared.GetFourDayForecastAsync(area, cancellationToken);
    public Task<IReadOnlyList<CityChoice>> SearchCitiesAsync(string query, CancellationToken ct) => _shared.SearchCitiesAsync(query, ct);
    public void Dispose() => _shared.Dispose();
}
