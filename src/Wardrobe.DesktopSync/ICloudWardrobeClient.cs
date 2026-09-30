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
    Task UploadIfMissingAsync(DesktopMediaUpload upload, CancellationToken cancellationToken);

    Task<IReadOnlyList<SyncOperationReceipt>> PushAsync(SyncPushRequest request, CancellationToken cancellationToken);

    Task<SyncPullResponse> PullAsync(long afterRevision, CancellationToken cancellationToken);
}

public sealed class DesktopSyncApiException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
