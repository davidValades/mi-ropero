using Wardrobe.Today.Models;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
namespace Wardrobe.App.Today;
public enum NativeLocationAccess { Allowed, Denied, Unsupported }
public interface INativeGeolocationApi
{
    Task<NativeLocationAccess> RequestAccessAsync(CancellationToken cancellationToken);
    Task<(double Latitude, double Longitude)> GetPositionAsync(CancellationToken cancellationToken);
}
public sealed class DesktopWeatherEnvironment(INativeGeolocationApi api, TimeProvider clock) : Wardrobe.Today.IWeatherEnvironment
{
    private int _permissionRequest;
    public void PermitPermissionRequest() => Interlocked.Exchange(ref _permissionRequest, 1);
    public async Task<GeoLocationResult> GetPositionAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10), clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        try
        {
            if (Interlocked.Exchange(ref _permissionRequest, 0) == 1)
            {
                var access = await api.RequestAccessAsync(linked.Token).WaitAsync(linked.Token).ConfigureAwait(false);
                if (access == NativeLocationAccess.Denied) return new(null, GeolocationProblem.Denied);
                if (access == NativeLocationAccess.Unsupported) return new(null, GeolocationProblem.Unsupported);
            }
            var position = await api.GetPositionAsync(linked.Token).WaitAsync(linked.Token).ConfigureAwait(false);
            try { return new(GeoCell.Approximate(position.Latitude, position.Longitude), null); }
            catch (ArgumentOutOfRangeException) { return new(null, GeolocationProblem.Invalid); }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested) { return new(null, GeolocationProblem.Timeout); }
        catch (UnauthorizedAccessException) { return new(null, GeolocationProblem.Denied); }
        catch (Exception ex) when (ex is NotSupportedException or TypeLoadException or DllNotFoundException)
        { return new(null, GeolocationProblem.Unsupported); }
        catch (COMException ex) when (ex.HResult == unchecked((int)0x80070005)) { return new(null, GeolocationProblem.Denied); }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { return new(null, GeolocationProblem.Unavailable); }
    }
    public Task<DateOnly?> GetDateAsync(string? zone, DateTimeOffset instant, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            var timeZone = zone is null ? TimeZoneInfo.Local : TimeZoneInfo.FindSystemTimeZoneById(zone);
            return Task.FromResult<DateOnly?>(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, timeZone).DateTime));
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
        { return Task.FromResult<DateOnly?>(null); }
    }
    public Task<bool> IsOnlineAsync(CancellationToken ct)
    { ct.ThrowIfCancellationRequested(); return Task.FromResult(NetworkInterface.GetIsNetworkAvailable()); }
}
