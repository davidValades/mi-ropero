using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.Sync;
using System.Text.Json;

namespace Wardrobe.Web.State;

public sealed record OutfitWearChange(string ItemId, Guid OperationId, Guid UndoOperationId);
public sealed record OutfitWearResult(Guid DeviceId, DateOnly Date, IReadOnlyList<OutfitWearChange> Changes, int AlreadyRecorded)
{
    public Guid? LookId { get; init; }
}
public enum WearUndoPhase { Pending, Confirmed, NeedsReview, Unknown }
public sealed record OutfitWearUndoStatus(WearUndoPhase Phase, int ConfirmedCount, IReadOnlyList<string> PreservedItemIds)
{
    public IReadOnlyList<string> PreservedLaundryItemIds { get; init; } = [];
}

public sealed partial class PwaWardrobeState
{
    public OutfitWearUndoStatus GetOutfitWearUndoStatus(OutfitWearResult result)
    {
        if (Local.DeviceId != result.DeviceId || result.Changes.Count == 0) return new(WearUndoPhase.Unknown, 0, []);
        var confirmed = 0;
        var pending = false;
        var unknown = false;
        var preserved = new List<string>();
        var preservedLaundry = new List<string>();
        foreach (var change in result.Changes)
        {
            if (Local.Outbox.Any(o => o.EntityKind == SyncEntityKind.Wear && o.EntityId == WearId(change.ItemId, result.Date)))
            { pending = true; continue; }
            var active = Local.WearHistory.Any(w => w.ItemId == change.ItemId && w.Date == result.Date && !w.IsDeleted);
            if (Local.ChangeReviews.Any(r => r.OperationId == change.UndoOperationId)) { preserved.Add(change.ItemId); continue; }
            if (!_observedSyncReceipts.TryGetValue(change.UndoOperationId, out var receipt)) { unknown = true; continue; }
            if (receipt.Status == SyncApplyStatus.Rejected || active) { preserved.Add(change.ItemId); continue; }
            if (receipt.Status is SyncApplyStatus.Applied or SyncApplyStatus.AlreadyApplied && receipt.ServerRevision > 0 &&
                Local.Cursor >= receipt.ServerRevision && Local.WearVersions.GetValueOrDefault(WearId(change.ItemId, result.Date)) > 0)
            {
                confirmed++;
                if (receipt.Detail == "laundry_preserved") preservedLaundry.Add(change.ItemId);
            }
            else unknown = true;
        }
        return new(preserved.Count > 0 ? WearUndoPhase.NeedsReview : pending ? WearUndoPhase.Pending :
            unknown ? WearUndoPhase.Unknown : WearUndoPhase.Confirmed, confirmed, preserved.AsReadOnly())
            { PreservedLaundryItemIds = preservedLaundry.AsReadOnly() };
    }
    public async Task<OutfitWearResult> RecordOutfitWearTodayAsync(IReadOnlyList<string> itemIds, OutfitSnapshot? expectedOutfit, CancellationToken cancellationToken, DateOnly? expectedDay = null, Guid? expectedDeviceId = null)
    {
        ArgumentNullException.ThrowIfNull(itemIds);
        if (itemIds.Count == 0 || itemIds.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Selecciona al menos una prenda.", nameof(itemIds));
        var ids = itemIds.Distinct(StringComparer.Ordinal).ToArray();
        var expected = expectedOutfit is null ? null : expectedOutfit with { ItemIds = expectedOutfit.ItemIds.ToArray() };
        if (expected is not null && ids.Except(expected.ItemIds, StringComparer.Ordinal).Any())
            throw new ArgumentException("Selecciona prendas de este outfit.", nameof(itemIds));
        var expectedDevice = expectedDeviceId ?? Local.DeviceId;
        var date = await GetTodayAsync(cancellationToken);
        if (expectedDay is { } selectedDay && selectedDay != date)
            throw new InvalidOperationException("Ha cambiado el día. Actualiza la propuesta de hoy antes de registrar el uso.");
        var operationIds = ids.ToDictionary(id => id, _ => Guid.NewGuid(), StringComparer.Ordinal);
        var undoIds = ids.ToDictionary(id => id, _ => Guid.NewGuid(), StringComparer.Ordinal);
        var groupId = Guid.NewGuid();
        var startedAt = _timeProvider.GetUtcNow();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (await GetTodayAsync(cancellationToken) != date)
                throw new InvalidOperationException("Ha cambiado el día. Actualiza la propuesta de hoy antes de registrar el uso.");
            var current = await local.ReadAsync(cancellationToken);
            var device = RequireDevice(current);
            expectedDevice ??= device;
            if (device != expectedDevice) throw new InvalidOperationException("El dispositivo ha cambiado. Vuelve a abrir el outfit antes de registrar el uso.");
            if (expected is not null && (!current.Outfits.TryGetValue(expected.Id, out var outfit) || outfit.IsDeleted ||
                outfit.Version != expected.Version || outfit.Name != expected.Name ||
                !outfit.ItemIds.Order(StringComparer.Ordinal).SequenceEqual(expected.ItemIds.Order(StringComparer.Ordinal))))
                throw new OutfitChangedException();
            // Validate every piece before projecting anything; the entire local batch has one CAS write.
            foreach (var id in ids)
            {
                if (!current.Garments.TryGetValue(id, out var garment) || garment.IsDeleted)
                    throw new InvalidOperationException("Una prenda ya no existe. Revisa la selección antes de confirmar.");
                if (current.ChangeReviews.Any(review => review.Attempted.EntityKind == SyncEntityKind.Wear && review.Attempted.EntityId == WearId(id, date)))
                    throw new InvalidOperationException("Hay un uso de este día pendiente de revisión. Revísalo antes de registrar el outfit.");
                if (current.WearHistory.Any(wear => wear.ItemId == id && wear.Date == date && !wear.IsDeleted)) continue;
                if (LaundryPolicy.EffectiveAvailability(garment.Availability, garment.Laundry, startedAt) != Availability.Available)
                    throw new InvalidOperationException("Una prenda ya no está disponible. Revisa la selección antes de confirmar.");
            }
            var changes = new List<OutfitWearChange>();
            var operations = new List<SyncOperation>();
            var bases = new Dictionary<Guid, string>(current.PendingBasePayloads);
            var manifest = ids.Where(id => !current.WearHistory.Any(w => w.ItemId == id && w.Date == date && !w.IsDeleted))
                .Select(id => operationIds[id]).OrderBy(id => id.ToString("N"), StringComparer.Ordinal).ToArray();
            var look = new WearLookSnapshot(groupId, date, ids, expected?.Id, expected?.Name, 0, false);
            var sources = new Dictionary<string, WearSourceProvenance>(current.WearSources, StringComparer.Ordinal);
            foreach (var id in ids)
            {
                if (current.WearHistory.Any(wear => wear.ItemId == id && wear.Date == date && !wear.IsDeleted)) continue;
                var entityId = WearId(id, date);
                var version = current.WearVersions.GetValueOrDefault(entityId) + current.Outbox.Count(o => o.EntityKind == SyncEntityKind.Wear && o.EntityId == entityId);
                var payload = new WearSnapshot(id, date, false, version);
                var envelope = new WearWithLaundrySnapshot(payload, groupId, manifest, PlannedGarmentVersion(current, id, startedAt),
                    startedAt, startedAt.AddHours(96))
                {
                    Look = look,
                    AppliesTimedLaundryHold = AutomaticLaundryPolicy.RequiresTimedLaundryHold(current.Garments[id].Category)
                };
                var operation = NewOperation(current, operationIds[id], device, SyncEntityKind.Wear, entityId, SyncOperationKind.WearWithLaundry, version, envelope);
                changes.Add(new(id, operation.OperationId, undoIds[id]));
                operations.Add(operation);
                sources[entityId] = new(device, operation.OperationId, undoIds[id], groupId, version, true, false);
                bases[operation.OperationId] = JsonSerializer.Serialize(payload with { IsDeleted = true }, Json);
            }
            var result = new OutfitWearResult(device, date, changes.AsReadOnly(), ids.Length - changes.Count)
                { LookId = changes.Count == 0 ? null : groupId };
            if (changes.Count == 0) { Replace(current); return result; }
            // Capture all members at the user's confirmation boundary, including
            // earlier wears reused by this selection. Cache recovery cannot infer
            // those original references from whatever source happens to be current.
            var projections = new Dictionary<Guid, WearLookProjection>(current.WearLookProjections)
            {
                [groupId] = new(WearLookPhase.Pending, manifest)
                {
                    MemberSources = ids.ToDictionary(id => id, id => new WearLookMemberSource(
                        sources.GetValueOrDefault(WearId(id, date))?.OperationId,
                        current.WearVersions.GetValueOrDefault(WearId(id, date))), StringComparer.Ordinal)
                }
            };
            var next = LocalWardrobeState.ApplyRemote(current with { Outbox = [.. current.Outbox, .. operations], PendingBasePayloads = bases,
                WearSources = sources, WearLookProjections = projections }, [], new(current.Cursor, []));
            if (!await local.TrySaveSnapshotAsync(current, next, cancellationToken)) continue;
            Replace(next); LastSyncStatus = SyncStatus.PendingChanges;
            return result;
        }
        throw new LocalStoreContentionException();
    }

