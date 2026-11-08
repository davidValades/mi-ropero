using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Wardrobe.Api.Storage;
using Wardrobe.Contracts;
using Wardrobe.Domain;

namespace Wardrobe.Api.Application;

public interface IOutfitPreferenceCatalog
{
    Task<OutfitPreferenceCatalogSnapshot> GetOutfitPreferencesAsync(Guid ownerId, CancellationToken ct);
}

public sealed partial class SyncApplicationService
{
    public async Task<OutfitPreferenceCatalogSnapshot> GetOutfitPreferencesAsync(Guid ownerId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var rows = await db.OutfitPreferences.AsNoTracking().Where(p => p.OwnerId == ownerId).OrderBy(p => p.Key).ToListAsync(ct);
        var revision = await db.SyncRevisions.Where(r => r.OwnerId == ownerId).MaxAsync(r => (long?)r.Revision, ct) ?? 0;
        var values = rows.Select(r => JsonSerializer.Deserialize<OutfitPreferenceSnapshot>(r.PayloadJson, Json)!).ToArray();
        await tx.CommitAsync(ct);
        return new(revision, Array.AsReadOnly(values));
    }

    private async Task<SyncOperationReceipt> ApplyOutfitPreferenceAsync(Guid ownerId, Guid deviceId, SyncOperation op, CancellationToken ct, int protocol)
    {
        if (op.Kind is not (SyncOperationKind.Upsert or SyncOperationKind.Delete))
            throw new OperationRejectedException("invalid_operation");
        OutfitPreferenceSnapshot value;
        try
        {
            value = JsonSerializer.Deserialize<OutfitPreferenceSnapshot>(op.PayloadJson, Json) ?? throw new JsonException();
            if (value.ItemIds is null || value.ItemIds.Count is < 1 or > 12 || value.ItemIds.Any(id => id is null || id.Length > 128) ||
                OutfitPreferenceKey.Create(value.ItemIds) != op.EntityId || value.Key != op.EntityId ||
                value.Version != op.BaseVersion || value.IsDeleted != (op.Kind == SyncOperationKind.Delete) ||
                (value.IsDeleted ? value.Value is not null : value.Value is null || !Enum.IsDefined(value.Value.Value)))
                throw new OperationRejectedException("invalid_payload");
        }
        catch (JsonException) { throw new OperationRejectedException("invalid_payload"); }
        catch (ArgumentException) { throw new OperationRejectedException("invalid_payload"); }
        if (value.SuperLikeProtocol is not (0 or 1) ||
            value.IsSuperLike && (value.IsDeleted || value.Value != OutfitPreferenceValue.Like || value.SuperLikeProtocol != 1) ||
            value.SuperLikeProtocol == 1 && value.PreferenceProtocol != 2)
            throw new OperationRejectedException("invalid_payload");
        if (value.PreferenceProtocol is not (0 or 2) ||
            (value.PreferenceProtocol == 2 || value.PreviousPreferenceOperationId is not null) && protocol < 2)
            throw new OperationRejectedException("recommendation_protocol_required");
        if (value.PreviousPreferenceOperationId is not null && value.PreferenceProtocol != 2)
            throw new OperationRejectedException("invalid_payload");
        var state = await db.OutfitPreferences.SingleOrDefaultAsync(p => p.OwnerId == ownerId && p.Key == op.EntityId, ct);
        if (value.PreviousPreferenceOperationId is { } previousId)
        {
            var previous = await db.SyncOperations.SingleOrDefaultAsync(p => p.OperationId == previousId, ct);
            if (previous is null || previous.OwnerId != ownerId || previous.EntityKind != SyncEntityKind.OutfitPreference ||
                previous.EntityId != op.EntityId || previous.Status != SyncApplyStatus.Applied || state is null ||
                !await db.SyncRevisions.AnyAsync(r => r.Revision == previous.ServerRevision && r.OperationId == previousId &&
                    r.OwnerId == ownerId && r.EntityKind == SyncEntityKind.OutfitPreference &&
                    r.EntityId == op.EntityId && r.EntityVersion == state.Version, ct))
                throw new OperationRejectedException("preference_dependency_changed");
        }
        if ((state?.Version ?? 0) != op.BaseVersion) throw new OperationRejectedException("conflict_lost");
        // A tombstone can be retained/removed after garment deletion. New reactions require owned, active garments.
        foreach (var id in value.ItemIds.Distinct(StringComparer.Ordinal))
        {
            var owned = await db.EntityStates.AnyAsync(g => g.OwnerId == ownerId && g.EntityKind == SyncEntityKind.Garment &&
                g.EntityId == id && (value.IsDeleted || !g.IsDeleted), ct);
            if (!owned) throw new OperationRejectedException("entity_not_found");
        }
        var canonical = value with { Version = (state?.Version ?? 0) + 1, PreferenceProtocol = 0, SuperLikeProtocol = 0, PreviousPreferenceOperationId = null,
            ItemIds = Array.AsReadOnly(value.ItemIds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray()) };
        var json = JsonSerializer.Serialize(canonical, Json);
        if (state is null) { state = new() { OwnerId = ownerId, Key = value.Key }; db.OutfitPreferences.Add(state); }
        state.Version = canonical.Version; state.PayloadJson = json;
        var revision = await NextRevisionAsync(ct);
        db.SyncRevisions.Add(new() { Revision = revision, OwnerId = ownerId, OperationId = op.OperationId,
            EntityKind = op.EntityKind, EntityId = op.EntityId, Kind = op.Kind, EntityVersion = canonical.Version,
            AcceptedAtUtc = clock.UtcNow, PayloadJson = json });
        db.SyncOperations.Add(new() { OperationId = op.OperationId, OwnerId = ownerId, DeviceId = deviceId,
            EntityKind = op.EntityKind, EntityId = op.EntityId, Kind = op.Kind, BaseVersion = op.BaseVersion,
            ClientChangedAtUtc = op.ClientChangedAtUtc, PayloadJson = op.PayloadJson, ServerRevision = revision,
            AcceptedAtUtc = clock.UtcNow, Status = SyncApplyStatus.Applied });
        return new(op.OperationId, SyncApplyStatus.Applied, revision, null);
    }
}
