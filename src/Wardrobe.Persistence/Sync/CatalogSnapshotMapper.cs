using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;

namespace Wardrobe.Persistence.Sync;

public static class CatalogSnapshotMapper
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static GarmentSnapshot ToGarment(
        ClothingItem item,
        bool isDeleted,
        DateTimeOffset? deletedAtUtc,
        long version,
        bool includePhotos = true)
    {
        ArgumentNullException.ThrowIfNull(item);

        var photos = includePhotos
            ? item.Photos
                .OrderBy(photo => photo.RelativePath, StringComparer.Ordinal)
                .Select(photo => new PhotoSnapshot(
                    NormalizeRelativePath(photo.RelativePath),
                    photo.Role,
                    photo.SourceFileName,
                    NormalizeRelativePath(photo.SourceRelativePath),
                    null,
                    null,
                    null))
                .ToArray()
            : [];

        return new GarmentSnapshot(
            item.Id,
            item.Category,
            item.Subcategory,
            item.Brand,
            item.Model,
            item.Size,
            item.Materials,
            item.Fit,
            item.Colors,
            item.PrimaryColor,
            item.SecondaryColors,
            item.Season,
            item.Uses,
            item.Price,
            item.PurchaseYear,
            item.Condition,
            item.Availability,
            item.SleeveLength,
            item.Notes,
            isDeleted,
            deletedAtUtc,
            version,
            photos,
            item.StyleProfile,
            item.Laundry,
            item.BrandId,
            item.BrandSelectionProtocol,
            item.StyleAttributes == OutfitStyleAttributes.Unknown ? null : item.StyleAttributes);
    }

    public static OutfitSnapshot ToOutfit(SavedOutfit outfit, bool isDeleted, long version)
    {
        ArgumentNullException.ThrowIfNull(outfit);
        return new OutfitSnapshot(outfit.Id, outfit.Name, outfit.ItemIds.ToArray(), isDeleted, version);
    }

    public static FavoriteSnapshot ToFavorite(string itemId, bool isFavorite, long version) =>
        new(itemId, isFavorite, version);

    public static WearSnapshot ToWear(WearEntry wear, bool isDeleted, long version) =>
        new(wear.ItemId, wear.Date, isDeleted, version);

    public static ClothingItem ToClothingItem(GarmentSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var item = ClothingItem.Create(snapshot.Id, snapshot.Category);
        item.Subcategory = snapshot.Subcategory;
        item.Brand = snapshot.Brand;
        item.BrandId = snapshot.BrandId;
        item.BrandSelectionProtocol = snapshot.BrandSelectionProtocol;
        item.Model = snapshot.Model;
        item.Size = snapshot.Size;
        item.Materials = snapshot.Materials;
        item.Fit = snapshot.Fit;
        item.Colors = snapshot.Colors;
        item.PrimaryColor = snapshot.PrimaryColor;
        item.SecondaryColors = snapshot.SecondaryColors;
        item.Season = snapshot.Season;
        item.Uses = snapshot.Uses;
        item.Price = snapshot.Price;
        item.SetPurchaseYear(snapshot.PurchaseYear);
        item.SetCondition(snapshot.Condition);
        item.Availability = snapshot.Availability;
        item.Laundry = snapshot.Laundry;
        item.SleeveLength = snapshot.SleeveLength;
        item.SetStyleProfile(snapshot.StyleProfile);
        item.StyleAttributes = snapshot.StyleAttributes ?? OutfitStyleAttributes.Unknown;
        item.StyleAttributes.Validate();
        item.Notes = snapshot.Notes;

        foreach (var photo in snapshot.Photos.OrderBy(photo => photo.RelativePath, StringComparer.Ordinal))
        {
            item.AddPhoto(new ClothingPhoto(
                NormalizeRelativePath(photo.RelativePath),
                photo.Role,
                photo.SourceFileName,
                NormalizeRelativePath(photo.SourceRelativePath)));
        }

        return item;
    }

    public static IReadOnlyList<string> PhotoRelativePaths(ClothingItem item) =>
        item.Photos
            .Select(photo => NormalizeRelativePath(photo.RelativePath))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();

    public static string Serialize<T>(T snapshot) => JsonSerializer.Serialize(snapshot, JsonOptions);

    public static T Deserialize<T>(string payloadJson) =>
        JsonSerializer.Deserialize<T>(payloadJson, JsonOptions)
        ?? throw new InvalidOperationException("La instantánea de sincronización no tiene contenido válido.");

    public static string NormalizeRelativePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path))
            throw new ArgumentException("Las rutas de fotografía de sincronización deben ser relativas.", nameof(path));

        var normalized = path.Replace('\\', '/').TrimStart('/');
        if (normalized.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Any(segment => segment is "." or ".."))
        {
            throw new ArgumentException("Las rutas de fotografía de sincronización no pueden salir del catálogo.", nameof(path));
        }

        return normalized;
    }
}
