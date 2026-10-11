using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.Sync;

namespace Wardrobe.Web.State;

public sealed record LaundryBasketEntry(GarmentSnapshot Garment, DateTimeOffset? AvailableAtUtc);

public sealed partial class PwaWardrobeState
{
    public IReadOnlyList<LaundryBasketEntry> GetLaundryBasket()
    {
        var now = _timeProvider.GetUtcNow();
        return Local.Garments.Values
            .Where(garment => !garment.IsDeleted && garment.Availability == Availability.Laundry &&
                (garment.Laundry is null || LaundryPolicy.EffectiveAvailability(garment.Availability, garment.Laundry, now) == Availability.Laundry))
            .Select(garment => new LaundryBasketEntry(garment, garment.Laundry?.AvailableAtUtc))
            .OrderBy(entry => entry.AvailableAtUtc is null ? 1 : 0)
            .ThenBy(entry => entry.AvailableAtUtc)
            .ThenBy(entry => entry.Garment.Id, StringComparer.Ordinal)
            .ToArray();
    }

    public bool CanRecordWear(string garmentId, DateOnly date) => Local.Garments.TryGetValue(garmentId, out var garment) &&
        !garment.IsDeleted && (EffectiveAvailability(garment) == Availability.Available ||
            Local.WearHistory.Any(w => w.ItemId == garmentId && w.Date == date && !w.IsDeleted));
    public async Task ReleaseLaundryAsync(string garmentId, Guid expectedHoldId, CancellationToken ct)
    {
        var operationId = Guid.NewGuid();
        var expectedDevice = Local.DeviceId;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var current = await local.ReadAsync(ct);
            var device = RequireDevice(current);
            expectedDevice ??= device;
            if (device != expectedDevice) throw new InvalidOperationException("El dispositivo ha cambiado. Vuelve a abrir la prenda.");
            if (!current.Garments.TryGetValue(garmentId, out var garment) || garment.IsDeleted ||
                garment.Availability != Availability.Laundry || garment.Laundry?.Id != expectedHoldId || expectedHoldId == Guid.Empty)
                throw new GarmentChangedException();
            if (current.ChangeReviews.Any(r => r.Attempted.EntityKind == SyncEntityKind.Garment && r.Attempted.EntityId == garmentId))
                throw new InvalidOperationException("Revisa primero los cambios de esta prenda.");
            var operation = NewOperation(current, operationId, device, SyncEntityKind.Garment, garmentId,
                SyncOperationKind.SetLaundryAvailability, garment.Version + current.Outbox.Count(o =>
                    o.EntityKind == SyncEntityKind.Garment && o.EntityId == garmentId ||
                    o.Kind == SyncOperationKind.WearWithLaundry && o.OperationId == expectedHoldId),
                new SetLaundryAvailabilitySnapshot(garmentId, expectedHoldId, Availability.Available));
            var next = LocalWardrobeState.ApplyRemote(current with
            {
                Outbox = [.. current.Outbox, operation], PendingBasePayloads = BasesWith(current, operation, garment)
            }, [], new(current.Cursor, []));
            if (!await local.TrySaveSnapshotAsync(current, next, ct)) continue;
            Replace(next); LastSyncStatus = SyncStatus.PendingChanges; return;
        }
        throw new LocalStoreContentionException();
    }

    private Availability EffectiveAvailability(GarmentSnapshot garment) =>
        LaundryPolicy.EffectiveAvailability(garment.Availability, garment.Laundry, _timeProvider.GetUtcNow());

    private static long PlannedGarmentVersion(LocalWardrobeState current, string id, DateTimeOffset now)
    {
        var garment = current.Garments[id];
        var pendingRevisions = current.Outbox.Count(o =>
            o.EntityKind == SyncEntityKind.Garment && o.EntityId == id ||
            o.Kind == SyncOperationKind.WearWithLaundry &&
                WearOperationPayload.Read(o.Kind, o.EntityId, o.PayloadJson, o.BaseVersion).ItemId == id);
        // Push reconciles an expired authoritative hold before applying the queue.
        // A not-yet-acknowledged group instead writes its own expired revision,
        // already included above; never count that expiry twice.
        var expiryRevision = garment.Availability == Availability.Laundry && garment.Laundry is { IsValid: true } hold &&
            now >= hold.AvailableAtUtc && !current.Outbox.Any(o => o.Kind == SyncOperationKind.WearWithLaundry && o.OperationId == hold.Id)
            ? 1 : 0;
        return garment.Version + pendingRevisions + expiryRevision;
    }
}
