using System.Text.RegularExpressions;

namespace Wardrobe.Domain;

public static class OutfitEligibility
{
    public static IReadOnlyList<CategoryGroup> ActiveSlotsFor(ClothingItem? anchor) =>
        anchor is not null && GarmentTaxonomy.GroupFor(anchor.Category) == CategoryGroup.Swimwear
            ? [CategoryGroup.Tops, CategoryGroup.Swimwear, CategoryGroup.Footwear]
            : OutfitComposer.Slots;

    public static bool IsEligible(ClothingItem item, CategoryGroup slot, IReadOnlyList<CategoryGroup> activeSlots)
    {
        if (item.Availability != Availability.Available || GarmentTaxonomy.GroupFor(item.Category) != slot || !activeSlots.Contains(slot)) return false;
        if (!activeSlots.Contains(CategoryGroup.Swimwear) || slot == CategoryGroup.Swimwear) return true;
        var winter = Regex.IsMatch(item.Season ?? "", @"\b(invierno|winter)\b", RegexOptions.IgnoreCase);
        var warmOrAllYear = Regex.IsMatch(item.Season ?? "", @"\b(verano|summer|todo el año|all year)\b", RegexOptions.IgnoreCase);
        var formal = Regex.IsMatch(item.Uses ?? "", @"\b(formal|semiformal|traje)\b", RegexOptions.IgnoreCase);
        if (winter && !warmOrAllYear || formal) return false;
        return new[] { "Camisa", "Camiseta", "Polo", "Zapatillas", "Sandalias" }
            .Contains(item.Category, StringComparer.OrdinalIgnoreCase);
    }
}
