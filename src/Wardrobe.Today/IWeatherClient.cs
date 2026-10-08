using Wardrobe.Today.Models;
namespace Wardrobe.Today;
public interface IWeatherClient
{
    Task<ForecastSnapshot> GetForecastAsync(WeatherArea area, CancellationToken cancellationToken);
    Task<IReadOnlyList<CityChoice>> SearchCitiesAsync(string query, CancellationToken cancellationToken);
}
