using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Wardrobe.Api.Storage;
using Wardrobe.Contracts;

namespace Wardrobe.Api.Application;

public sealed partial class SyncApplicationService
{
    private static bool SameWearLook(WearLookSnapshot? a, WearLookSnapshot? b) =>
        a is null ? b is null : b is not null && a.Id == b.Id && a.Date == b.Date &&
        a.Version == b.Version && a.IsDeleted == b.IsDeleted &&
        a.SourceOutfitId == b.SourceOutfitId && a.SourceOutfitName == b.SourceOutfitName &&
        a.ItemIds.SequenceEqual(b.ItemIds, StringComparer.Ordinal);

    private static WearLookSnapshot? ValidateWearLookGroup(IReadOnlyList<WearWithLaundrySnapshot> payloads)
    {
        var first = payloads[0];
        var look = first.Look;
        if (payloads.Any(p => !SameWearLook(look, p.Look)))
            throw new OperationRejectedException("invalid_wear_look");
        if (look is null) return null;
        if (look.Id != first.GroupId || look.Date != first.Wear.Date || look.Version != 0 || look.IsDeleted ||
            look.ItemIds.Count is < 1 or > 100 || look.ItemIds.Any(string.IsNullOrWhiteSpace) ||
            look.ItemIds.Distinct(StringComparer.Ordinal).Count() != look.ItemIds.Count ||
            payloads.Any(p => !look.ItemIds.Contains(p.Wear.ItemId, StringComparer.Ordinal)) ||
            look.SourceOutfitName?.Length > 100 || look.SourceOutfitId?.Length > 200)
            throw new OperationRejectedException("invalid_wear_look");
        return look;
    }

    private async Task ValidateWearLookSelectionsAsync(Guid ownerId, WearLookSnapshot look,
        IReadOnlyList<WearWithLaundrySnapshot> payloads, CancellationToken ct)
    {
        var lookId = look.Id.ToString("D");
        // A group ID can never replace another group's historical snapshot, even
        // after that snapshot was tombstoned. Exact receipt replay was handled first.
        if (await db.EntityStates.AnyAsync(s => s.EntityKind == SyncEntityKind.WearLook && s.EntityId == lookId, ct))
            throw new OperationRejectedException("wear_look_exists");
        var newItems = payloads.Select(p => p.Wear.ItemId).ToHashSet(StringComparer.Ordinal);
        foreach (var itemId in look.ItemIds)
        {
            if (!await db.EntityStates.AnyAsync(s => s.OwnerId == ownerId && s.EntityKind == SyncEntityKind.Garment &&
                    s.EntityId == itemId && !s.IsDeleted, ct))
                throw new OperationRejectedException("entity_not_found");
            if (newItems.Contains(itemId)) continue;
            var wearId = $"{itemId}|{look.Date:yyyy-MM-dd}";
            if (!await db.EntityStates.AnyAsync(s => s.OwnerId == ownerId && s.EntityKind == SyncEntityKind.Wear &&
                    s.EntityId == wearId && !s.IsDeleted, ct))
                throw new OperationRejectedException("wear_look_selection_not_recorded");
        }
    }

    private async Task WriteWearLookAsync(Guid ownerId, SyncOperation source, WearLookSnapshot look, CancellationToken ct)
    {
        var state = new EntityStateEntity { OwnerId = ownerId, EntityKind = SyncEntityKind.WearLook, EntityId = look.Id.ToString("D") };
        db.EntityStates.Add(state);
        // Every preceding wear/garment revision has been saved within the group
        // savepoint. This allocates one unique companion revision in that transaction.
        await WriteLaundryRevisionAsync(ownerId, source.OperationId, state,
            version => JsonSerializer.Serialize(look with { Version = version }, Json), source.ClientChangedAtUtc, ct);
    }

