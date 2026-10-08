namespace Wardrobe.Domain;

public static class WardrobeGapAnalyzer
{
    public static WardrobeGapAnalysisJob Start(IReadOnlyCollection<ClothingItem> owned, OutfitOccasion occasion, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(owned);
        if (!Enum.IsDefined(occasion)) throw new ArgumentOutOfRangeException(nameof(occasion));
        return new(LaundryPolicy.Project(owned, now ?? TimeProvider.System.GetUtcNow()), occasion);
    }
}
