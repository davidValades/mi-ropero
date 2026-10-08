using Wardrobe.Today.Models;
namespace Wardrobe.Today;
public interface IWeatherEnvironment
{
    Task<GeoLocationResult> GetPositionAsync(CancellationToken cancellationToken);
    Task<DateOnly?> GetDateAsync(string? timeZone, DateTimeOffset instantUtc, CancellationToken cancellationToken);
    Task<bool> IsOnlineAsync(CancellationToken cancellationToken);
}
