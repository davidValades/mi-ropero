using Wardrobe.Web.Offline;
namespace Wardrobe.Web.Today;
public sealed class WebWeatherIdentity(ILocalWardrobeStore local) : Wardrobe.Today.IWeatherIdentity
{
    public async Task<Guid?> ReadProfileIdAsync(CancellationToken cancellationToken)
    {
        var state = await local.ReadAsync(cancellationToken);
        return state.IsOfflineEligible ? state.DeviceId : null;
    }
}
