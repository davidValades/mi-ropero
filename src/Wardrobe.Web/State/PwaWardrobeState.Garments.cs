using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Web.Offline;
using Wardrobe.Web.Sync;

namespace Wardrobe.Web.State;

public sealed partial class PwaWardrobeState
{
    public async Task<GarmentSnapshot> SaveGarmentAsync(GarmentEditorSession session, CancellationToken cancellationToken)
    {
        var submitted = session.CaptureForSave(_timeProvider.GetLocalNow().Year);
        var operationId = Guid.NewGuid();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var current = await local.ReadAsync(cancellationToken);
            if (!current.Garments.TryGetValue(submitted.Id, out var existing) || existing.IsDeleted || !session.MatchesSource(existing))
            { Replace(current); throw new GarmentChangedException(); }
            if (current.ChangeReviews.Any(r => r.Attempted.EntityKind == SyncEntityKind.Garment && r.Attempted.EntityId == submitted.Id))
                throw new InvalidOperationException("Revisa primero el cambio pendiente de esta prenda.");
            var device = RequireDevice(current);
            if (!session.IsDirty) { Replace(current); return existing; }
            var op = NewOperation(current, operationId, device, SyncEntityKind.Garment, submitted.Id,
                SyncOperationKind.Upsert, existing.Version, submitted);
            var next = current with
            {
                Garments = new Dictionary<string, GarmentSnapshot>(current.Garments, StringComparer.Ordinal) { [submitted.Id] = submitted },
                Outbox = [.. current.Outbox, op], PendingBasePayloads = BasesWith(current, op, existing)
            };
            if (!await local.TrySaveSnapshotAsync(current, next, cancellationToken)) continue;
            Replace(next); session.MarkSaved(submitted); LastSyncStatus = SyncStatus.PendingChanges; return submitted;
        }
        throw new LocalStoreContentionException();
    }

    private static Guid RequireDevice(LocalWardrobeState current) => current.DeviceId is Guid id && id != Guid.Empty
        ? id : throw new InvalidOperationException("Necesitas iniciar sesión antes de guardar cambios.");

    private SyncOperation NewOperation(LocalWardrobeState current, Guid operationId, Guid device, SyncEntityKind kind,
        string id, SyncOperationKind action, long version, object payload)
    {
        var timestamp = _timeProvider.GetUtcNow();
        var last = current.Outbox.Concat(current.ChangeReviews.Select(r => r.Attempted)).Where(o => o.EntityKind == kind && o.EntityId == id)
            .Select(o => o.ClientChangedAtUtc).DefaultIfEmpty(DateTimeOffset.MinValue).Max();
        if (timestamp <= last) timestamp = last.AddMilliseconds(1);
        return new(operationId, device, kind, id, action, version, timestamp, JsonSerializer.Serialize(payload, Json));
    }

    private static IReadOnlyDictionary<Guid, string> BasesWith(LocalWardrobeState current, SyncOperation op, object source) =>
        new Dictionary<Guid, string>(current.PendingBasePayloads) { [op.OperationId] = JsonSerializer.Serialize(source, Json) };
}
