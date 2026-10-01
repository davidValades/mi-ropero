using Wardrobe.Contracts;
using Wardrobe.Persistence;
using System.Text.Json;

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

    public async Task<DesktopSyncResult> SynchronizeAsync(CancellationToken cancellationToken, IProgress<MigrationProgress>? progress = null)
    {
        var pending = _store.GetPendingSyncOperations();
        var prepared = new List<SyncOperation>();
        var receipts = new List<SyncOperationReceipt>();
        var uploaded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long bytesProcessed = 0;
        var confirmed = 0;
        async Task FlushAsync()
        {
            if (prepared.Count == 0) return;
            var batchReceipts = await PushBatchAsync(prepared, cancellationToken);
            receipts.AddRange(batchReceipts);
            confirmed += batchReceipts.Count(receipt => receipt.Status is SyncApplyStatus.Applied or SyncApplyStatus.AlreadyApplied);
            progress?.Report(new MigrationProgress("Cambios confirmados", confirmed, pending.Count, bytesProcessed));
            prepared.Clear();
        }
        foreach (var operation in pending)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var withMedia = await _photos.PrepareAsync(operation, cancellationToken);
            try
            {
                foreach (var upload in withMedia.MediaUploads)
                {
                    if (uploaded.Contains(upload.Sha256)) continue;
                    var bytes = upload.Content.CanSeek ? upload.Content.Length : 0;
                    progress?.Report(new MigrationProgress($"Enviando foto de {operation.Operation.EntityId}", confirmed, pending.Count, bytesProcessed));
                    await _client.UploadIfMissingAsync(upload, cancellationToken);
                    uploaded.Add(upload.Sha256);
                    bytesProcessed += bytes;
                }
            }
            finally
            {
                foreach (var upload in withMedia.MediaUploads) await upload.Content.DisposeAsync();
            }
            if (prepared.Count > 0 && JsonSerializer.SerializeToUtf8Bytes(
                new SyncPushRequest(prepared.Append(withMedia.Operation).ToArray()), JsonSerializerOptions.Web).Length > 2 * 1024 * 1024)
                await FlushAsync();
            if (JsonSerializer.SerializeToUtf8Bytes(new SyncPushRequest([withMedia.Operation]), JsonSerializerOptions.Web).Length > 2 * 1024 * 1024)
                throw new InvalidOperationException("Una modificación supera el tamaño permitido por el servidor; los datos locales se conservan.");
            prepared.Add(withMedia.Operation);
            if (prepared.Count == 100) await FlushAsync();
        }
        await FlushAsync();

        progress?.Report(new MigrationProgress("Verificando catálogo remoto", confirmed, pending.Count, bytesProcessed));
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

    private async Task<IReadOnlyList<SyncOperationReceipt>> PushBatchAsync(IReadOnlyList<SyncOperation> prepared, CancellationToken cancellationToken)
    {
        var receipts = await _client.PushAsync(new SyncPushRequest(prepared), cancellationToken);
        await _store.MarkSyncAcknowledged(receipts, cancellationToken);
        var retries = new List<SyncOperation>();
        var renewedIds = new HashSet<Guid>();
        foreach (var receipt in receipts)
        {
            var rejected = prepared.SingleOrDefault(operation => operation.OperationId == receipt.OperationId);
            if (rejected is not null && _store.RenewRejectedSyncOperation(receipt) is { } replacementId)
            {
                retries.Add(rejected with { OperationId = replacementId });
                renewedIds.Add(receipt.OperationId);
            }
        }
        if (retries.Count > 0)
        {
            // One bounded retry, retaining the payload, timestamp and uploaded media.
            var retryReceipts = await _client.PushAsync(new SyncPushRequest(retries), cancellationToken);
            await _store.MarkSyncAcknowledged(retryReceipts, cancellationToken);
            receipts = receipts.Where(receipt => !renewedIds.Contains(receipt.OperationId)).Concat(retryReceipts).ToArray();
        }
        return receipts;
    }
}
