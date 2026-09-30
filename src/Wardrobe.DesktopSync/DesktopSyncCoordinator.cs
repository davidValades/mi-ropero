using Wardrobe.Contracts;
using Wardrobe.Persistence;

namespace Wardrobe.DesktopSync;

public sealed class DesktopSyncCoordinator
{
    private readonly WardrobeStore _store;
    private readonly ICloudWardrobeClient _client;
    private readonly LocalPhotoProvider _photos;
    private readonly RemoteChangeApplier _remoteApplier;
    private readonly TimeProvider _timeProvider;

    public DesktopSyncCoordinator(
        WardrobeStore store,
        ICloudWardrobeClient client,
        LocalPhotoProvider photos,
        RemoteChangeApplier remoteApplier,
        TimeProvider timeProvider)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _photos = photos ?? throw new ArgumentNullException(nameof(photos));
        _remoteApplier = remoteApplier ?? throw new ArgumentNullException(nameof(remoteApplier));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<DesktopSyncResult> SynchronizeAsync(CancellationToken cancellationToken)
    {
        var pending = _store.GetPendingSyncOperations();
        var prepared = new List<SyncOperation>(pending.Count);
        foreach (var operation in pending)
        {
            var withMedia = await _photos.PrepareAsync(operation, cancellationToken);
            foreach (var upload in withMedia.MediaUploads)
            {
                await using (upload.Content)
                    await _client.UploadIfMissingAsync(upload, cancellationToken);
            }

            prepared.Add(withMedia.Operation);
        }

        IReadOnlyList<SyncOperationReceipt> receipts = [];
        if (prepared.Count > 0)
        {
            receipts = await _client.PushAsync(new SyncPushRequest(prepared), cancellationToken);
            await _store.MarkSyncAcknowledged(receipts, cancellationToken);
        }

        var pull = await _client.PullAsync(_store.GetLocalSyncState().Cursor, cancellationToken);
        await _remoteApplier.ApplyPullAsync(pull, cancellationToken);
        var state = _store.GetLocalSyncState();
        var errors = receipts
            .Where(receipt => receipt.Status == SyncApplyStatus.Rejected)
            .Select(receipt => receipt.Detail ?? "Una modificación local necesita revisión antes de sincronizarse.")
            .ToArray();
        return new DesktopSyncResult(
            state.Cursor,
            _store.GetPendingSyncOperations().Count,
            errors.Length == 0 ? _timeProvider.GetUtcNow() : null,
            errors);
    }
}
