using Wardrobe.Persistence.Today;
namespace Wardrobe.App.Today;

public sealed class DesktopWeatherIdentity(LocalWeatherProfileStore local, Func<Guid?> linkedDevice) : Wardrobe.Today.IWeatherIdentity
{
    public Task<Guid?> ReadProfileIdAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var linked = linkedDevice();
        return Task.FromResult<Guid?>(linked is { } id && id != Guid.Empty ? id : local.Read());
    }
}
