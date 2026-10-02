using System.Text.Json;
using Wardrobe.Contracts;

namespace Wardrobe.Web.Offline;

public sealed record LocalWardrobeState(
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
        foreach (var operation in Outbox)
        {
            ValidateOperation(operation);
            if (operationIds.Add(operation.OperationId))
                outbox.Add(operation);
        }

        return this with
        {
            Garments = garments,
            Outfits = outfits,
            FavoriteItemIds = favorites,
            WearHistory = WearHistory.ToArray(),
            Outbox = outbox.OrderBy(operation => operation.ClientChangedAtUtc)
                .ThenBy(operation => operation.OperationId.ToString("N"), StringComparer.Ordinal).ToArray()
        };
    }

    public static LocalWardrobeState ApplyRemote(
        LocalWardrobeState current,
        IReadOnlyList<SyncOperationReceipt> receipts,
        SyncPullResponse pull)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(receipts);
        ArgumentNullException.ThrowIfNull(pull);

        var normalized = current.Normalize();
        if (pull.Cursor < 0)
            throw new ArgumentOutOfRangeException(nameof(pull), "El cursor recibido no es válido.");

        var garments = new Dictionary<string, GarmentSnapshot>(normalized.Garments, StringComparer.Ordinal);
        var outfits = new Dictionary<string, OutfitSnapshot>(normalized.Outfits, StringComparer.Ordinal);
        var favorites = new HashSet<string>(normalized.FavoriteItemIds, StringComparer.Ordinal);
        var wear = normalized.WearHistory.ToList();

        foreach (var change in pull.Changes.Where(change => change.ServerRevision > normalized.Cursor).OrderBy(change => change.ServerRevision))
            ApplyChange(change, garments, outfits, favorites, wear);

        var acknowledged = receipts
            .Where(receipt => receipt.Status is SyncApplyStatus.Applied or SyncApplyStatus.AlreadyApplied)
            .Select(receipt => receipt.OperationId)
            .ToHashSet();

        var pending = normalized.Outbox.Where(operation => !acknowledged.Contains(operation.OperationId)).ToArray();
        foreach (var operation in pending.Where(operation => operation.EntityKind == SyncEntityKind.Outfit && operation.Kind == SyncOperationKind.Upsert))
        {
            var outfit = JsonSerializer.Deserialize<OutfitSnapshot>(operation.PayloadJson, Json)
                ?? throw new InvalidDataException("El outfit pendiente no es válido.");
            if (!string.Equals(outfit.Id, operation.EntityId, StringComparison.Ordinal))
                throw new InvalidDataException("El outfit pendiente no coincide con su identificador.");
            var serverVersion = outfits.GetValueOrDefault(outfit.Id)?.Version ?? outfit.Version;
            outfits[outfit.Id] = outfit with { Version = serverVersion };
        }

        return new LocalWardrobeState(
            Math.Max(normalized.Cursor, pull.Cursor),
            normalized.DeviceId,
            normalized.IsOfflineEligible,
            garments,
            outfits,
            favorites,
            wear,
            pending).Normalize();
    }

    private static void ApplyChange(
        SyncChange change,
        IDictionary<string, GarmentSnapshot> garments,
        IDictionary<string, OutfitSnapshot> outfits,
        ISet<string> favorites,
        IList<WearSnapshot> wear)
    {
        switch (change.EntityKind)
        {
            case SyncEntityKind.Garment:
            {
                var garment = JsonSerializer.Deserialize<GarmentSnapshot>(change.PayloadJson, Json)
                    ?? throw new InvalidDataException("La prenda sincronizada no es válida.");
                if (!string.Equals(garment.Id, change.EntityId, StringComparison.Ordinal))
                    throw new InvalidDataException("La prenda sincronizada no coincide con su identificador.");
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
                var entry = JsonSerializer.Deserialize<WearSnapshot>(change.PayloadJson, Json)
                    ?? throw new InvalidDataException("El uso sincronizado no es válido.");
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
        if (operation is null || operation.OperationId == Guid.Empty || operation.DeviceId == Guid.Empty ||
            string.IsNullOrWhiteSpace(operation.EntityId) || operation.BaseVersion < 0 || string.IsNullOrWhiteSpace(operation.PayloadJson))
            throw new ArgumentException("La operación local no es válida.", nameof(operation));

        if (operation.EntityKind != SyncEntityKind.Garment)
            return;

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
