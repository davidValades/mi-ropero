using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.Sync;

namespace Wardrobe.Web.State;

public sealed partial class PwaWardrobeState
{
    public async Task<GarmentSnapshot> SaveGarmentAsync(GarmentEditorSession session, CancellationToken cancellationToken)
    {
        var submitted = session.CaptureForSave(_timeProvider.GetLocalNow().Year);
        var operationId = Guid.NewGuid();
        var brandOperationId = Guid.NewGuid();
        var availabilityOperationId = Guid.NewGuid();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var current = await local.ReadAsync(cancellationToken);
            if (!current.Garments.TryGetValue(submitted.Id, out var existing) || existing.IsDeleted ||
                !session.MatchesSource(existing) && !session.RebaseBrandProjection(existing, CatalogFor(current)))
            { Replace(current); throw new GarmentChangedException(); }
            submitted = session.CaptureForSave(_timeProvider.GetLocalNow().Year);
            if (current.ChangeReviews.Any(r => r.Attempted.EntityKind == SyncEntityKind.Garment && r.Attempted.EntityId == submitted.Id))
                throw new InvalidOperationException("Revisa primero el cambio pendiente de esta prenda.");
            var device = RequireDevice(current);
            if (!session.IsDirty) { Replace(current); return existing; }
            var resolved = ResolveSelection(current, submitted, session.Brands);
            var queued = QueueNewBrand(current, resolved, session.Brands, brandOperationId, device);
            var explicitTransition = existing.Laundry is not null && submitted.Availability != existing.Availability;
            var metadata = explicitTransition ? resolved with { Availability = existing.Availability, Laundry = existing.Laundry } : resolved;
            var op = NewOperation(queued, operationId, device, SyncEntityKind.Garment, submitted.Id,
                SyncOperationKind.Upsert, PlannedGarmentVersion(current, submitted.Id, _timeProvider.GetUtcNow()), metadata);
            queued = queued with
            {
                Outbox = [.. queued.Outbox, op], PendingBasePayloads = BasesWith(queued, op, existing)
            };
            if (explicitTransition)
            {
                var version = PlannedGarmentVersion(queued, submitted.Id, _timeProvider.GetUtcNow());
                var transition = NewOperation(queued, availabilityOperationId, device, SyncEntityKind.Garment, submitted.Id,
                    SyncOperationKind.SetLaundryAvailability, version,
                    new SetLaundryAvailabilitySnapshot(submitted.Id, existing.Laundry!.Id, submitted.Availability));
                queued = queued with { Outbox = [.. queued.Outbox, transition], PendingBasePayloads = BasesWith(queued, transition, existing) };
            }
            var next = LocalWardrobeState.ApplyRemote(queued, [], new(current.Cursor, []));
            if (!await local.TrySaveSnapshotAsync(current, next, cancellationToken)) continue;
            var saved = next.Garments[submitted.Id];
            Replace(next); session.MarkSaved(saved); LastSyncStatus = SyncStatus.PendingChanges; return saved;
        }
        throw new LocalStoreContentionException();
    }

    private static Guid RequireDevice(LocalWardrobeState current) => current.DeviceId is Guid id && id != Guid.Empty
        ? id : throw new InvalidOperationException("Necesitas iniciar sesión antes de guardar cambios.");

    private SyncOperation NewOperation(LocalWardrobeState current, Guid operationId, Guid device, SyncEntityKind kind,
        string id, SyncOperationKind action, long version, object payload)
    {
        var timestamp = _timeProvider.GetUtcNow();
        // Preserve causal order across a group and dependent garment/Undo operations,
        // not merely within one entity. Group members share this stable batch position.
        var last = current.Outbox.Concat(current.ChangeReviews.Select(r => r.Attempted))
            .Select(o => o.ClientChangedAtUtc).DefaultIfEmpty(DateTimeOffset.MinValue).Max();
        if (timestamp <= last) timestamp = last.AddMilliseconds(1);
        return new(operationId, device, kind, id, action, version, timestamp, JsonSerializer.Serialize(payload, Json));
    }

    private static IReadOnlyDictionary<Guid, string> BasesWith(LocalWardrobeState current, SyncOperation op, object source) =>
        new Dictionary<Guid, string>(current.PendingBasePayloads) { [op.OperationId] = JsonSerializer.Serialize(source, Json) };
}
