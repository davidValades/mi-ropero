using System.Windows.Threading;
using Windows.Devices.Geolocation;
namespace Wardrobe.App.Today;

public sealed class WindowsGeolocationApi(Dispatcher dispatcher) : INativeGeolocationApi
{
    public Task<NativeLocationAccess> RequestAccessAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return dispatcher.CheckAccess() ? RequestOnUi(cancellationToken) :
            dispatcher.InvokeAsync(() => RequestOnUi(cancellationToken)).Task.Unwrap();
    }
    private static async Task<NativeLocationAccess> RequestOnUi(CancellationToken ct)
    {
        var status = await Geolocator.RequestAccessAsync().AsTask(ct);
        return status switch { GeolocationAccessStatus.Allowed => NativeLocationAccess.Allowed,
            GeolocationAccessStatus.Denied => NativeLocationAccess.Denied, _ => NativeLocationAccess.Unsupported };
    }
    public async Task<(double Latitude, double Longitude)> GetPositionAsync(CancellationToken cancellationToken)
    {
        var position = await new Geolocator().GetGeopositionAsync(TimeSpan.FromMinutes(5), TimeSpan.FromSeconds(10)).AsTask(cancellationToken);
        return (position.Coordinate.Point.Position.Latitude, position.Coordinate.Point.Position.Longitude);
    }
}
