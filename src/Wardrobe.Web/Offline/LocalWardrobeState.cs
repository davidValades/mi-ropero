using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;

namespace Wardrobe.Web.Offline;

public sealed partial record LocalWardrobeState(
    long Cursor,
    Guid? DeviceId,
    bool IsOfflineEligible,
    IReadOnlyDictionary<string, GarmentSnapshot> Garments,
    IReadOnlyDictionary<string, OutfitSnapshot> Outfits,
    IReadOnlySet<string> FavoriteItemIds,
    IReadOnlyList<WearSnapshot> WearHistory,
    IReadOnlyList<SyncOperation> Outbox)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public IReadOnlyDictionary<Guid, string> PendingBasePayloads { get; init; } = new Dictionary<Guid, string>();
    public IReadOnlyDictionary<string, long> WearVersions { get; init; } = new Dictionary<string, long>(StringComparer.Ordinal);
    public IReadOnlyList<LocalChangeReview> ChangeReviews { get; init; } = [];
    public IReadOnlyList<WearLookSnapshot> WearLooks { get; init; } = [];
    public IReadOnlyDictionary<Guid, long> WearLookVersions { get; init; } = new Dictionary<Guid, long>();
    public IReadOnlyDictionary<string, WearSourceProvenance> WearSources { get; init; } = new Dictionary<string, WearSourceProvenance>(StringComparer.Ordinal);
    public IReadOnlyDictionary<Guid, WearLookProjection> WearLookProjections { get; init; } = new Dictionary<Guid, WearLookProjection>();
    // Planning evidence only; never grants authority to undo a wear source.
    public IReadOnlyDictionary<Guid, LaundryHold> PendingUndoLaundry { get; init; } = new Dictionary<Guid, LaundryHold>();

    public static LocalWardrobeState Empty => new(
        0,
        null,
        false,
        new Dictionary<string, GarmentSnapshot>(StringComparer.Ordinal),
        new Dictionary<string, OutfitSnapshot>(StringComparer.Ordinal),
        new HashSet<string>(StringComparer.Ordinal),
        [],
        []);

    public LocalWardrobeState Normalize()
    {
        if (Cursor < 0)
            throw new ArgumentOutOfRangeException(nameof(Cursor), "El cursor local no puede ser negativo.");

        ArgumentNullException.ThrowIfNull(Garments);
        ArgumentNullException.ThrowIfNull(Outfits);
        ArgumentNullException.ThrowIfNull(FavoriteItemIds);
        ArgumentNullException.ThrowIfNull(WearHistory);
        ArgumentNullException.ThrowIfNull(Outbox);

        var garments = new Dictionary<string, GarmentSnapshot>(StringComparer.Ordinal);
        foreach (var pair in Garments)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || pair.Value is null || !string.Equals(pair.Key, pair.Value.Id, StringComparison.Ordinal))
                throw new ArgumentException("La instantánea de prenda local no es válida.", nameof(Garments));
            EnsureRelativePhotoPaths(pair.Value.Photos);
            garments.Add(pair.Key, pair.Value);
        }

        var outfits = new Dictionary<string, OutfitSnapshot>(StringComparer.Ordinal);
        foreach (var pair in Outfits)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || pair.Value is null || !string.Equals(pair.Key, pair.Value.Id, StringComparison.Ordinal))
                throw new ArgumentException("La instantánea de outfit local no es válida.", nameof(Outfits));
            outfits.Add(pair.Key, pair.Value);
        }

        var favorites = new HashSet<string>(FavoriteItemIds.Where(id => !string.IsNullOrWhiteSpace(id)), StringComparer.Ordinal);
        var outbox = new List<SyncOperation>();
        var operationIds = new HashSet<Guid>();
        foreach (var operation in Outbox.OrderBy(o => o.ClientChangedAtUtc))
        {
            ValidateOperation(operation);
            if (operationIds.Add(operation.OperationId))
                outbox.Add(operation);
        }

        var wearVersions = new Dictionary<string, long>(WearVersions ?? new Dictionary<string, long>(), StringComparer.Ordinal);
        foreach (var entry in WearHistory)
        {
            var id = $"{entry.ItemId}|{entry.Date:yyyy-MM-dd}";
            wearVersions[id] = Math.Max(wearVersions.GetValueOrDefault(id), entry.Version);
        }
        var lookVersions = new Dictionary<Guid, long>(WearLookVersions ?? new Dictionary<Guid, long>());
        foreach (var look in WearLooks ?? [])
            lookVersions[look.Id] = Math.Max(lookVersions.GetValueOrDefault(look.Id), look.Version);
        var normalized = this with
        {
            Garments = garments,
            Brands = new Dictionary<Guid, BrandSnapshot>(Brands ?? new Dictionary<Guid, BrandSnapshot>()),
            OutfitPreferences = new System.Collections.ObjectModel.ReadOnlyDictionary<string, OutfitPreferenceSnapshot>(CopyPreferences(OutfitPreferences)),
            CanonicalOutfitPreferences = new System.Collections.ObjectModel.ReadOnlyDictionary<string, OutfitPreferenceSnapshot>(CopyPreferences(CanonicalOutfitPreferences)),
            Outfits = outfits,
            FavoriteItemIds = favorites,
            WearHistory = WearHistory.ToArray(),
            WearVersions = wearVersions,
            WearLooks = (WearLooks ?? []).ToArray(),
            WearLookVersions = lookVersions,
            WearSources = new Dictionary<string, WearSourceProvenance>(WearSources ?? new Dictionary<string, WearSourceProvenance>(), StringComparer.Ordinal),
            WearLookProjections = new Dictionary<Guid, WearLookProjection>(WearLookProjections ?? new Dictionary<Guid, WearLookProjection>()),
            PendingUndoLaundry = (PendingUndoLaundry ?? new Dictionary<Guid, LaundryHold>())
                .Where(p => outbox.Any(o => o.OperationId == p.Key && o.Kind == SyncOperationKind.UndoWear)).ToDictionary(p => p.Key, p => p.Value),
            PendingBasePayloads = new Dictionary<Guid, string>(PendingBasePayloads ?? new Dictionary<Guid, string>()),
            ChangeReviews = (ChangeReviews ?? []).DistinctBy(r => r.OperationId).ToArray(),
            Outbox = outbox.OrderBy(operation => operation.ClientChangedAtUtc)
                .ThenBy(operation => operation.OperationId.ToString("N"), StringComparer.Ordinal).ToArray()
        };
        return normalized.ProjectWearLooks(normalized, [], new(normalized.Cursor, []));
    }

    public static LocalWardrobeState ApplyRemote(
        LocalWardrobeState current,
        IReadOnlyList<SyncOperationReceipt> receipts,
        SyncPullResponse pull,
        bool authoritativeFullPull = false)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(receipts);
        ArgumentNullException.ThrowIfNull(pull);

        var normalized = current.Normalize();
        LaundryReceiptValidation.EnsureCompleteGroups(normalized.Outbox, receipts);
        if (pull.Cursor < 0)
            throw new ArgumentOutOfRangeException(nameof(pull), "El cursor recibido no es válido.");

        var garments = new Dictionary<string, GarmentSnapshot>(normalized.Garments, StringComparer.Ordinal);
        var outfits = new Dictionary<string, OutfitSnapshot>(normalized.Outfits, StringComparer.Ordinal);
        var favorites = new HashSet<string>(normalized.FavoriteItemIds, StringComparer.Ordinal);
        var wear = normalized.WearHistory.ToList();
        var wearVersions = new Dictionary<string, long>(normalized.WearVersions, StringComparer.Ordinal);
        var sources = UpdateWearSources(normalized, receipts, pull);
        var undoLaundry = new Dictionary<Guid, LaundryHold>(normalized.PendingUndoLaundry);
        var latestRemote = pull.Changes.GroupBy(c => (c.EntityKind, c.EntityId))
            .ToDictionary(g => g.Key, g => g.OrderBy(c => c.ServerRevision).Last());
        // CAS can read a state advanced by another sync after this response was fetched.
        // A complete but older response cannot establish absence at that newer cursor.
        var absenceEvidenceIsCurrent = authoritativeFullPull && pull.Cursor >= normalized.Cursor;

        foreach (var change in pull.Changes.Where(change => change.ServerRevision > normalized.Cursor).OrderBy(change => change.ServerRevision))
            ApplyChange(change, garments, outfits, favorites, wear, wearVersions);

        var acknowledged = receipts
            .Where(receipt => receipt.Status is SyncApplyStatus.Applied or SyncApplyStatus.AlreadyApplied or SyncApplyStatus.Rejected)
            .Select(receipt => receipt.OperationId)
            .ToHashSet();

        var pending = normalized.Outbox.Where(operation => !acknowledged.Contains(operation.OperationId)).ToList();
        var reviews = normalized.ChangeReviews.ToDictionary(r => r.OperationId);
        foreach (var receipt in receipts.Where(r => r.Status == SyncApplyStatus.Rejected))
        {
            var operation = normalized.Outbox.FirstOrDefault(o => o.OperationId == receipt.OperationId);
            if (operation is null) continue;
            reviews[operation.OperationId] = new(operation.OperationId, operation, receipt.Detail ?? "rejected",
                normalized.PendingBasePayloads.GetValueOrDefault(operation.OperationId), null, 0);
        }
        // A rejected predecessor invalidates every conditional descendant, including
        // edits queued in another tab while this push was in flight.
        var invalidPreferences = reviews.Values.Where(r => r.Attempted.EntityKind == SyncEntityKind.OutfitPreference)
            .Select(r => r.OperationId).ToHashSet();
        bool removedPreference;
        do
        {
            removedPreference = false;
            foreach (var op in pending.Where(o => o.EntityKind == SyncEntityKind.OutfitPreference).ToArray())
            {
                var value = JsonSerializer.Deserialize<OutfitPreferenceSnapshot>(op.PayloadJson, Json)!;
                if (value.PreviousPreferenceOperationId is not { } predecessor || !invalidPreferences.Contains(predecessor)) continue;
                pending.Remove(op); invalidPreferences.Add(op.OperationId); removedPreference = true;
                reviews[op.OperationId] = new(op.OperationId, op, "preference_dependency_changed", null, null, 0);
            }
        } while (removedPreference);
        foreach (var review in reviews.Values.ToArray())
        {
            if (review.Attempted.Kind == SyncOperationKind.WearWithLaundry)
            {
                var rejectedWear = WearOperationPayload.Read(review.Attempted.Kind, review.Attempted.EntityId,
                    review.Attempted.PayloadJson, review.Attempted.BaseVersion);
                if (garments.TryGetValue(rejectedWear.ItemId, out var held) && held.Laundry?.SourceWearOperationId == review.OperationId &&
                    latestRemote.TryGetValue((SyncEntityKind.Garment, rejectedWear.ItemId), out var garmentRemote) &&
                    garmentRemote.EntityVersion >= held.Version)
                    ApplyChange(garmentRemote, garments, outfits, favorites, wear, wearVersions);
            }
            if (review.Attempted.Kind == SyncOperationKind.UndoWear)
            {
                var undo = JsonSerializer.Deserialize<WearUndoSnapshot>(review.Attempted.PayloadJson, Json)!;
                if (garments.TryGetValue(undo.ItemId, out var item) && item.Laundry is null &&
                    latestRemote.TryGetValue((SyncEntityKind.Garment, undo.ItemId), out var remoteGarment) &&
                    remoteGarment.EntityVersion >= item.Version)
                    ApplyChange(remoteGarment, garments, outfits, favorites, wear, wearVersions);
            }
            if (!latestRemote.TryGetValue((review.Attempted.EntityKind, review.Attempted.EntityId), out var remote))
            {
                if (absenceEvidenceIsCurrent && review.Attempted.EntityKind != SyncEntityKind.Garment)
                {
                    reviews[review.OperationId] = review with { RemoteAbsenceConfirmed = true, RemotePayloadJson = null, RemoteVersion = 0 };
                    if (review.Attempted.EntityKind == SyncEntityKind.Wear && wearVersions.GetValueOrDefault(review.Attempted.EntityId) <= review.Attempted.BaseVersion)
                    {
                        var attemptedWear = WearOperationPayload.Read(review.Attempted.Kind, review.Attempted.EntityId, review.Attempted.PayloadJson, review.Attempted.BaseVersion);
                        for (var index = wear.Count - 1; index >= 0; index--)
                            if (wear[index].ItemId == attemptedWear.ItemId && wear[index].Date == attemptedWear.Date) wear.RemoveAt(index);
                        wearVersions[review.Attempted.EntityId] = 0;
                    }
                    else if (review.Attempted.EntityKind == SyncEntityKind.Outfit && (outfits.GetValueOrDefault(review.Attempted.EntityId)?.Version ?? 0) <= review.Attempted.BaseVersion)
                        outfits.Remove(review.Attempted.EntityId);
                    else if (review.Attempted.EntityKind == SyncEntityKind.Favorite) favorites.Remove(review.Attempted.EntityId);
                }
                continue;
            }
            // Unlike Garment/Wear/Outfit, Favorite has no locally retained version.
            // Do not restore it from a response older than this CAS snapshot. An
            // unknown review will request fresh full evidence on the next sync.
            if (remote.EntityKind == SyncEntityKind.Favorite && pull.Cursor < normalized.Cursor) continue;
            if (remote.EntityVersion < review.RemoteVersion) continue;
            reviews[review.OperationId] = review with { RemotePayloadJson = ReviewPayload(remote), RemoteVersion = remote.EntityVersion, RemoteAbsenceConfirmed = false };
            // A full pull may include this entity below Cursor: use it to undo a rejected projection,
            // but never replace a later accepted version. Pending edits are reapplied below.
            var version = remote.EntityKind switch
            {
                SyncEntityKind.Garment => garments.GetValueOrDefault(remote.EntityId)?.Version ?? 0,
                SyncEntityKind.Outfit => outfits.GetValueOrDefault(remote.EntityId)?.Version ?? 0,
                SyncEntityKind.Wear => wearVersions.GetValueOrDefault(remote.EntityId),
                _ => 0
            };
            if (remote.EntityVersion >= version) ApplyChange(remote, garments, outfits, favorites, wear, wearVersions);
        }
        foreach (var operation in pending.ToArray())
        {
            if (operation.Kind == SyncOperationKind.WearWithLaundry)
            {
                if (sources.TryGetValue(operation.EntityId, out var originalSource))
                {
                    if (!originalSource.IsCurrent || originalSource.OperationId != operation.OperationId ||
                        originalSource.DeviceId != operation.DeviceId)
                        continue; // A newer same-day source does not authorize replaying the old operation's hold.
                }
                else if (JsonSerializer.Deserialize<WearWithLaundrySnapshot>(operation.PayloadJson, Json)!.Look is not null)
                    continue; // Only legacy lookless envelopes may project without persisted source provenance.
            }
            if (operation.Kind == SyncOperationKind.UndoWear)
            {
                var undo = JsonSerializer.Deserialize<WearUndoSnapshot>(operation.PayloadJson, Json)!;
                if (!sources.TryGetValue(operation.EntityId, out var source) || !source.IsCurrent ||
                    source.DeviceId != operation.DeviceId || source.OperationId != undo.OriginalOperationId ||
                    !MatchesWearSourceVersion(normalized with { WearSources = sources, WearVersions = wearVersions }, operation.EntityId, source))
                    continue; // The server can validate the real source; item/date alone cannot authorize a local delete.
                sources[operation.EntityId] = source with { IsUndone = true };
                if (garments.TryGetValue(undo.ItemId, out var held) && held.Availability == Availability.Laundry &&
                    held.Laundry is { } hold && hold.SourceWearOperationId == undo.OriginalOperationId)
                    undoLaundry[operation.OperationId] = hold;
            }
            if (operation.EntityKind == SyncEntityKind.Garment && operation.Kind == SyncOperationKind.Upsert &&
                latestRemote.TryGetValue((operation.EntityKind, operation.EntityId), out var remote) &&
                garments.TryGetValue(operation.EntityId, out var authoritative) && remote.EntityVersion >= authoritative.Version)
            {
                var attempted = JsonSerializer.Deserialize<GarmentSnapshot>(operation.PayloadJson, Json)!;
                authoritative = JsonSerializer.Deserialize<GarmentSnapshot>(ReviewPayload(remote), Json)!;
                garments[operation.EntityId] = authoritative;
                if (authoritative.IsDeleted || !authoritative.Photos.SequenceEqual(attempted.Photos))
                {
                    reviews[operation.OperationId] = new(operation.OperationId, operation, "remote_changed",
                        normalized.PendingBasePayloads.GetValueOrDefault(operation.OperationId),
                        JsonSerializer.Serialize(authoritative, Json), authoritative.Version);
                    pending.Remove(operation); // metadata cannot replace remote media or restore a deleted item
                    continue;
                }
            }
            var version = operation.EntityKind switch
            {
                SyncEntityKind.Garment => garments.GetValueOrDefault(operation.EntityId)?.Version ?? operation.BaseVersion,
                SyncEntityKind.Outfit => outfits.GetValueOrDefault(operation.EntityId)?.Version ?? operation.BaseVersion,
                SyncEntityKind.Wear => wearVersions.GetValueOrDefault(operation.EntityId, operation.BaseVersion),
                _ => operation.BaseVersion
            };
            ApplyChange(new(0, operation.EntityKind, operation.EntityId, operation.Kind, version,
                operation.ClientChangedAtUtc, operation.PayloadJson), garments, outfits, favorites, wear, wearVersions, operation.OperationId);
        }

        return new LocalWardrobeState(
            Math.Max(normalized.Cursor, pull.Cursor),
            normalized.DeviceId,
            normalized.IsOfflineEligible,
            garments,
            outfits,
            favorites,
            wear,
            pending)
        {
            RecommendationProtocol = normalized.RecommendationProtocol,
            SuperLikeProtocol = normalized.SuperLikeProtocol,
            SuperLikeCatalogInitialized = normalized.SuperLikeCatalogInitialized,
            RecommendationCapabilityDeviceId = normalized.RecommendationCapabilityDeviceId,
            WearVersions = wearVersions,
            WearLooks = normalized.WearLooks,
            WearLookVersions = normalized.WearLookVersions,
            WearSources = sources,
            WearLookProjections = normalized.WearLookProjections,
            PendingUndoLaundry = undoLaundry,
            ChangeReviews = reviews.Values.OrderBy(r => r.Attempted.ClientChangedAtUtc).ToArray(),
            PendingBasePayloads = normalized.PendingBasePayloads.Where(p => pending.Any(o => o.OperationId == p.Key)).ToDictionary(p => p.Key, p => p.Value)
        }.ProjectWearLooks(normalized, receipts, pull).ProjectBrands(normalized, receipts, pull).ProjectOutfitPreferences(normalized, receipts, pull).Normalize();
    }

    private static string ReviewPayload(SyncChange change)
    {
        var deleted = change.Kind == SyncOperationKind.Delete;
        return change.EntityKind switch
        {
            SyncEntityKind.Garment => JsonSerializer.Serialize(JsonSerializer.Deserialize<GarmentSnapshot>(change.PayloadJson, Json)! with
                { Version = change.EntityVersion, IsDeleted = deleted, DeletedAtUtc = deleted ? change.AcceptedAtUtc : null }, Json),
            SyncEntityKind.Wear => JsonSerializer.Serialize(WearOperationPayload.Read(change.Kind, change.EntityId, change.PayloadJson, change.EntityVersion), Json),
            SyncEntityKind.Outfit => JsonSerializer.Serialize(JsonSerializer.Deserialize<OutfitSnapshot>(change.PayloadJson, Json)! with
                { Version = change.EntityVersion, IsDeleted = deleted }, Json),
            _ => change.PayloadJson
        };
    }

    private static void ApplyChange(
        SyncChange change,
        IDictionary<string, GarmentSnapshot> garments,
        IDictionary<string, OutfitSnapshot> outfits,
        ISet<string> favorites,
        IList<WearSnapshot> wear,
        IDictionary<string, long> wearVersions,
        Guid projectionOperationId = default)
    {
        switch (change.EntityKind)
        {
            case SyncEntityKind.OutfitPreference:
                break; // Merged with version guards and pending reactions by ProjectOutfitPreferences.
            case SyncEntityKind.Brand:
                break; // Owner-scoped brand catalog is projected with version guards by ProjectBrands.
            case SyncEntityKind.WearLook:
                break; // Companion revisions are merged by ProjectWearLooks, with independent version guards.
            case SyncEntityKind.Garment:
            {
                if (change.Kind == SyncOperationKind.SetLaundryAvailability)
                {
                    var release = JsonSerializer.Deserialize<SetLaundryAvailabilitySnapshot>(change.PayloadJson, Json)
                        ?? throw new InvalidDataException("Falta el cambio de lavado.");
                    if (release.ItemId != change.EntityId) throw new InvalidDataException("El cambio de lavado no coincide con su prenda.");
                    if (garments.TryGetValue(release.ItemId, out var held) && !held.IsDeleted && held.Laundry?.Id == release.ExpectedHoldId)
                        garments[release.ItemId] = held with { Availability = release.Availability, Laundry = null };
                    break;
                }
                var garment = JsonSerializer.Deserialize<GarmentSnapshot>(change.PayloadJson, Json)
                    ?? throw new InvalidDataException("La prenda sincronizada no es válida.");
                if (!string.Equals(garment.Id, change.EntityId, StringComparison.Ordinal))
                    throw new InvalidDataException("La prenda sincronizada no coincide con su identificador.");
                if (projectionOperationId != Guid.Empty && garments.TryGetValue(garment.Id, out var heldGarment) && heldGarment.Laundry is not null)
                    garment = garment with { Laundry = heldGarment.Laundry, Availability = heldGarment.Availability };
                var deleted = change.Kind == SyncOperationKind.Delete;
                var updated = garment with
                {
                    Version = change.EntityVersion,
                    IsDeleted = deleted,
                    DeletedAtUtc = deleted ? change.AcceptedAtUtc : null
                };
                EnsureRelativePhotoPaths(updated.Photos);
                garments[updated.Id] = updated;
                break;
            }
            case SyncEntityKind.Outfit:
            {
                var outfit = JsonSerializer.Deserialize<OutfitSnapshot>(change.PayloadJson, Json)
                    ?? throw new InvalidDataException("El outfit sincronizado no es válido.");
                if (!string.Equals(outfit.Id, change.EntityId, StringComparison.Ordinal))
                    throw new InvalidDataException("El outfit sincronizado no coincide con su identificador.");
                outfits[outfit.Id] = outfit with { Version = change.EntityVersion, IsDeleted = change.Kind == SyncOperationKind.Delete };
                break;
            }
            case SyncEntityKind.Favorite:
            {
                var favorite = JsonSerializer.Deserialize<FavoriteSnapshot>(change.PayloadJson, Json)
                    ?? throw new InvalidDataException("El favorito sincronizado no es válido.");
                if (!string.Equals(favorite.ItemId, change.EntityId, StringComparison.Ordinal))
                    throw new InvalidDataException("El favorito sincronizado no coincide con su identificador.");
                if (change.Kind == SyncOperationKind.Delete || !favorite.IsFavorite)
                    favorites.Remove(favorite.ItemId);
                else
                    favorites.Add(favorite.ItemId);
                break;
            }
            case SyncEntityKind.Wear:
            {
                var entry = WearOperationPayload.Read(change.Kind, change.EntityId, change.PayloadJson, change.EntityVersion);
                if (change.Kind == SyncOperationKind.WearWithLaundry && garments.TryGetValue(entry.ItemId, out var target) && !target.IsDeleted)
                {
                    var group = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(change.PayloadJson, Json)!;
                    // This branch is only an optimistic outbox projection. Server revisions remain ordinary Upserts.
                    var source = group.GroupOperationIds.Contains(projectionOperationId) ? projectionOperationId : Guid.Empty;
                    if (group.HasTimedLaundryHold && source != Guid.Empty && (target.Laundry?.Id == source ||
                        LaundryPolicy.EffectiveAvailability(target.Availability, target.Laundry, group.StartedAtUtc) == Availability.Available))
                        garments[entry.ItemId] = target with { Availability = Availability.Laundry,
                            Laundry = new(source, source, group.StartedAtUtc, group.AvailableAtUtc) };
                }
                if (change.Kind == SyncOperationKind.UndoWear && garments.TryGetValue(entry.ItemId, out var undoTarget) &&
                    !undoTarget.IsDeleted && undoTarget.Availability == Availability.Laundry)
                {
                    var undo = JsonSerializer.Deserialize<WearUndoSnapshot>(change.PayloadJson, Json)!;
                    if (undoTarget.Laundry?.SourceWearOperationId == undo.OriginalOperationId)
                        garments[entry.ItemId] = undoTarget with { Availability = Availability.Available, Laundry = null };
                }
                wearVersions[change.EntityId] = change.EntityVersion;
                for (var index = wear.Count - 1; index >= 0; index--)
                {
                    var existing = wear[index];
                    if (existing.ItemId == entry.ItemId && existing.Date == entry.Date)
                        wear.RemoveAt(index);
                }
                if (change.Kind != SyncOperationKind.Delete && !entry.IsDeleted)
                    wear.Add(entry with { Version = change.EntityVersion });
                break;
            }
            default:
                throw new InvalidDataException("El tipo de cambio sincronizado no es válido.");
        }
    }

    private static void ValidateOperation(SyncOperation operation)
    {
        if (operation?.EntityKind == SyncEntityKind.WearLook)
            throw new ArgumentException("El historial de looks solo cambia mediante su grupo de uso.", nameof(operation));
        if (operation is null || operation.OperationId == Guid.Empty || operation.DeviceId == Guid.Empty ||
            string.IsNullOrWhiteSpace(operation.EntityId) || operation.BaseVersion < 0 || string.IsNullOrWhiteSpace(operation.PayloadJson))
            throw new ArgumentException("La operación local no es válida.", nameof(operation));

        if (operation.Kind == SyncOperationKind.UndoWear)
        {
            if (operation.EntityKind != SyncEntityKind.Wear) throw new ArgumentException("Solo puede deshacerse un uso.", nameof(operation));
            WearOperationPayload.Read(operation.Kind, operation.EntityId, operation.PayloadJson, operation.BaseVersion);
        }

        if (operation.EntityKind != SyncEntityKind.Garment)
            return;

        if (operation.Kind == SyncOperationKind.SetLaundryAvailability)
        {
            var release = JsonSerializer.Deserialize<SetLaundryAvailabilitySnapshot>(operation.PayloadJson, Json);
            if (release is null || release.ItemId != operation.EntityId || !Enum.IsDefined(release.Availability))
                throw new ArgumentException("El cambio de lavado no es válido.", nameof(operation));
            return;
        }

        var garment = JsonSerializer.Deserialize<GarmentSnapshot>(operation.PayloadJson, Json)
            ?? throw new ArgumentException("La operación de prenda local no es válida.", nameof(operation));
        if (!string.Equals(garment.Id, operation.EntityId, StringComparison.Ordinal))
            throw new ArgumentException("La operación de prenda no coincide con su identificador.", nameof(operation));
        EnsureRelativePhotoPaths(garment.Photos);
    }

    private static void EnsureRelativePhotoPaths(IReadOnlyList<PhotoSnapshot> photos)
    {
        ArgumentNullException.ThrowIfNull(photos);
        foreach (var photo in photos)
        {
            if (photo is null || IsAbsolutePath(photo.RelativePath) || IsAbsolutePath(photo.SourceRelativePath))
                throw new ArgumentException("La PWA no admite rutas locales absolutas de fotografías.", nameof(photos));
        }
    }

    private static bool IsAbsolutePath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        return Path.IsPathRooted(value) ||
               (value.Length >= 3 && char.IsLetter(value[0]) && value[1] == ':' && (value[2] == '\\' || value[2] == '/')) ||
               Uri.TryCreate(value, UriKind.Absolute, out _);
    }
}
