using System.Security.Cryptography;
using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Today;
using Wardrobe.Web.Offline;

namespace Wardrobe.Web.State;

public static partial class WebCatalogMapper
{
    public static RecommendationContext ToRecommendationContext(LocalWardrobeState catalog, DateOnly day, DateTimeOffset now)
        => new(day, now, catalog.WearHistory.Where(w => !w.IsDeleted).OrderBy(w => w.Date).ThenBy(w => w.ItemId, StringComparer.Ordinal)
                .Select(w => new WearEntry(w.ItemId, w.Date)).ToArray(),
            catalog.OutfitPreferences.Values.Where(p => !p.IsDeleted && p.Value.HasValue)
                .OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => new OutfitPreference(p.Key, p.ItemIds.ToArray(), p.Value!.Value) { IsSuperLike = p.IsSuperLike }).ToArray())
            {
                WornLooks = ToWornLooks(catalog, day),
                LearningWardrobe = ToDomain(catalog.Garments.Values, catalog.Brands).OrderBy(g => g.Id, StringComparer.Ordinal).ToArray()
            };

    public static TodayCatalogInput ToTodayCatalogInput(LocalWardrobeState catalog, DateOnly day, DateTimeOffset now)
    {
        var context = ToRecommendationContext(catalog, day, now);
        var garments = context.LearningWardrobe!.ToArray();
        var outfits = catalog.Outfits.Values.Where(o => !o.IsDeleted).OrderBy(o => o.Id, StringComparer.Ordinal)
            .Select(o => new TodaySavedOutfit(o.Id, o.ItemIds.ToArray())).ToArray();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            Garments = garments, Outfits = outfits, context.History, context.Preferences, context.WornLooks
        });
        return new(catalog.DeviceId ?? Guid.Empty, Convert.ToHexString(SHA256.HashData(bytes)), garments, outfits)
            { History = context.History, Preferences = context.Preferences, WornLooks = context.WornLooks, LearningWardrobe = context.LearningWardrobe };
    }
    public static IReadOnlyCollection<ClothingItem> ToDomain(IEnumerable<GarmentSnapshot> snapshots, IReadOnlyDictionary<Guid, BrandSnapshot>? brands = null)
    {
        ArgumentNullException.ThrowIfNull(snapshots);

        return snapshots
            .Where(snapshot => !snapshot.IsDeleted)
            .Select(snapshot => ToDomain(brands is null ? snapshot : BrandDisplayResolver.Resolve(snapshot, brands)))
            .ToArray();
    }

    public static ClothingItem ToDomain(GarmentSnapshot snapshot)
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
        item.Availability = snapshot.Availability;
        item.Laundry = snapshot.Laundry;
        item.SleeveLength = snapshot.SleeveLength;
        item.SetStyleProfile(snapshot.StyleProfile);
        item.StyleAttributes = snapshot.StyleAttributes ?? OutfitStyleAttributes.Unknown;
        item.StyleAttributes.Validate();
        item.Notes = snapshot.Notes;
        item.SetCondition(snapshot.Condition);
        item.SetPurchaseYear(snapshot.PurchaseYear);

        foreach (var photo in snapshot.Photos ?? [])
            item.AddPhoto(new ClothingPhoto(photo.RelativePath, photo.Role, photo.SourceFileName, photo.SourceRelativePath));

        return item;
    }
}
