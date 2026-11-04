using Wardrobe.Today.Models;

namespace Wardrobe.Today;

public interface IForecastWindowClient
{
    Task<IReadOnlyList<ForecastSnapshot>> GetFourDayForecastAsync(WeatherArea area, CancellationToken cancellationToken);
}
