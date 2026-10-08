using Wardrobe.Today.Models;
namespace Wardrobe.Today;
public interface ITodayWeatherStore
{
    event Action? Invalidated;
    Task<TodayWeatherRecord> ReadAsync(Guid deviceId, CancellationToken cancellationToken);
    Task<TodayWeatherRecord?> ChangeSelectionAsync(Guid deviceId, long expectedGeneration, WeatherSelection next, CancellationToken cancellationToken);
    Task<bool> TrySaveForecastAsync(Guid deviceId, long generation, WeatherSelection expected, ForecastSnapshot forecast, CancellationToken cancellationToken);
    Task<TodayWeatherRecord?> ForgetAsync(Guid deviceId, long expectedGeneration, CancellationToken cancellationToken);
}
