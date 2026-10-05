namespace Wardrobe.Web.Today;

public enum GeolocationProblem { Denied, Timeout, Unavailable, Unsupported, Invalid }
public sealed record GeoLocationResult(GeoCell? Cell, GeolocationProblem? Problem);
public interface IWeatherBrowser
{
    Task<GeoLocationResult> GetPositionAsync(CancellationToken cancellationToken);
    Task<DateOnly?> GetDateAsync(string? timeZone, DateTimeOffset instantUtc, CancellationToken cancellationToken);
    Task<bool> IsOnlineAsync(CancellationToken cancellationToken);
}
