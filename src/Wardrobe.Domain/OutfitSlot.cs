namespace Wardrobe.Domain;

/// <summary>Outfit roles are independent from the catalog's category families.</summary>
public enum OutfitSlot { Unknown, Base, MidLayer, Bottoms, Footwear, Outerwear, Swimwear }

public static class OutfitSlots
{
    public static OutfitSlot? ForCategory(string? category) => GarmentTaxonomy.GroupFor(category) switch
    {
        CategoryGroup.Tops => category!.Trim().Equals("Jersey", StringComparison.OrdinalIgnoreCase) ||
            category.Trim().Equals("Sudadera", StringComparison.OrdinalIgnoreCase) ? OutfitSlot.MidLayer : OutfitSlot.Base,
        CategoryGroup.Bottoms => OutfitSlot.Bottoms,
        CategoryGroup.Footwear => OutfitSlot.Footwear,
        CategoryGroup.Outerwear => OutfitSlot.Outerwear,
        CategoryGroup.Swimwear => OutfitSlot.Swimwear,
        _ => null
    };

    public static OutfitSlot Resolve(string? category) => ForCategory(category) ?? OutfitSlot.Unknown;

    public static bool IsOptional(OutfitSlot slot, IEnumerable<ClothingItem> items) =>
        slot is OutfitSlot.MidLayer or OutfitSlot.Outerwear ||
        slot == OutfitSlot.Base && items.Any(i => Resolve(i.Category) == OutfitSlot.MidLayer);

    public static IReadOnlyList<OutfitSlot> Missing(IReadOnlyList<OutfitSlot> slots, IReadOnlyList<ClothingItem> items) =>
        slots.Where(slot => !IsOptional(slot, items) && !items.Any(i => Resolve(i.Category) == slot)).ToArray();
}
