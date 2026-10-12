using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.Sync;

namespace Wardrobe.Web.State;

public sealed record WearActionResult(DateOnly Date, bool Changed);
public sealed partial class PwaWardrobeState
{
    public Task<DateOnly> GetTodayAsync(CancellationToken cancellationToken) => clientDateProvider is not null
        ? clientDateProvider.GetTodayAsync(cancellationToken) : Task.FromResult(DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime));

    public async Task<WearActionResult> RecordWearTodayAsync(string garmentId, bool worn, CancellationToken cancellationToken)
    {
        if (worn)
        {
            var result = await RecordOutfitWearTodayAsync([garmentId], null, cancellationToken);
            return new(result.Date, result.Changes.Count > 0);
        }
        var date = await GetTodayAsync(cancellationToken);
        var id = $"{garmentId}|{date:yyyy-MM-dd}";
        var operationId = Guid.NewGuid();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var current = await local.ReadAsync(cancellationToken);
            var device = RequireDevice(current);
            var existing = current.WearHistory.FirstOrDefault(w => w.ItemId == garmentId && w.Date == date && !w.IsDeleted);
            if (!current.Garments.TryGetValue(garmentId, out var garment) || worn && existing is null && (garment.IsDeleted || EffectiveAvailability(garment) != Availability.Available))
                throw new InvalidOperationException("Solo puedes registrar una prenda disponible.");
            if (current.ChangeReviews.Any(r => r.Attempted.EntityKind == SyncEntityKind.Wear && r.Attempted.EntityId == id))
                throw new InvalidOperationException("Revisa primero el uso pendiente de este día.");
            if ((existing is not null) == worn) { Replace(current); return new(date, false); }
            if (current.WearSources.TryGetValue(id, out var source))
            {
                if (!CanUndoWear(current, garmentId, date))
                    throw new InvalidOperationException("Este uso ha cambiado. Sincroniza y revisa su origen antes de deshacerlo.");
                await UndoOutfitWearAsync(new(device, date, [new(garmentId, source.OperationId, source.UndoOperationId)], 0)
                    { LookId = source.LookId }, cancellationToken);
                return new(date, true);
            }
            if (!CanUndoWear(current, garmentId, date))
                throw new InvalidOperationException("Deshaz este uso desde el dispositivo de origen. No se conserva una referencia segura aquí.");
            var version = current.WearVersions.GetValueOrDefault(id, existing?.Version ?? 0);
            var payload = new WearSnapshot(garmentId, date, !worn, version);
            var op = NewOperation(current, operationId, device, SyncEntityKind.Wear, id,
                worn ? SyncOperationKind.Upsert : SyncOperationKind.Delete, version, payload);
            var next = LocalWardrobeState.ApplyRemote(current with
            {
                Outbox = [.. current.Outbox, op], PendingBasePayloads = BasesWith(current, op, existing ?? payload with { IsDeleted = true })
            }, [], new(current.Cursor, []));
            if (!await local.TrySaveSnapshotAsync(current, next, cancellationToken)) continue;
            Replace(next); LastSyncStatus = SyncStatus.PendingChanges; return new(date, true);
        }
        throw new LocalStoreContentionException();
    }

    public bool CanUndoWear(string garmentId, DateOnly date) => CanUndoWear(Local, garmentId, date);

    private static bool CanUndoWear(LocalWardrobeState current, string garmentId, DateOnly date)
    {
        var id = WearId(garmentId, date);
        if (!current.WearHistory.Any(w => w.ItemId == garmentId && w.Date == date && !w.IsDeleted) ||
            current.ChangeReviews.Any(r => r.Attempted.EntityKind == SyncEntityKind.Wear && r.Attempted.EntityId == id)) return false;
        if (current.WearSources.TryGetValue(id, out var source))
            return source.DeviceId == current.DeviceId && source.IsCurrent && !source.IsUndone &&
                LocalWardrobeState.MatchesWearSourceVersion(current, id, source);
        return !current.WearLooks.Any(l => l.Date == date && l.ItemIds.Contains(garmentId)) &&
            current.Garments.GetValueOrDefault(garmentId)?.Laundry is null;
    }
}
