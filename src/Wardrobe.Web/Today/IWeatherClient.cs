namespace Wardrobe.Web.Today;

public sealed record CityChoice(string Id, string Name, string? Region, string Country, GeoCell Cell);
public interface IWeatherClient
{
    Task<ForecastSnapshot> GetForecastAsync(WeatherArea area, CancellationToken cancellationToken);
    Task<IReadOnlyList<CityChoice>> SearchCitiesAsync(string query, CancellationToken cancellationToken);
}
