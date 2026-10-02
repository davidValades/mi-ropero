using Wardrobe.Domain;

namespace Wardrobe.Domain.Tests;

internal static class StyleFixtures
{
    public static ClothingItem Item(string id, string category, GarmentStyleProfile profile,
        ColorFamily color = ColorFamily.White)
    {
        var item = ClothingItem.Create(id, category);
        item.SetStyleProfile(profile);
        item.PrimaryColor = color;
        return item;
    }
}
