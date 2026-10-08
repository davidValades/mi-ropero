using System.Text.RegularExpressions;

namespace Wardrobe.Domain;

public static class OutfitEligibility
{
    public static IReadOnlyList<OutfitSlot> ActiveSlotsFor(ClothingItem? anchor) =>
        anchor is not null && OutfitSlots.Resolve(anchor.Category) == OutfitSlot.Swimwear
            ? [OutfitSlot.Base, OutfitSlot.Swimwear, OutfitSlot.Footwear]
            : OutfitComposer.Slots;

    public static bool IsEligible(ClothingItem item, OutfitSlot slot, IReadOnlyList<OutfitSlot> activeSlots, DateTimeOffset? now = null)
    {
        if (LaundryPolicy.EffectiveAvailability(item.Availability, item.Laundry, now ?? TimeProvider.System.GetUtcNow()) != Availability.Available ||
            OutfitSlots.Resolve(item.Category) != slot || !activeSlots.Contains(slot)) return false;
        if (!activeSlots.Contains(OutfitSlot.Swimwear) || slot == OutfitSlot.Swimwear) return true;
        var winter = Regex.IsMatch(item.Season ?? "", @"\b(invierno|winter)\b", RegexOptions.IgnoreCase);
        var warmOrAllYear = Regex.IsMatch(item.Season ?? "", @"\b(verano|summer|todo el año|all year)\b", RegexOptions.IgnoreCase);
        var formal = Regex.IsMatch(item.Uses ?? "", @"\b(formal|semiformal|traje)\b", RegexOptions.IgnoreCase);
        if (winter && !warmOrAllYear || formal) return false;
        return new[] { "Camisa", "Camiseta", "Polo", "Zapatillas", "Sandalias" }
            .Contains(item.Category, StringComparer.OrdinalIgnoreCase);
    }
}
