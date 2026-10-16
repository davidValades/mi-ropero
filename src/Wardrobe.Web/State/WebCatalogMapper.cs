using Wardrobe.Contracts;
using Wardrobe.Domain;

namespace Wardrobe.Web.State;

public static class WebCatalogMapper
{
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
