using Wardrobe.Contracts;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Sync;
using System.Text.Json;

namespace Wardrobe.DesktopSync;

public sealed class DesktopSyncCoordinator
{
    private readonly WardrobeStore _store;
    private readonly ICloudWardrobeClient _client;
    private readonly LocalPhotoProvider _photos;
    private readonly RemoteChangeApplier _remoteApplier;
    private readonly TimeProvider _timeProvider;
    private int _brandProtocol;
    private int _recommendationProtocol;
    private Guid? _superLikeCatalogDeviceId;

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
        var brandCapabilities = await _client.GetCapabilitiesAsync(cancellationToken);
        _brandProtocol = brandCapabilities.BrandCatalogProtocol;
        _recommendationProtocol = brandCapabilities.RecommendationProtocol;
        if (pending.Any(p => p.Operation.EntityKind == SyncEntityKind.OutfitPreference) && _recommendationProtocol < 1)
            return new(_store.GetLocalSyncState().Cursor, pending.Count, null,
                ["Actualiza la conexión para sincronizar las preferencias. Tus cambios siguen guardados."]);
        var preferenceDevice = _store.GetLocalSyncState().DeviceId;
        if (_recommendationProtocol >= 1 && (!_store.IsOutfitPreferenceCatalogInitialized ||
            brandCapabilities.SuperLikeProtocol >= 1 && _superLikeCatalogDeviceId != preferenceDevice))
        {
            var preferenceCatalog = await _client.GetOutfitPreferencesAsync(cancellationToken);
            if (_store.GetLocalSyncState().DeviceId != preferenceDevice)
                return new(_store.GetLocalSyncState().Cursor, pending.Count, null, ["El dispositivo ha cambiado. Vuelve a sincronizar."]);
            _store.ApplyOutfitPreferenceCatalog(preferenceCatalog);
            if (brandCapabilities.SuperLikeProtocol >= 1) _superLikeCatalogDeviceId = preferenceDevice;
        }
        if (pending.Any(p => p.Operation.EntityKind == SyncEntityKind.Brand) && _brandProtocol < 1)
            return new(_store.GetLocalSyncState().Cursor, pending.Count, null,
                ["La conexión necesita actualizarse para sincronizar las marcas. Tus cambios siguen guardados."]);
        if (_brandProtocol >= 1 && !_store.IsBrandCatalogInitialized)
            _store.ApplyBrandCatalog(await _client.GetBrandsAsync(cancellationToken));
        if (pending.Any(p => p.Operation.Kind is SyncOperationKind.WearWithLaundry or SyncOperationKind.SetLaundryAvailability or SyncOperationKind.UndoWear))
        {
            var capabilities = await _client.GetCapabilitiesAsync(cancellationToken);
            var hasLook = pending.Any(p => p.Operation.Kind == SyncOperationKind.WearWithLaundry &&
                JsonSerializer.Deserialize<WearWithLaundrySnapshot>(p.Operation.PayloadJson, JsonSerializerOptions.Web)?.Look is not null);
            var hasSelectiveLaundry = pending.Any(p => p.Operation.Kind == SyncOperationKind.WearWithLaundry &&
                JsonSerializer.Deserialize<WearWithLaundrySnapshot>(p.Operation.PayloadJson, JsonSerializerOptions.Web)?.HasTimedLaundryHold == false);
            if (pending.Any(p => p.Operation.Kind is SyncOperationKind.WearWithLaundry or SyncOperationKind.SetLaundryAvailability) && capabilities.OutfitLaundryProtocol < (hasSelectiveLaundry ? 2 : 1) ||
                hasLook && capabilities.WearLookProtocol < 1 ||
                pending.Any(p => p.Operation.Kind == SyncOperationKind.UndoWear) && capabilities.WearUndoProtocol < 1)
                return new(_store.GetLocalSyncState().Cursor, pending.Count, null,
                    ["Actualiza la conexión para sincronizar los usos y el lavado; tus cambios locales siguen guardados."]);
        }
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
        foreach (var unit in PrepareUnits(pending))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var preparedUnit = new List<SyncOperation>();
            foreach (var operation in unit)
            {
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
                preparedUnit.Add(withMedia.Operation);
            }
            if (preparedUnit.Count > 100 || RequestBytes(preparedUnit) > 2 * 1024 * 1024)
                throw new InvalidOperationException("Un grupo de modificaciones supera el tamaño permitido; los datos locales se conservan.");
            if (prepared.Count > 0 && (prepared.Count + preparedUnit.Count > 100 ||
                RequestBytes(prepared.Concat(preparedUnit).ToArray()) > 2 * 1024 * 1024))
                await FlushAsync();
            prepared.AddRange(preparedUnit);
            if (prepared.Count == 100) await FlushAsync();
        }
        await FlushAsync();

        progress?.Report(new MigrationProgress("Verificando catálogo remoto", confirmed, pending.Count, bytesProcessed));
        var pull = await _client.PullAsync(_store.GetLocalSyncState().Cursor, cancellationToken);
        await _remoteApplier.ApplyPullAsync(pull, cancellationToken);
        var state = _store.GetLocalSyncState();
        var reported = receipts.Select(r => r.OperationId).ToHashSet();
        var errors = receipts.Concat(_store.GetUsageSyncRejections().Where(r => !reported.Contains(r.OperationId)))
            .Where(receipt => receipt.Status == SyncApplyStatus.Rejected)
            .Select(receipt => receipt.Detail ?? "Una modificación local necesita revisión antes de sincronizarse.")
            .ToArray();
        return new DesktopSyncResult(
            state.Cursor,
            _store.GetPendingSyncOperations().Count,
            errors.Length == 0 ? _timeProvider.GetUtcNow() : null,
            errors);
    }

    private static int RequestBytes(IReadOnlyList<SyncOperation> operations) =>
        JsonSerializer.SerializeToUtf8Bytes(new SyncPushRequest(operations), JsonSerializerOptions.Web).Length;

    private static IReadOnlyList<IReadOnlyList<PendingSyncOperation>> PrepareUnits(IReadOnlyList<PendingSyncOperation> pending)
    {
        var units = new List<IReadOnlyList<PendingSyncOperation>>();
        for (var index = 0; index < pending.Count;)
        {
            if (pending[index].Operation.Kind != SyncOperationKind.WearWithLaundry)
            { units.Add([pending[index++]]); continue; }
            var payload = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(pending[index].Operation.PayloadJson, JsonSerializerOptions.Web)
                ?? throw new InvalidOperationException("El grupo de lavado necesita revisión.");
            var members = new List<PendingSyncOperation>();
            while (index < pending.Count && pending[index].Operation.Kind == SyncOperationKind.WearWithLaundry)
            {
                var next = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(pending[index].Operation.PayloadJson, JsonSerializerOptions.Web);
                if (next?.GroupId != payload.GroupId) break;
                if (next.GroupOperationIds is null || payload.GroupOperationIds is null ||
                    !next.GroupOperationIds.SequenceEqual(payload.GroupOperationIds) ||
                    next.StartedAtUtc != payload.StartedAtUtc || next.AvailableAtUtc != payload.AvailableAtUtc ||
                    next.Wear.Date != payload.Wear.Date ||
                    !JsonElement.DeepEquals(JsonSerializer.SerializeToElement(next.Look, JsonSerializerOptions.Web),
                        JsonSerializer.SerializeToElement(payload.Look, JsonSerializerOptions.Web)))
                    throw new InvalidOperationException("El grupo de lavado necesita revisión; los datos locales se conservan.");
                members.Add(pending[index++]);
            }
            if (payload.GroupId == Guid.Empty || payload.GroupOperationIds is null ||
                !payload.GroupOperationIds.Order().SequenceEqual(members.Select(m => m.Operation.OperationId).Order()))
                throw new InvalidOperationException("El grupo de lavado está incompleto; los datos locales se conservan.");
            units.Add(members);
        }
        return units;
    }

    private async Task<IReadOnlyList<SyncOperationReceipt>> PushBatchAsync(IReadOnlyList<SyncOperation> prepared, CancellationToken cancellationToken)
    {
        var receipts = await _client.PushAsync(new SyncPushRequest(prepared) { BrandCatalogProtocol = _brandProtocol,
            RecommendationProtocol = _recommendationProtocol }, cancellationToken);
        LaundryReceiptValidation.EnsureCompleteGroups(prepared, receipts, requireAllGroups: true);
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
            var retryReceipts = await _client.PushAsync(new SyncPushRequest(retries) { BrandCatalogProtocol = _brandProtocol,
                RecommendationProtocol = _recommendationProtocol }, cancellationToken);
            await _store.MarkSyncAcknowledged(retryReceipts, cancellationToken);
            receipts = receipts.Where(receipt => !renewedIds.Contains(receipt.OperationId)).Concat(retryReceipts).ToArray();
        }
        return receipts;
    }
}
