using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Wardrobe.Api.Storage;
using Wardrobe.Contracts;
using Wardrobe.Domain;

namespace Wardrobe.Api.Application;

public sealed partial class SyncApplicationService
{
    private async Task<SyncOperationReceipt> ApplyWearUndoAsync(
        Guid ownerId, Guid deviceId, SyncOperation operation, CancellationToken ct)
    {
        WearUndoSnapshot undo;
        try
        {
            undo = JsonSerializer.Deserialize<WearUndoSnapshot>(operation.PayloadJson, Json)
                ?? throw new ArgumentException("Falta la referencia original.");
            GarmentSyncValidation.ValidateWearUndoIdentity(operation, undo);
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException)
        {
            throw new OperationRejectedException("invalid_payload");
        }

        var source = await db.SyncOperations.AsNoTracking().SingleOrDefaultAsync(o =>
            o.OwnerId == ownerId && o.OperationId == undo.OriginalOperationId &&
            o.EntityKind == SyncEntityKind.Wear && o.EntityId == operation.EntityId &&
            (o.Kind == SyncOperationKind.Upsert || o.Kind == SyncOperationKind.WearWithLaundry) && o.Status == SyncApplyStatus.Applied, ct);
        if (source is null || source.ServerRevision <= 0)
            throw new OperationRejectedException("undo_source_not_accepted");
        var originalRevision = await db.SyncRevisions.AsNoTracking().SingleOrDefaultAsync(r =>
            r.OwnerId == ownerId && r.Revision == source.ServerRevision && r.OperationId == source.OperationId &&
            r.EntityKind == SyncEntityKind.Wear && r.EntityId == operation.EntityId && r.Kind == SyncOperationKind.Upsert, ct);
        if (originalRevision is null)
            throw new OperationRejectedException("undo_source_not_accepted");

        var state = await db.EntityStates.SingleOrDefaultAsync(s => s.OwnerId == ownerId &&
            s.EntityKind == SyncEntityKind.Wear && s.EntityId == operation.EntityId, ct);
        if (state is null || state.IsDeleted || state.Version != originalRevision.EntityVersion ||
            state.LastServerRevision != originalRevision.Revision)
            throw new OperationRejectedException("undo_target_changed");

        var version = originalRevision.EntityVersion + 1;
        var revision = await NextRevisionAsync(ct);
        var acceptedAt = clock.UtcNow;
        var payload = JsonSerializer.Serialize(new WearSnapshot(undo.ItemId, undo.Date, true, version), Json);
        // The condition in this UPDATE, not the prior read or client timestamp,
        // authorizes deletion. ExecuteUpdate bypasses EF's change tracker.
        var updated = await db.EntityStates.Where(s => s.OwnerId == ownerId &&
                s.EntityKind == SyncEntityKind.Wear && s.EntityId == operation.EntityId && !s.IsDeleted &&
                s.Version == originalRevision.EntityVersion && s.LastServerRevision == originalRevision.Revision)
            .ExecuteUpdateAsync(set => set
                .SetProperty(s => s.Version, version)
                .SetProperty(s => s.IsDeleted, true)
                .SetProperty(s => s.DeletedAtUtc, (DateTimeOffset?)acceptedAt)
                .SetProperty(s => s.PayloadJson, payload)
                .SetProperty(s => s.LastServerRevision, revision)
                .SetProperty(s => s.ClientChangedAtUtc, operation.ClientChangedAtUtc), ct);
        if (updated != 1)
            throw new OperationRejectedException("undo_target_changed");
        await db.Entry(state).ReloadAsync(ct);

        var savedOperation = new SyncOperationEntity
        {
            OperationId = operation.OperationId, OwnerId = ownerId, DeviceId = deviceId,
            EntityKind = SyncEntityKind.Wear, EntityId = operation.EntityId, Kind = SyncOperationKind.UndoWear,
            BaseVersion = operation.BaseVersion, ClientChangedAtUtc = operation.ClientChangedAtUtc,
            PayloadJson = operation.PayloadJson, ServerRevision = revision, AcceptedAtUtc = acceptedAt,
            Status = SyncApplyStatus.Applied
        };
        db.SyncOperations.Add(savedOperation);
        db.SyncRevisions.Add(new SyncRevisionEntity
        {
            Revision = revision, OwnerId = ownerId, OperationId = operation.OperationId,
            EntityKind = SyncEntityKind.Wear, EntityId = operation.EntityId, Kind = SyncOperationKind.Delete,
            EntityVersion = version, AcceptedAtUtc = acceptedAt, PayloadJson = payload
        });
        string? detail = null;
        if (source.Kind == SyncOperationKind.WearWithLaundry)
        {
            WearWithLaundrySnapshot? sourceEnvelope;
            try { sourceEnvelope = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(source.PayloadJson, Json); }
            catch (JsonException) { sourceEnvelope = null; }
            var garmentState = await db.EntityStates.SingleOrDefaultAsync(s => s.OwnerId == ownerId &&
                s.EntityKind == SyncEntityKind.Garment && s.EntityId == undo.ItemId, ct);
            var garment = garmentState is null ? null : JsonSerializer.Deserialize<GarmentSnapshot>(garmentState.PayloadJson, Json);
            if (sourceEnvelope?.HasTimedLaundryHold == true && garmentState is { IsDeleted: false } && garment is { Availability: Availability.Laundry } &&
                garment.Laundry?.SourceWearOperationId == undo.OriginalOperationId)
            {
                // Persist the wear revision before allocating the companion garment revision,
                // still inside the same transaction/savepoint as the original authorized Undo.
                await db.SaveChangesAsync(ct);
                await WriteLaundryRevisionAsync(ownerId, operation.OperationId, garmentState, v =>
                    JsonSerializer.Serialize(garment with { Version = v, Availability = Availability.Available, Laundry = null }, Json),
                    operation.ClientChangedAtUtc, ct);
            }
            else if (sourceEnvelope?.HasTimedLaundryHold == true && garmentState is { IsDeleted: false } && garment is { Laundry: not null })
                detail = "laundry_preserved";
            await TombstoneSourceWearLookIfCompleteAsync(ownerId, source, operation, ct);
        }
        savedOperation.Detail = detail;
        return new(operation.OperationId, SyncApplyStatus.Applied, revision, detail);
    }
}
