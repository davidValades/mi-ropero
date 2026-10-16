using Wardrobe.Contracts;

namespace Wardrobe.Web.Sync;

public interface IWardrobeApiClient
{
    Task<SyncCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken) => Task.FromResult(new SyncCapabilities(1, 0));
    Task<BrandCatalogSnapshot> GetBrandsAsync(CancellationToken cancellationToken) => Task.FromResult(new BrandCatalogSnapshot(0, []));
    Task<OutfitPreferenceCatalogSnapshot> GetOutfitPreferencesAsync(CancellationToken cancellationToken) => throw new NotSupportedException("El servidor no admite preferencias.");
    Task<IReadOnlyList<SyncOperationReceipt>> PushAsync(SyncPushRequest request, CancellationToken cancellationToken);
    Task<SyncPullResponse> PullAsync(long afterRevision, CancellationToken cancellationToken);
}

public sealed class SyncApiException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
