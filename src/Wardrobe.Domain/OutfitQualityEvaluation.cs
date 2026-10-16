namespace Wardrobe.Domain;

public enum RecommendationTier { Compatible, NeedsReview, Incompatible }
public sealed record OutfitQualityContext(OutfitOccasion Occasion, PaletteIntent? Intent, string? ReferenceId);
public sealed record RecommendationReason(string Code, IReadOnlyList<string> ItemIds, string Text);
public sealed record OutfitQualityEvaluation(RecommendationTier Tier, IReadOnlyList<RecommendationReason> Reasons,
    IReadOnlyList<string> UnevaluatedDimensions);