    public async Task UndoOutfitWearAsync(OutfitWearResult result, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(result);
        var changes = result.Changes.ToArray();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var current = await local.ReadAsync(cancellationToken);
            var device = RequireDevice(current);
            if (device != result.DeviceId) throw new InvalidOperationException("Vuelve a entrar en el dispositivo donde registraste este uso.");
            var operations = new List<SyncOperation>();
            var bases = new Dictionary<Guid, string>(current.PendingBasePayloads);
            foreach (var change in changes)
            {
                var entityId = WearId(change.ItemId, result.Date);
                if (current.Outbox.Any(op => op.OperationId == change.UndoOperationId) ||
                    current.ChangeReviews.Any(review => review.OperationId == change.UndoOperationId) ||
                    _observedSyncReceipts.ContainsKey(change.UndoOperationId)) continue;
                var existing = current.WearHistory.FirstOrDefault(wear => wear.ItemId == change.ItemId && wear.Date == result.Date && !wear.IsDeleted);
                var pending = current.Outbox.Where(op => op.EntityKind == SyncEntityKind.Wear && op.EntityId == entityId)
                    .OrderBy(op => op.ClientChangedAtUtc).ThenBy(op => op.OperationId.ToString("N"), StringComparer.Ordinal).LastOrDefault();
                if (pending is not null && pending.OperationId != change.OperationId)
                    throw new InvalidOperationException("Hay otro cambio local de este uso. No se ha deshecho ninguna prenda; revísalo en su ficha.");
                var version = current.WearVersions.GetValueOrDefault(entityId, existing?.Version ?? 0) +
                    current.Outbox.Count(o => o.EntityKind == SyncEntityKind.Wear && o.EntityId == entityId);
                var payload = new WearUndoSnapshot(change.ItemId, result.Date, change.OperationId);
                var operation = NewOperation(current, change.UndoOperationId, device, SyncEntityKind.Wear, entityId, SyncOperationKind.UndoWear, version, payload);
                operations.Add(operation);
                bases[operation.OperationId] = JsonSerializer.Serialize(existing ?? new WearSnapshot(change.ItemId, result.Date, true, version), Json);
            }
            if (operations.Count == 0) { Replace(current); return; }
            var next = LocalWardrobeState.ApplyRemote(current with { Outbox = [.. current.Outbox, .. operations], PendingBasePayloads = bases }, [], new(current.Cursor, []));
            if (!await local.TrySaveSnapshotAsync(current, next, cancellationToken)) continue;
            Replace(next); LastSyncStatus = SyncStatus.PendingChanges;
            return;
        }
        throw new LocalStoreContentionException();
    }

    private static string WearId(string itemId, DateOnly date) => $"{itemId}|{date:yyyy-MM-dd}";
}