    private async Task TombstoneSourceWearLookIfCompleteAsync(Guid ownerId, SyncOperationEntity source,
        SyncOperation undo, CancellationToken ct)
    {
        WearWithLaundrySnapshot? envelope;
        try { envelope = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(source.PayloadJson, Json); }
        catch (Exception exception) when (exception is JsonException or ArgumentException) { return; }
        if (envelope?.Look is not { } originalLook) return;

        // Ordinary UndoWear has no rejection savepoint. From here on, incomplete
        // or changed provenance preserves the look and never rejects a mutated wear.
        // Save pending wear/garment revisions before querying undo provenance and
        // allocating the optional look tombstone. Any database failure aborts Push.
        await db.SaveChangesAsync(ct);
        var lookId = envelope.GroupId.ToString("D");
        var lookState = await db.EntityStates.SingleOrDefaultAsync(s => s.OwnerId == ownerId &&
            s.EntityKind == SyncEntityKind.WearLook && s.EntityId == lookId, ct);
        if (lookState is null || lookState.IsDeleted || lookState.Version != 1) return;
        var lookRevision = await db.SyncRevisions.AsNoTracking().SingleOrDefaultAsync(r => r.OwnerId == ownerId &&
            r.Revision == lookState.LastServerRevision && r.EntityKind == SyncEntityKind.WearLook && r.EntityId == lookId &&
            r.Kind == SyncOperationKind.Upsert && r.EntityVersion == 1, ct);
        if (lookRevision is null || !envelope.GroupOperationIds.Contains(lookRevision.OperationId)) return;

        foreach (var sourceId in envelope.GroupOperationIds)
        {
            var member = await db.SyncOperations.AsNoTracking().SingleOrDefaultAsync(o => o.OwnerId == ownerId &&
                o.OperationId == sourceId && o.EntityKind == SyncEntityKind.Wear && o.Kind == SyncOperationKind.WearWithLaundry &&
                o.Status == SyncApplyStatus.Applied, ct);
            if (member is null) return;
            var original = await db.SyncRevisions.AsNoTracking().SingleOrDefaultAsync(r => r.OwnerId == ownerId &&
                r.Revision == member.ServerRevision && r.OperationId == sourceId && r.EntityKind == SyncEntityKind.Wear &&
                r.EntityId == member.EntityId && r.Kind == SyncOperationKind.Upsert, ct);
            if (original is null) return;
            var wear = await db.EntityStates.AsNoTracking().SingleOrDefaultAsync(s => s.OwnerId == ownerId &&
                s.EntityKind == SyncEntityKind.Wear && s.EntityId == member.EntityId, ct);
            if (wear is null || !wear.IsDeleted || wear.Version != original.EntityVersion + 1) return;
            var deletion = await db.SyncRevisions.AsNoTracking().SingleOrDefaultAsync(r => r.OwnerId == ownerId &&
                r.Revision == wear.LastServerRevision && r.EntityKind == SyncEntityKind.Wear && r.EntityId == member.EntityId &&
                r.Kind == SyncOperationKind.Delete && r.EntityVersion == wear.Version, ct);
            if (deletion is null) return;
            var acceptedUndo = await db.SyncOperations.AsNoTracking().SingleOrDefaultAsync(o => o.OwnerId == ownerId &&
                o.OperationId == deletion.OperationId && o.EntityKind == SyncEntityKind.Wear && o.EntityId == member.EntityId &&
                o.Kind == SyncOperationKind.UndoWear && o.Status == SyncApplyStatus.Applied && o.ServerRevision == deletion.Revision, ct);
            if (acceptedUndo is null || JsonSerializer.Deserialize<WearUndoSnapshot>(acceptedUndo.PayloadJson, Json)?.OriginalOperationId != sourceId)
                return;
        }

        // Only NEW group members govern completion. Previously worn selections
        // and their original group's look stay intact, as do all newer replacements.
        var revision = await NextRevisionAsync(ct);
        lookState.Version++;
        lookState.IsDeleted = true;
        lookState.DeletedAtUtc = clock.UtcNow;
        lookState.LastServerRevision = revision;
        lookState.ClientChangedAtUtc = undo.ClientChangedAtUtc;
        lookState.PayloadJson = JsonSerializer.Serialize(originalLook with { Version = lookState.Version, IsDeleted = true }, Json);
        db.SyncRevisions.Add(new SyncRevisionEntity
        {
            Revision = revision, OwnerId = ownerId, OperationId = undo.OperationId,
            EntityKind = SyncEntityKind.WearLook, EntityId = lookId, Kind = SyncOperationKind.Delete,
            EntityVersion = lookState.Version, AcceptedAtUtc = clock.UtcNow, PayloadJson = lookState.PayloadJson
        });
    }
}
