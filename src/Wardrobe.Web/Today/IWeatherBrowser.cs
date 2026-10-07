namespace Wardrobe.Web.Today;

public interface IWeatherBrowser
{
    Task<GeoLocationResult> GetPositionAsync(CancellationToken cancellationToken);
    Task<DateOnly?> GetDateAsync(string? timeZone, DateTimeOffset instantUtc, CancellationToken cancellationToken);
    Task<bool> IsOnlineAsync(CancellationToken cancellationToken);
}
