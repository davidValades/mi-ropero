using Wardrobe.Contracts;

namespace Wardrobe.DesktopSync;

public sealed record DesktopSyncResult(
    long Cursor,
    int PendingCount,
    DateTimeOffset? LastSuccessfulSyncAtUtc,
    IReadOnlyList<string> RecoverableErrors);

public sealed record DesktopMediaUpload(string Sha256, string ContentType, Stream Content);

public interface ICloudWardrobeClient
{
    Task<SyncCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken) => Task.FromResult(new SyncCapabilities(1, 0));
    Task<BrandCatalogSnapshot> GetBrandsAsync(CancellationToken cancellationToken) => Task.FromResult(new BrandCatalogSnapshot(0, []));
    Task<OutfitPreferenceCatalogSnapshot> GetOutfitPreferencesAsync(CancellationToken cancellationToken) => throw new NotSupportedException("El servidor no admite preferencias.");
    Task UploadIfMissingAsync(DesktopMediaUpload upload, CancellationToken cancellationToken);

    Task<IReadOnlyList<SyncOperationReceipt>> PushAsync(SyncPushRequest request, CancellationToken cancellationToken);

    Task<SyncPullResponse> PullAsync(long afterRevision, CancellationToken cancellationToken);
}

public sealed class DesktopSyncApiException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
