namespace Wardrobe.Domain;

public sealed record GapExample(string AnchorId, IReadOnlyList<string> ItemIds, PaletteIntent Intent);
public sealed record GapIdea(string Key, OutfitSlot Slot, ColorFamily Color, GarmentStyleProfile Style,
    OutfitOccasion Occasion, IReadOnlyList<GapExample> Examples)
{
    public GapImpact? Impact { get; init; }
}
public enum GapImpactClassification { Essential, Versatile, Dispensable }
public sealed record GapImpact(int VerifiedCombinationCount, int CoveredGarmentCount, GapImpactClassification Classification);
public sealed record GapAnalysisResult(IReadOnlyList<GapIdea> Ideas, IReadOnlyList<string> ReviewItemIds, int SearchesPerformed);
