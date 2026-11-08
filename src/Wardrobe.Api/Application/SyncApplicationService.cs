using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Wardrobe.Api.Storage;
using Wardrobe.Contracts;

namespace Wardrobe.Api.Application;

public sealed partial class SyncApplicationService(WardrobeDbContext db, IClock clock, IBlobStore blobs, WardrobeCalendarSettings? calendarSettings = null) : IOutfitPreferenceCatalog
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly WardrobeCalendarSettings _calendar = calendarSettings ?? new();

    public async Task<IReadOnlyList<SyncOperationReceipt>> PushAsync(
        Guid ownerId,
        Guid deviceId,
        SyncPushRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureAuthorizedDeviceAsync(ownerId, deviceId, cancellationToken);

        try
        {
            return await PushTransactionAsync(ownerId, deviceId, request, cancellationToken);
        }
        catch (Exception exception) when (SyncWriteContentionException.IsWriteContention(exception))
        {
            // Transaction disposal rolls back the entire batch before this catch.
            // No successful receipt escapes an aborted transaction.
            db.ChangeTracker.Clear();
            throw new SyncWriteContentionException(exception);
        }
    }

    private async Task<IReadOnlyList<SyncOperationReceipt>> PushTransactionAsync(
        Guid ownerId, Guid deviceId, SyncPushRequest request, CancellationToken cancellationToken)
    {
        var receipts = new List<SyncOperationReceipt>();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        await ReconcileExpiredLaundryAsync(ownerId, cancellationToken);
        var processed = new HashSet<Guid>();
        foreach (var operation in request.Operations)
        {
            if (!processed.Add(operation.OperationId)) continue;
            if (operation.Kind == SyncOperationKind.WearWithLaundry)
            {
                var groupId = ReadLaundryGroupId(operation);
                var members = groupId is null ? [operation] : request.Operations
                    .Where(o => o.Kind == SyncOperationKind.WearWithLaundry && ReadLaundryGroupId(o) == groupId).ToArray();
                foreach (var member in members) processed.Add(member.OperationId);
                await transaction.CreateSavepointAsync("laundry_group", cancellationToken);
                try
                {
                    var positions = request.Operations.Select((o, index) => (o, index))
                        .Where(p => members.Contains(p.o)).Select(p => p.index).ToArray();
                    var contiguous = positions.Length <= 1 || positions[^1] - positions[0] + 1 == positions.Length;
                    receipts.AddRange(await ApplyWearLaundryGroupAsync(ownerId, deviceId, members, cancellationToken, contiguous));
                }
                catch (OperationRejectedException rejection)
                {
                    await transaction.RollbackToSavepointAsync("laundry_group", cancellationToken);
                    db.ChangeTracker.Clear();
                    foreach (var member in members)
                    {
                        var previous = await db.SyncOperations.SingleOrDefaultAsync(o => o.OperationId == member.OperationId, cancellationToken);
                        if (previous is not null && (previous.OwnerId != ownerId || member.DeviceId != deviceId))
                            throw new UnauthorizedAccessException("La operación no pertenece al dispositivo autorizado.");
                        receipts.Add(previous is null
                            ? RecordRejectedOperation(ownerId, deviceId, member, rejection.Code)
                            : new(member.OperationId, SyncApplyStatus.Rejected, 0, rejection.Code));
                    }
                }
                await db.SaveChangesAsync(cancellationToken);
                await transaction.ReleaseSavepointAsync("laundry_group", cancellationToken);
                continue;
            }
            var existing = await db.SyncOperations.SingleOrDefaultAsync(candidate => candidate.OperationId == operation.OperationId, cancellationToken);
            if (existing is not null)
            {
                // A replacement device of the same owner may recover a lost receipt.
                // Keep the original operation untouched: never apply it twice. The
                // submitted operation must still identify the authenticated device.
                if (existing.OwnerId != ownerId || operation.DeviceId != deviceId)
                    throw new UnauthorizedAccessException("La operación no pertenece a este armario o dispositivo autorizado.");
                if (operation.EntityKind == SyncEntityKind.WearLook)
                {
                    receipts.Add(new(operation.OperationId, SyncApplyStatus.Rejected, 0, "invalid_operation"));
                    continue;
                }
                if (operation.EntityKind == SyncEntityKind.OutfitPreference &&
                    (existing.EntityKind != operation.EntityKind || existing.EntityId != operation.EntityId ||
                     existing.Kind != operation.Kind || existing.BaseVersion != operation.BaseVersion ||
                     existing.PayloadJson != operation.PayloadJson || existing.ClientChangedAtUtc != operation.ClientChangedAtUtc))
                {
                    receipts.Add(new(operation.OperationId, SyncApplyStatus.Rejected, 0, "preference_replay_mismatch"));
                    continue;
                }
                if (operation.Kind == SyncOperationKind.SetLaundryAvailability &&
                    (existing.Kind != operation.Kind || existing.EntityKind != operation.EntityKind ||
                     existing.EntityId != operation.EntityId || existing.BaseVersion != operation.BaseVersion ||
                     existing.PayloadJson != operation.PayloadJson || existing.ClientChangedAtUtc != operation.ClientChangedAtUtc))
                {
                    receipts.Add(new(operation.OperationId, SyncApplyStatus.Rejected, 0, "laundry_replay_mismatch"));
                    continue;
                }
                receipts.Add(existing.ToReceipt());
                continue;
            }

            await transaction.CreateSavepointAsync("single_operation", cancellationToken);
            try
            {
                if (operation.EntityKind == SyncEntityKind.Brand && request.BrandCatalogProtocol != 1)
                    throw new OperationRejectedException("brand_protocol_required");
                if (operation.EntityKind == SyncEntityKind.OutfitPreference && request.RecommendationProtocol is not (1 or 2))
                    throw new OperationRejectedException("recommendation_protocol_required");
                receipts.Add(await ApplyNewOperationAsync(ownerId, deviceId, operation, cancellationToken, request.RecommendationProtocol));
            }
            catch (OperationRejectedException rejection)
            {
                await transaction.RollbackToSavepointAsync("single_operation", cancellationToken);
                db.ChangeTracker.Clear();
                receipts.Add(RecordRejectedOperation(ownerId, deviceId, operation, rejection.Code));
            }

            // Persist each queued operation inside the enclosing transaction. This makes the
            // newly allocated revision and entity state visible to the next operation in the
            // same ordered batch, while preserving all-or-nothing transaction semantics.
            await db.SaveChangesAsync(cancellationToken);
            await transaction.ReleaseSavepointAsync("single_operation", cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return receipts;
    }

    public async Task<SyncPullResponse> PullAsync(Guid ownerId, long cursor, CancellationToken cancellationToken, int brandCatalogProtocol = 0, int recommendationProtocol = 0)
    {
        if (cursor < 0) throw new ArgumentOutOfRangeException(nameof(cursor));
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        await ReconcileExpiredLaundryAsync(ownerId, cancellationToken);

        var changes = await db.SyncRevisions
            .Where(revision => revision.OwnerId == ownerId && revision.Revision > cursor)
            .OrderBy(revision => revision.Revision)
            .Select(revision => new SyncChange(
                revision.Revision,
                revision.EntityKind,
                revision.EntityId,
                revision.Kind,
                revision.EntityVersion,
                revision.AcceptedAtUtc,
                revision.PayloadJson))
            .ToListAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        var nextCursor = changes.Count == 0 ? cursor : changes[^1].ServerRevision;
        return new SyncPullResponse(nextCursor, changes.Where(c =>
            (brandCatalogProtocol >= 1 || c.EntityKind != SyncEntityKind.Brand) &&
            (recommendationProtocol >= 1 || c.EntityKind != SyncEntityKind.OutfitPreference)).ToArray());
    }

    private async Task EnsureAuthorizedDeviceAsync(Guid ownerId, Guid deviceId, CancellationToken cancellationToken)
    {
        if (ownerId == Guid.Empty || deviceId == Guid.Empty || !await db.Devices.AnyAsync(
                device => device.Id == deviceId && device.OwnerId == ownerId && device.RevokedAtUtc == null,
                cancellationToken))
            throw new UnauthorizedAccessException("El dispositivo no está autorizado.");
    }

    private async Task<SyncOperationReceipt> ApplyNewOperationAsync(
        Guid ownerId,
        Guid deviceId,
        SyncOperation operation,
        CancellationToken cancellationToken,
        int recommendationProtocol)
    {
        ValidateOperationIdentity(deviceId, operation);
        if (operation.EntityKind == SyncEntityKind.OutfitPreference)
            return await ApplyOutfitPreferenceAsync(ownerId, deviceId, operation, cancellationToken, recommendationProtocol);
        if (operation.EntityKind == SyncEntityKind.Brand)
            return await ApplyBrandOperationAsync(ownerId, deviceId, operation, cancellationToken);
        if (operation.EntityKind == SyncEntityKind.WearLook)
            throw new OperationRejectedException("invalid_operation");
        if (operation.Kind == SyncOperationKind.SetLaundryAvailability)
            return await ApplyLaundryAvailabilityAsync(ownerId, deviceId, operation, cancellationToken);
        if (operation.Kind == SyncOperationKind.UndoWear)
        {
            if (operation.EntityKind != SyncEntityKind.Wear)
                throw new OperationRejectedException("invalid_operation");
            return await ApplyWearUndoAsync(ownerId, deviceId, operation, cancellationToken);
        }
        await ValidatePayloadAndMediaAsync(ownerId, operation, cancellationToken);

        var state = await db.EntityStates.SingleOrDefaultAsync(candidate =>
            candidate.EntityKind == operation.EntityKind && candidate.EntityId == operation.EntityId, cancellationToken);
        if (state is not null && state.OwnerId != ownerId)
            throw new OperationRejectedException("entity_not_found");

        var hasConflict = state is not null && state.Version != operation.BaseVersion;
        if (hasConflict && recommendationProtocol >= 1 && operation.EntityKind == SyncEntityKind.Garment)
            throw new OperationRejectedException("conflict_lost");
        if (state is not null)
            await ValidateGarmentUpdateAgainstCurrentAsync(ownerId, state, operation, hasConflict, cancellationToken);
        if (hasConflict && state is not null)
        {
            if (!await IsIncomingWinnerAsync(state, operation, cancellationToken))
            {
                db.EntityHistory.Add(new EntityHistoryEntity
                {
                    Id = Guid.NewGuid(),
                    OwnerId = ownerId,
                    EntityKind = operation.EntityKind,
                    EntityId = operation.EntityId,
                    ReplacedVersion = operation.BaseVersion,
                    ServerRevision = state.LastServerRevision,
                    PayloadJson = operation.PayloadJson,
                    RecordedAtUtc = clock.UtcNow
                });
                return RecordRejectedOperation(ownerId, deviceId, operation, "conflict_lost");
            }

        }

        string effectivePayload;
        try
        {
            effectivePayload = operation.EntityKind == SyncEntityKind.Garment
                ? await PreserveLaundryMetadataAsync(ownerId, operation,
                    PreserveStyleAttributes(GarmentStylePayload.PreserveWhenAbsent(operation.PayloadJson, state?.PayloadJson),
                        state?.PayloadJson, recommendationProtocol), state?.PayloadJson, cancellationToken)
                : operation.PayloadJson;
        }
        catch (JsonException)
        {
            throw new OperationRejectedException("invalid_payload");
        }

        if (operation.EntityKind == SyncEntityKind.Garment)
            effectivePayload = await ResolveGarmentBrandAsync(ownerId, effectivePayload, state?.PayloadJson, cancellationToken);

        if (hasConflict && state is not null)
        {
            db.EntityHistory.Add(new EntityHistoryEntity
            {
                Id = Guid.NewGuid(),
                OwnerId = ownerId,
                EntityKind = state.EntityKind,
                EntityId = state.EntityId,
                ReplacedVersion = state.Version,
                ServerRevision = state.LastServerRevision,
                PayloadJson = state.PayloadJson,
                RecordedAtUtc = clock.UtcNow
            });
        }

        var revision = await NextRevisionAsync(cancellationToken);
        var isDeleted = operation.Kind == SyncOperationKind.Delete;
        if (state is null)
        {
            state = new EntityStateEntity
            {
                OwnerId = ownerId,
                EntityKind = operation.EntityKind,
                EntityId = operation.EntityId
            };
            db.EntityStates.Add(state);
        }

        state.Version = state.Version + 1;
        state.IsDeleted = isDeleted;
        state.DeletedAtUtc = isDeleted ? clock.UtcNow : null;
        state.PayloadJson = effectivePayload;
        state.LastServerRevision = revision;
        state.ClientChangedAtUtc = operation.ClientChangedAtUtc;

        var acceptedAt = clock.UtcNow;
        db.SyncOperations.Add(new SyncOperationEntity
        {
            OperationId = operation.OperationId,
            OwnerId = ownerId,
            DeviceId = deviceId,
            EntityKind = operation.EntityKind,
            EntityId = operation.EntityId,
            Kind = operation.Kind,
            BaseVersion = operation.BaseVersion,
            ClientChangedAtUtc = operation.ClientChangedAtUtc,
            PayloadJson = operation.PayloadJson,
            ServerRevision = revision,
            AcceptedAtUtc = acceptedAt,
            Status = SyncApplyStatus.Applied
        });
        db.SyncRevisions.Add(new SyncRevisionEntity
        {
            Revision = revision,
            OwnerId = ownerId,
            OperationId = operation.OperationId,
            EntityKind = operation.EntityKind,
            EntityId = operation.EntityId,
            Kind = operation.Kind,
            EntityVersion = state.Version,
            AcceptedAtUtc = acceptedAt,
            PayloadJson = effectivePayload
        });

        return new SyncOperationReceipt(operation.OperationId, SyncApplyStatus.Applied, revision, null);
    }

    private async Task ValidateGarmentUpdateAgainstCurrentAsync(
        Guid ownerId,
        EntityStateEntity state,
        SyncOperation operation,
        bool hasConflict,
        CancellationToken cancellationToken)
    {
        if (operation.EntityKind != SyncEntityKind.Garment || operation.Kind != SyncOperationKind.Upsert)
            return;

        // Restoring a tombstone is an explicit operation, never a side effect of a
        // newer metadata edit. Keep the existing Restore workflow intact.
        if (state.IsDeleted)
            throw new OperationRejectedException("conflict_lost");

        // Base zero is the existing initial-import contract. Without a prior
        // version it cannot be classified as an unchanged metadata snapshot.
        if (!hasConflict || operation.BaseVersion == 0)
            return;

        var incoming = JsonSerializer.Deserialize<GarmentSnapshot>(operation.PayloadJson, Json)!;
        var current = JsonSerializer.Deserialize<GarmentSnapshot>(state.PayloadJson, Json)!;
        if ((incoming.Photos ?? []).SequenceEqual(current.Photos ?? []))
            return;

        // Only conflicting photo changes need history. Read one accepted payload,
        // scoped to this owner and exact entity/version, not a rejected attempt.
        var basePayload = await db.SyncRevisions.AsNoTracking()
            .Where(revision => revision.OwnerId == ownerId &&
                revision.EntityKind == operation.EntityKind && revision.EntityId == operation.EntityId &&
                revision.EntityVersion == operation.BaseVersion)
            .OrderByDescending(revision => revision.Revision)
            .Select(revision => revision.PayloadJson)
            .FirstOrDefaultAsync(cancellationToken);
        var baseline = basePayload is null ? null : JsonSerializer.Deserialize<GarmentSnapshot>(basePayload, Json);

        // A metadata-only edit carries its old photos unchanged. Reject rather
        // than overwriting remote media. A deliberate new photo keeps normal LWW.
        // Missing accepted history cannot establish that intent safely either.
        if (baseline is null || (incoming.Photos ?? []).SequenceEqual(baseline.Photos ?? []))
            throw new OperationRejectedException("conflict_lost");
    }

    private async Task<bool> IsIncomingWinnerAsync(EntityStateEntity state, SyncOperation operation, CancellationToken cancellationToken)
    {
        var timestampComparison = operation.ClientChangedAtUtc.CompareTo(state.ClientChangedAtUtc);
        if (timestampComparison != 0) return timestampComparison > 0;

        var priorOperationId = await db.SyncRevisions
            .Where(revision => revision.Revision == state.LastServerRevision)
            .Select(revision => revision.OperationId)
            .SingleAsync(cancellationToken);
        return string.CompareOrdinal(operation.OperationId.ToString("N"), priorOperationId.ToString("N")) > 0;
    }

    private async Task<long> NextRevisionAsync(CancellationToken cancellationToken)
    {
        var latest = await db.SyncRevisions
            .OrderByDescending(revision => revision.Revision)
            .Select(revision => (long?)revision.Revision)
            .FirstOrDefaultAsync(cancellationToken);
        return (latest ?? 0) + 1;
    }

    private SyncOperationReceipt RecordRejectedOperation(Guid ownerId, Guid deviceId, SyncOperation operation, string code)
    {
        db.SyncOperations.Add(new SyncOperationEntity
        {
            OperationId = operation.OperationId,
            OwnerId = ownerId,
            DeviceId = deviceId,
            EntityKind = operation.EntityKind,
            EntityId = operation.EntityId,
            Kind = operation.Kind,
            BaseVersion = operation.BaseVersion,
            ClientChangedAtUtc = operation.ClientChangedAtUtc,
            PayloadJson = operation.PayloadJson,
            AcceptedAtUtc = clock.UtcNow,
            Status = SyncApplyStatus.Rejected,
            Detail = code
        });
        return new SyncOperationReceipt(operation.OperationId, SyncApplyStatus.Rejected, 0, code);
    }

    private static void ValidateOperationIdentity(Guid deviceId, SyncOperation operation)
    {
        if (operation.OperationId == Guid.Empty || operation.DeviceId != deviceId || string.IsNullOrWhiteSpace(operation.EntityId) || operation.BaseVersion < 0 ||
            !Enum.IsDefined(operation.EntityKind) || !Enum.IsDefined(operation.Kind))
            throw new OperationRejectedException("invalid_operation");
    }

    private async Task ValidatePayloadAndMediaAsync(Guid ownerId, SyncOperation operation, CancellationToken cancellationToken)
    {
        try
        {
            switch (operation.EntityKind)
            {
                case SyncEntityKind.Garment:
                    GarmentStylePayload.Validate(operation.PayloadJson);
                    var garment = JsonSerializer.Deserialize<GarmentSnapshot>(operation.PayloadJson, Json);
                    if (garment is null || !string.Equals(garment.Id, operation.EntityId, StringComparison.Ordinal))
                        throw new OperationRejectedException("invalid_payload");
                    GarmentSyncValidation.ValidateGarment(garment, _calendar.Today(clock.UtcNow).Year);
                    foreach (var photo in garment.Photos ?? [])
                    {
                        if (string.IsNullOrWhiteSpace(photo.Sha256) || !await blobs.ExistsAsync(ownerId, photo.Sha256, cancellationToken))
                            throw new OperationRejectedException("media_not_found");
                        if (!string.IsNullOrWhiteSpace(photo.SourceSha256) &&
                            !await blobs.ExistsAsync(ownerId, photo.SourceSha256, cancellationToken))
                            throw new OperationRejectedException("media_not_found");
                    }
                    break;
                case SyncEntityKind.Outfit:
                    var outfit = JsonSerializer.Deserialize<OutfitSnapshot>(operation.PayloadJson, Json);
                    if (outfit is null || !string.Equals(outfit.Id, operation.EntityId, StringComparison.Ordinal))
                        throw new OperationRejectedException("invalid_payload");
                    break;
                case SyncEntityKind.Favorite:
                    var favorite = JsonSerializer.Deserialize<FavoriteSnapshot>(operation.PayloadJson, Json);
                    if (favorite is null || !string.Equals(favorite.ItemId, operation.EntityId, StringComparison.Ordinal))
                        throw new OperationRejectedException("invalid_payload");
                    break;
                case SyncEntityKind.Wear:
                    var wear = JsonSerializer.Deserialize<WearSnapshot>(operation.PayloadJson, Json);
                    if (wear is null)
                        throw new OperationRejectedException("invalid_payload");
                    GarmentSyncValidation.ValidateWearIdentity(operation, wear);
                    var owned = await db.EntityStates.SingleOrDefaultAsync(e => e.EntityKind == SyncEntityKind.Garment && e.EntityId == wear.ItemId && e.OwnerId == ownerId, cancellationToken);
                    if (owned is null) throw new OperationRejectedException("entity_not_found");
                    if (wear.Date > _calendar.Today(clock.UtcNow)) throw new OperationRejectedException("invalid_payload");
                    var ownedGarment = JsonSerializer.Deserialize<GarmentSnapshot>(owned.PayloadJson, Json);
                    if (operation.Kind != SyncOperationKind.Delete && (owned.IsDeleted || ownedGarment is null || ownedGarment.Availability != Wardrobe.Domain.Availability.Available))
                        throw new OperationRejectedException("invalid_payload");
                    break;
                default:
                    throw new OperationRejectedException("invalid_operation");
            }
        }
        catch (JsonException)
        {
            throw new OperationRejectedException("invalid_payload");
        }
        catch (ArgumentException)
        {
            throw new OperationRejectedException("invalid_payload");
        }
    }

    private sealed class OperationRejectedException(string code) : Exception
    {
        public string Code { get; } = code;
    }
}

internal static class SyncOperationEntityExtensions
{
    public static SyncOperationReceipt ToReceipt(this SyncOperationEntity operation) =>
        new(operation.OperationId, operation.Status, operation.ServerRevision, operation.Detail,
            operation.BrandResolutionJson is null ? null : JsonSerializer.Deserialize<BrandSelectionSnapshot>(operation.BrandResolutionJson, JsonSerializerOptions.Web));
}
