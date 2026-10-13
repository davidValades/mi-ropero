using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Wardrobe.Api.Storage;
using Wardrobe.Contracts;
using Wardrobe.Domain;

namespace Wardrobe.Api.Application;

public sealed partial class SyncApplicationService
{
    private static Guid? ReadLaundryGroupId(SyncOperation operation)
    {
        // Read the group identity independently of companion deserialization so a
        // malformed Look still rejects every member of its group at the savepoint.
        try
        {
            using var document = JsonDocument.Parse(operation.PayloadJson);
            foreach (var property in document.RootElement.EnumerateObject())
                if (string.Equals(property.Name, "groupId", StringComparison.OrdinalIgnoreCase) &&
                    property.Value.ValueKind == JsonValueKind.String && property.Value.TryGetGuid(out var id)) return id;
            return null;
        }
        catch (JsonException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    private async Task<string> PreserveLaundryMetadataAsync(Guid ownerId, SyncOperation operation,
        string incomingJson, string? currentJson, CancellationToken ct)
    {
        var incoming = JsonSerializer.Deserialize<GarmentSnapshot>(incomingJson, Json)!;
        var current = currentJson is null ? null : JsonSerializer.Deserialize<GarmentSnapshot>(currentJson, Json);
        // Intent comes from the accepted base, including holds already reconciled
        // by another device. Legacy metadata snapshots omit the laundry field.
        var baseJson = operation.BaseVersion == 0 ? null : await db.SyncRevisions.AsNoTracking()
            .Where(r => r.OwnerId == ownerId && r.EntityKind == SyncEntityKind.Garment &&
                r.EntityId == operation.EntityId && r.EntityVersion == operation.BaseVersion)
            .OrderByDescending(r => r.Revision)
            .Select(r => r.PayloadJson)
            .FirstOrDefaultAsync(ct);
        var baseline = baseJson is null ? null : JsonSerializer.Deserialize<GarmentSnapshot>(baseJson, Json);
        // Ordinary snapshots cannot release/replace a timed hold. Report a
        // deliberate choice for review instead of claiming it was applied.
        if (operation.Kind == SyncOperationKind.Upsert && (current?.Laundry is not null || baseline?.Laundry is not null) &&
            incoming.Availability != (baseline ?? current)!.Availability)
            throw new OperationRejectedException("No se puede cambiar la disponibilidad de un lavado temporizado mediante una edición de metadatos. Sincroniza y revisa el lavado antes de cambiar su estado.");
        if (current?.Laundry is { } hold)
            return JsonSerializer.Serialize(incoming with { Laundry = hold, Availability = current.Availability }, Json);
        if (current is not null && baseline?.Laundry is not null && incoming.Availability == baseline.Availability &&
            (incoming.Laundry is null || incoming.Laundry == baseline.Laundry))
            return JsonSerializer.Serialize(incoming with { Laundry = current.Laundry, Availability = current.Availability }, Json);
        // No caller can invent a server-authorized hold through metadata/import.
        if (incoming.Laundry is not null) throw new OperationRejectedException("laundry_requires_explicit_operation");
        return incomingJson;
    }

    private async Task<IReadOnlyList<SyncOperationReceipt>> ApplyWearLaundryGroupAsync(
        Guid ownerId, Guid deviceId, IReadOnlyList<SyncOperation> operations, CancellationToken ct, bool contiguous = true)
    {
        if (operations.Count is < 1 or > 100) throw new OperationRejectedException("invalid_laundry_group");
        var ids = operations.Select(o => o.OperationId).OrderBy(id => id.ToString("N"), StringComparer.Ordinal).ToArray();
        var payloads = new List<WearWithLaundrySnapshot>();
        foreach (var operation in operations)
        {
            ValidateOperationIdentity(deviceId, operation);
            WearWithLaundrySnapshot payload;
            try
            {
                payload = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(operation.PayloadJson, Json)
                    ?? throw new JsonException();
            }
            catch (Exception exception) when (exception is JsonException or ArgumentException)
            { throw new OperationRejectedException("invalid_payload"); }
            if (operation.EntityKind != SyncEntityKind.Wear || payload.Wear is null || payload.GroupId == Guid.Empty ||
                payload.GroupOperationIds is null || !payload.GroupOperationIds.SequenceEqual(ids) ||
                payload.GarmentBaseVersion < 0 || payload.Wear.IsDeleted || payload.Wear.Date == default ||
                operation.EntityId != $"{payload.Wear.ItemId}|{payload.Wear.Date:yyyy-MM-dd}" ||
                string.IsNullOrWhiteSpace(payload.Wear.ItemId) || payload.Wear.Date > _calendar.Today(clock.UtcNow) ||
                payload.StartedAtUtc > clock.UtcNow ||
                payload.HasTimedLaundryHold && !new LaundryHold(operation.OperationId, operation.OperationId, payload.StartedAtUtc, payload.AvailableAtUtc).IsValid)
                throw new OperationRejectedException("invalid_laundry_group");
            if (payloads.Count > 0 && (payload.GroupId != payloads[0].GroupId ||
                payload.StartedAtUtc != payloads[0].StartedAtUtc || payload.AvailableAtUtc != payloads[0].AvailableAtUtc ||
                payload.Wear.Date != payloads[0].Wear.Date)) throw new OperationRejectedException("invalid_laundry_group");
            payloads.Add(payload);
        }
        if (payloads.Select(p => p.Wear.ItemId).Distinct(StringComparer.Ordinal).Count() != operations.Count)
            throw new OperationRejectedException("invalid_laundry_group");

        var look = ValidateWearLookGroup(payloads);

        var previous = await db.SyncOperations.Where(o => ids.Contains(o.OperationId)).ToListAsync(ct);
        if (previous.Any(o => o.OwnerId != ownerId || o.DeviceId != deviceId)) throw new UnauthorizedAccessException();
        if (previous.Count > 0)
        {
            if (previous.Count != operations.Count || previous.Any(old =>
                !operations.Any(op => op.OperationId == old.OperationId && op.EntityId == old.EntityId &&
                    op.Kind == old.Kind && op.BaseVersion == old.BaseVersion && op.ClientChangedAtUtc == old.ClientChangedAtUtc &&
                    op.PayloadJson == old.PayloadJson))) throw new OperationRejectedException("laundry_replay_mismatch");
            return operations.Select(op => previous.Single(old => old.OperationId == op.OperationId).ToReceipt()).ToArray();
        }
        // Receipt recovery is read-only and permits any order. New effects must
        // not move across an ordinary operation inside the supplied queue.
        if (!contiguous) throw new OperationRejectedException("laundry_group_interleaved");

        if (look is not null) await ValidateWearLookSelectionsAsync(ownerId, look, payloads, ct);

        var garments = new List<(EntityStateEntity State, GarmentSnapshot Snapshot)>();
        var wears = new List<EntityStateEntity?>();
        for (var i = 0; i < operations.Count; i++)
        {
            var p = payloads[i];
            var itemId = p.Wear.ItemId;
            var garmentState = await db.EntityStates.SingleOrDefaultAsync(s => s.OwnerId == ownerId &&
                s.EntityKind == SyncEntityKind.Garment && s.EntityId == itemId, ct);
            if (garmentState is null || garmentState.IsDeleted) throw new OperationRejectedException("entity_not_found");
            var garment = JsonSerializer.Deserialize<GarmentSnapshot>(garmentState.PayloadJson, Json)!;
            if (garmentState.Version != p.GarmentBaseVersion ||
                LaundryPolicy.EffectiveAvailability(garment.Availability, garment.Laundry, clock.UtcNow) != Availability.Available)
                throw new OperationRejectedException("laundry_target_changed");
            var wearId = operations[i].EntityId;
            var wear = await db.EntityStates.SingleOrDefaultAsync(s => s.EntityKind == SyncEntityKind.Wear && s.EntityId == wearId, ct);
            if (wear is not null && (wear.OwnerId != ownerId || !wear.IsDeleted || wear.Version != operations[i].BaseVersion) ||
                wear is null && operations[i].BaseVersion != 0) throw new OperationRejectedException("laundry_target_changed");
            garments.Add((garmentState, garment)); wears.Add(wear);
        }

        var result = new List<SyncOperationReceipt>();
        // Stable item ordering prevents groups acquiring their garment locks in opposite order.
        foreach (var index in Enumerable.Range(0, operations.Count).OrderBy(i => payloads[i].Wear.ItemId, StringComparer.Ordinal))
        {
            var operation = operations[index]; var payload = payloads[index];
            var wear = wears[index] ?? new EntityStateEntity { OwnerId = ownerId, EntityKind = SyncEntityKind.Wear, EntityId = operation.EntityId };
            if (wears[index] is null) db.EntityStates.Add(wear);
            var revision = await WriteLaundryRevisionAsync(ownerId, operation.OperationId, wear,
                version => JsonSerializer.Serialize(payload.Wear with { Version = version }, Json), operation.ClientChangedAtUtc, ct);
            db.SyncOperations.Add(new SyncOperationEntity
            {
                OperationId = operation.OperationId, OwnerId = ownerId, DeviceId = deviceId,
                EntityKind = SyncEntityKind.Wear, EntityId = operation.EntityId, Kind = operation.Kind,
                BaseVersion = operation.BaseVersion, ClientChangedAtUtc = operation.ClientChangedAtUtc,
                PayloadJson = operation.PayloadJson, ServerRevision = revision, AcceptedAtUtc = clock.UtcNow, Status = SyncApplyStatus.Applied
            });
            await db.SaveChangesAsync(ct);
            if (payload.HasTimedLaundryHold)
            {
                var (state, item) = garments[index];
                var hold = new LaundryHold(operation.OperationId, operation.OperationId, payload.StartedAtUtc, payload.AvailableAtUtc);
                var expired = clock.UtcNow >= hold.AvailableAtUtc;
                await WriteLaundryRevisionAsync(ownerId, operation.OperationId, state, version =>
                    JsonSerializer.Serialize(item with { Version = version, Availability = expired ? Availability.Available : Availability.Laundry,
                        Laundry = expired ? null : hold }, Json), operation.ClientChangedAtUtc, ct);
                await db.SaveChangesAsync(ct);
            }
            result.Add(new(operation.OperationId, SyncApplyStatus.Applied, revision, null));
        }
        if (look is not null)
        {
            var source = operations.Single(o => o.OperationId == ids[0]);
            await WriteWearLookAsync(ownerId, source, look, ct);
        }
        return operations.Select(op => result.Single(r => r.OperationId == op.OperationId)).ToArray();
    }

    private async Task<SyncOperationReceipt> ApplyLaundryAvailabilityAsync(Guid ownerId, Guid deviceId, SyncOperation operation, CancellationToken ct)
    {
        if (operation.EntityKind != SyncEntityKind.Garment) throw new OperationRejectedException("invalid_operation");
        SetLaundryAvailabilitySnapshot payload;
        try { payload = JsonSerializer.Deserialize<SetLaundryAvailabilitySnapshot>(operation.PayloadJson, Json) ?? throw new JsonException(); }
        catch (JsonException) { throw new OperationRejectedException("invalid_payload"); }
        if (payload.ItemId != operation.EntityId || !Enum.IsDefined(payload.Availability)) throw new OperationRejectedException("invalid_payload");
        var state = await db.EntityStates.SingleOrDefaultAsync(s => s.OwnerId == ownerId && s.EntityKind == SyncEntityKind.Garment && s.EntityId == payload.ItemId, ct);
        if (state is null || state.IsDeleted) throw new OperationRejectedException("entity_not_found");
        var item = JsonSerializer.Deserialize<GarmentSnapshot>(state.PayloadJson, Json)!;
        if (state.Version != operation.BaseVersion || item.Laundry?.Id != payload.ExpectedHoldId)
            throw new OperationRejectedException("laundry_target_changed");
        var revision = await WriteLaundryRevisionAsync(ownerId, operation.OperationId, state, v =>
            JsonSerializer.Serialize(item with { Version = v, Availability = payload.Availability, Laundry = null }, Json), operation.ClientChangedAtUtc, ct);
        db.SyncOperations.Add(new SyncOperationEntity
        {
            OperationId = operation.OperationId, OwnerId = ownerId, DeviceId = deviceId,
            EntityKind = operation.EntityKind, EntityId = operation.EntityId, Kind = operation.Kind,
            BaseVersion = operation.BaseVersion, ClientChangedAtUtc = operation.ClientChangedAtUtc, PayloadJson = operation.PayloadJson,
            ServerRevision = revision, AcceptedAtUtc = clock.UtcNow, Status = SyncApplyStatus.Applied
        });
        return new(operation.OperationId, SyncApplyStatus.Applied, revision, null);
    }

    private async Task ReconcileExpiredLaundryAsync(Guid ownerId, CancellationToken ct)
    {
        var states = await db.EntityStates.Where(s => s.OwnerId == ownerId && s.EntityKind == SyncEntityKind.Garment && !s.IsDeleted)
            .OrderBy(s => s.EntityId).ToListAsync(ct);
        foreach (var state in states)
        {
            var item = JsonSerializer.Deserialize<GarmentSnapshot>(state.PayloadJson, Json)!;
            if (item.Availability != Availability.Laundry || item.Laundry is not { IsValid: true } hold || clock.UtcNow < hold.AvailableAtUtc) continue;
            await WriteLaundryRevisionAsync(ownerId, Guid.NewGuid(), state, version =>
                JsonSerializer.Serialize(item with { Version = version, Availability = Availability.Available, Laundry = null }, Json), clock.UtcNow, ct);
            await db.SaveChangesAsync(ct);
        }
    }

    private async Task<long> WriteLaundryRevisionAsync(Guid ownerId, Guid operationId, EntityStateEntity state,
        Func<long, string> payload, DateTimeOffset changedAt, CancellationToken ct)
    {
        var revision = await NextRevisionAsync(ct);
        state.Version++;
        state.PayloadJson = payload(state.Version);
        state.IsDeleted = false; state.DeletedAtUtc = null;
        state.LastServerRevision = revision; state.ClientChangedAtUtc = changedAt;
        db.SyncRevisions.Add(new SyncRevisionEntity
        {
            Revision = revision, OwnerId = ownerId, OperationId = operationId,
            EntityKind = state.EntityKind, EntityId = state.EntityId, Kind = SyncOperationKind.Upsert,
            EntityVersion = state.Version, AcceptedAtUtc = clock.UtcNow, PayloadJson = state.PayloadJson
        });
        return revision;
    }
}
