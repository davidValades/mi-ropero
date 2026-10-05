namespace Wardrobe.Domain;

public static class WardrobeGapAnalyzer
{
    public static WardrobeGapAnalysisJob Start(IReadOnlyCollection<ClothingItem> owned, OutfitOccasion occasion)
    {
        ArgumentNullException.ThrowIfNull(owned);
        if (!Enum.IsDefined(occasion)) throw new ArgumentOutOfRangeException(nameof(occasion));
        return new(owned, occasion);
    }
}
