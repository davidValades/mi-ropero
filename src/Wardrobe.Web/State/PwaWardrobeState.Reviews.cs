using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.Sync;

namespace Wardrobe.Web.State;

public sealed partial class PwaWardrobeState
{
    public async Task DiscardReviewAsync(Guid operationId, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var current = await local.ReadAsync(cancellationToken);
            var review = current.ChangeReviews.FirstOrDefault(r => r.OperationId == operationId);
            if (review is null) { Replace(current); return; }
            if (review.RemotePayloadJson is null && !review.RemoteAbsenceConfirmed) throw new InvalidOperationException("Sincroniza para obtener la versión remota antes de descartar.");
            var groupId = RejectedWearLookGroupId(review.Attempted);
            var group = review.Attempted.EntityKind == SyncEntityKind.OutfitPreference
                ? current.ChangeReviews.Where(r => r.Attempted.EntityKind == SyncEntityKind.OutfitPreference && r.Attempted.EntityId == review.Attempted.EntityId).ToArray()
                : groupId is null ? [review] : current.ChangeReviews.Where(r => RejectedWearLookGroupId(r.Attempted) == groupId).ToArray();
            if (group.Any(r => r.RemotePayloadJson is null && !r.RemoteAbsenceConfirmed))
                throw new InvalidOperationException("Sincroniza para obtener todas las revisiones del uso antes de descartar el grupo.");
            var discarded = group.Select(r => r.OperationId).ToHashSet();
            var looks = current.WearLooks;
            var versions = current.WearLookVersions;
            var projections = current.WearLookProjections;
            if (groupId is { } lookId && current.WearLookProjections.GetValueOrDefault(lookId) is { Phase: WearLookPhase.NeedsReview } &&
                current.WearLookVersions.GetValueOrDefault(lookId) == 0)
            {
                looks = current.WearLooks.Where(look => look.Id != lookId).ToArray();
                versions = current.WearLookVersions.Where(pair => pair.Key != lookId).ToDictionary();
                projections = current.WearLookProjections.Where(pair => pair.Key != lookId).ToDictionary();
            }
            var next = current with
            {
                ChangeReviews = current.ChangeReviews.Where(r => !discarded.Contains(r.OperationId)).ToArray(),
                WearLooks = looks,
                WearLookVersions = versions,
                WearLookProjections = projections
            };
            // ApplyRemote has already restored the authoritative entity; do not overwrite a later local save.
            if (!await local.TrySaveSnapshotAsync(current, next, cancellationToken)) continue;
            Replace(next); LastSyncStatus = SyncStatus.PendingChanges; return;
        }
        throw new LocalStoreContentionException();
    }

    private static Guid? RejectedWearLookGroupId(SyncOperation operation)
    {
        if (operation.Kind != SyncOperationKind.WearWithLaundry) return null;
        return JsonSerializer.Deserialize<WearWithLaundrySnapshot>(operation.PayloadJson, Json)?.Look?.Id;
    }

    public async Task ResendReviewAsync(Guid operationId, GarmentEditorSession? reviewedGarment, CancellationToken cancellationToken)
    {
        var newId = Guid.NewGuid();
        var brandOperationId = Guid.NewGuid();
        var today = await GetTodayAsync(cancellationToken);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var current = await local.ReadAsync(cancellationToken);
            var review = current.ChangeReviews.FirstOrDefault(r => r.OperationId == operationId)
                ?? throw new InvalidOperationException("Este cambio ya se ha resuelto.");
            if (review.Attempted.Kind is SyncOperationKind.WearWithLaundry or SyncOperationKind.SetLaundryAvailability)
                throw new InvalidOperationException("Revisa y descarta el grupo rechazado; vuelve a confirmar el outfit o el lavado desde su ficha. No se reenvía una parte del grupo.");
            var remoteJson = review.RemotePayloadJson;
            if (remoteJson is null && !(review.RemoteAbsenceConfirmed && review.Attempted.EntityKind == SyncEntityKind.Wear))
                throw new InvalidOperationException("Sincroniza para obtener la versión remota antes de reenviar.");
            var device = RequireDevice(current);
            if (current.Outbox.Any(o => o.EntityKind == review.Attempted.EntityKind && o.EntityId == review.Attempted.EntityId))
                throw new InvalidOperationException("Hay otro cambio de esta prenda pendiente de sincronizar.");
            object payload;
            var queued = current;
            if (review.Attempted.EntityKind == SyncEntityKind.Garment)
            {
                var remote = JsonSerializer.Deserialize<GarmentSnapshot>(remoteJson!, Json)! with { Version = review.RemoteVersion };
                if (remote.IsDeleted || reviewedGarment is null || !reviewedGarment.MatchesSource(remote) ||
                    !current.Garments.TryGetValue(remote.Id, out var actual) || !reviewedGarment.MatchesSource(actual)) throw new GarmentChangedException();
                var submitted = reviewedGarment.CaptureForSave(today.Year) with { Photos = remote.Photos };
                var resolved = ResolveSelection(current, submitted, reviewedGarment.Brands);
                queued = QueueNewBrand(current, resolved, reviewedGarment.Brands, brandOperationId, device);
                payload = resolved;
            }
            else if (review.Attempted.EntityKind == SyncEntityKind.Wear)
            {
                var wear = WearOperationPayload.Read(review.Attempted.Kind, review.Attempted.EntityId, review.Attempted.PayloadJson, review.RemoteVersion);
                if (review.Attempted.Kind != SyncOperationKind.UndoWear &&
                    (wear.Date > today || !current.Garments.TryGetValue(wear.ItemId, out var garment) ||
                    review.Attempted.Kind != SyncOperationKind.Delete && (garment.IsDeleted || EffectiveAvailability(garment) != Availability.Available)))
                    throw new InvalidOperationException("Este uso ya no se puede registrar. Revisa el día y la prenda.");
                if (current.WearVersions.GetValueOrDefault(review.Attempted.EntityId) != review.RemoteVersion)
                    throw new InvalidOperationException("El uso remoto ha cambiado. Sincroniza y revísalo de nuevo.");
                payload = review.Attempted.Kind == SyncOperationKind.UndoWear
                    ? JsonSerializer.Deserialize<WearUndoSnapshot>(review.Attempted.PayloadJson, Json)!
                    : wear with { Version = review.RemoteVersion };
                remoteJson ??= JsonSerializer.Serialize(wear with { IsDeleted = true, Version = 0 }, Json);
            }
            else throw new InvalidOperationException("Este tipo de cambio necesita revisión fuera de esta ficha.");
            var op = NewOperation(queued, newId, device, review.Attempted.EntityKind, review.Attempted.EntityId,
                review.Attempted.Kind, review.RemoteVersion, payload);
            var next = LocalWardrobeState.ApplyRemote(queued with
            {
                ChangeReviews = current.ChangeReviews.Where(r => r.OperationId != operationId).ToArray(),
                Outbox = [.. queued.Outbox, op],
                PendingBasePayloads = new Dictionary<Guid, string>(current.PendingBasePayloads) { [newId] = remoteJson! }
            }, [], new(current.Cursor, []));
            if (!await local.TrySaveSnapshotAsync(current, next, cancellationToken)) continue;
            Replace(next); LastSyncStatus = SyncStatus.PendingChanges;
            if (payload is GarmentSnapshot saved) reviewedGarment!.MarkSaved(saved);
            return;
        }
        throw new LocalStoreContentionException();
    }
}
