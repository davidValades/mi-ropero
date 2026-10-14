using Wardrobe.Contracts;

namespace Wardrobe.Web.State;

public static class BrandDisplayResolver
{
    public static GarmentSnapshot Resolve(GarmentSnapshot garment, IReadOnlyDictionary<Guid, BrandSnapshot> brands) =>
        garment.BrandId is { } id && ResolveId(id, brands) is { } brand ? garment with { Brand = brand.DisplayName } : garment;

    public static BrandSnapshot? ResolveId(Guid id, IReadOnlyDictionary<Guid, BrandSnapshot> brands)
    {
        var seen = new HashSet<Guid>();
        while (seen.Add(id) && brands.TryGetValue(id, out var brand))
        {
            if (brand.MergedIntoId is { } target) { id = target; continue; }
            return brand;
        }
        return null;
    }
}
