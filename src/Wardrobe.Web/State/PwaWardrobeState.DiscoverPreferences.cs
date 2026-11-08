using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.Sync;

namespace Wardrobe.Web.State;

public sealed record PreferenceEditReceipt(Guid DeviceId, string Key, IReadOnlyList<string> ItemIds,
    Guid OperationId, long ExpectedVersion, OutfitPreferenceValue? Value, OutfitPreferenceValue? PreviousValue);

public sealed partial class PwaWardrobeState
{
    public bool CanDiscoverVote => Local.DeviceId is not null && Local.RecommendationProtocol >= 2 &&
        Local.RecommendationCapabilityDeviceId == Local.DeviceId;

    public Task<PreferenceEditReceipt?> SetDiscoverPreferenceAsync(IReadOnlyList<string> ids, OutfitPreferenceValue? value, CancellationToken ct)
        => WriteDiscoverPreferenceAsync(ids, value, null, ct);

    public async Task UndoDiscoverPreferenceAsync(PreferenceEditReceipt receipt, CancellationToken ct)
        => await WriteDiscoverPreferenceAsync(receipt.ItemIds, receipt.PreviousValue, receipt, ct);

    private async Task<PreferenceEditReceipt?> WriteDiscoverPreferenceAsync(IReadOnlyList<string> itemIds,
        OutfitPreferenceValue? value, PreferenceEditReceipt? undo, CancellationToken ct)
    {
        if (value is { } reaction && !Enum.IsDefined(reaction)) throw new ArgumentOutOfRangeException(nameof(value));
        var key = OutfitPreferenceKey.Create(itemIds);
        var ids = Array.AsReadOnly(itemIds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray());
        if (ids.Count > 12) throw new ArgumentException("Demasiadas prendas.");
        var first = await local.ReadAsync(ct); var device = RequireDevice(first);
        var operationId = Guid.NewGuid();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var current = await local.ReadAsync(ct);
            if (RequireDevice(current) != device || undo is not null && undo.DeviceId != device)
                throw new InvalidOperationException("El dispositivo ha cambiado. Abre de nuevo Descubrir.");
            if (current.RecommendationProtocol < 2 || current.RecommendationCapabilityDeviceId != device)
                throw new InvalidOperationException("Conéctate a una versión compatible para guardar tus valoraciones.");
            if (ids.Any(id => !current.Garments.TryGetValue(id, out var garment) || garment.IsDeleted))
                throw new InvalidOperationException("Una prenda ya no está en tu armario. Revisa el conjunto.");
            if (current.ChangeReviews.Any(r => r.Attempted.EntityKind == SyncEntityKind.OutfitPreference && r.Attempted.EntityId == key))
                throw new InvalidOperationException("Revisa primero la valoración pendiente de este conjunto en Ajustes.");
            var existing = current.OutfitPreferences.GetValueOrDefault(key);
            var previousValue = existing is { IsDeleted: false } ? existing.Value : null;
            var pending = current.Outbox.LastOrDefault(o => o.EntityKind == SyncEntityKind.OutfitPreference && o.EntityId == key);
            if (undo is not null && (pending is not null ? pending.OperationId != undo.OperationId :
                existing?.Version != undo.ExpectedVersion || previousValue != undo.Value))
                throw new InvalidOperationException("La valoración ha cambiado. Revísala antes de deshacer.");
            if (previousValue == value) { Replace(current); return null; }
            var version = pending is null ? existing?.Version ?? 0 : pending.BaseVersion + 1;
            var snapshot = new OutfitPreferenceSnapshot(key, ids, value, value is null, version)
            { PreferenceProtocol = 2, PreviousPreferenceOperationId = undo?.OperationId ?? pending?.OperationId };
            var operation = NewOperation(current, operationId, device, SyncEntityKind.OutfitPreference, key,
                value is null ? SyncOperationKind.Delete : SyncOperationKind.Upsert, version, snapshot);
            var next = current with { Outbox = [.. current.Outbox, operation],
                OutfitPreferences = new Dictionary<string, OutfitPreferenceSnapshot>(current.OutfitPreferences, StringComparer.Ordinal) { [key] = snapshot } };
            if (!await local.TrySaveSnapshotAsync(current, next, ct)) continue;
            Replace(next); LastSyncStatus = SyncStatus.PendingChanges;
            return new(device, key, ids, operationId, version + 1, value, previousValue);
        }
        throw new LocalStoreContentionException();
    }
}
