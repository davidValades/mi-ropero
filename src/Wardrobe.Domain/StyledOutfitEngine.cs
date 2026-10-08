namespace Wardrobe.Domain;

public sealed record StyledOutfit(PaletteIntent Intent, string Name, string Explanation, bool StyleAvailable, CompleteOutfit Outfit);

public static class StyledOutfitEngine
{
    public static IReadOnlyList<StyledOutfit> GetFor(ClothingItem anchor, IReadOnlyCollection<ClothingItem> wardrobe,
        bool includeSwimwear = false, OutfitOccasion? occasion = null, IReadOnlyCollection<ClothingItem>? fixedItems = null, DateTimeOffset? now = null)
    {
        var instant = now ?? TimeProvider.System.GetUtcNow();
        wardrobe = LaundryPolicy.Project(wardrobe, instant);
        fixedItems = fixedItems is null ? null : LaundryPolicy.Project(fixedItems, instant);
        var current = wardrobe.FirstOrDefault(i => i.Id == anchor.Id);
        if (current is null || current.Availability != Availability.Available || GarmentColor.For(current) == ColorFamily.Unknown) return [];
        if (!includeSwimwear && OutfitSlots.Resolve(current.Category) == OutfitSlot.Swimwear) return [];
        if (!OutfitEligibility.ActiveSlotsFor(current).Contains(OutfitSlots.Resolve(current.Category))) return [];
        return Enum.GetValues<PaletteIntent>().Select(intent =>
        {
            var result = OutfitProposalSearch.Find(current, wardrobe, occasion ?? OutfitStyleRules.DefaultOccasion(current.StyleProfile), intent, fixedItems);
            var name = intent switch
            {
                PaletteIntent.Balanced => "Fácil y equilibrada",
                PaletteIntent.Related => "Tonal y análoga",
                _ => "Contraste medido"
            };
            return new StyledOutfit(intent, name, result.Explanation, result.PaletteAvailable, result.Outfit);
        }).ToArray();
    }
}
