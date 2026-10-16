using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class OutfitQualityEvaluatorTests
{
    private static ClothingItem Item(string id, string category, ColorFamily color = ColorFamily.White)
    {
        var item = StyleFixtures.Item(id, category, GarmentStyleProfile.SmartCasual, color);
        item.StyleAttributes = new(FootwearProfile.Unknown, GarmentPattern.Solid, PatternPresence.Subtle, GarmentFitProfile.Regular);
        return item;
    }
    private static ClothingItem[] Look() => [Item("shirt", "Camisa", ColorFamily.Navy), Item("pants", "Chino", ColorFamily.Beige), Shoe()];
    private static ClothingItem Shoe(FootwearProfile profile = FootwearProfile.Minimalist)
    {
        var shoe = Item("shoe", "Zapatillas");
        shoe.StyleAttributes = shoe.StyleAttributes with { Footwear = profile };
        return shoe;
    }
    private static OutfitQualityEvaluation Evaluate(ClothingItem[] items, PaletteIntent? intent = null) =>
        OutfitQualityEvaluator.Evaluate(items, new(OutfitOccasion.Smart, intent, "shirt"));

    [Fact]
    public void MinimalistFootwearFitsSmartCasualWithoutBrandInference()
    {
        var items = Look(); items[2].Brand = "Cualquier marca";
        var evaluation = Evaluate(items);
        Assert.Equal(RecommendationTier.Compatible, evaluation.Tier);
        Assert.Contains(evaluation.Reasons, r => r.Code == "footwear.minimalist" && r.ItemIds.SequenceEqual(["shoe"]));
        items[2].StyleAttributes = OutfitStyleAttributes.Unknown;
        Assert.DoesNotContain(Evaluate(items).Reasons, r => r.Code == "footwear.minimalist");
    }

    [Fact]
    public void TrainingFootwearDoesNotWinSmartOccasion()
    {
        var items = Look(); items[2] = Shoe(FootwearProfile.Training);
        Assert.Equal(RecommendationTier.NeedsReview, Evaluate(items).Tier);
        Assert.Contains(Evaluate(items).Reasons, r => r.Code == "footwear.occasion");
        items[2] = Shoe();
        Assert.Equal(RecommendationTier.Compatible, Evaluate(items).Tier);
    }

    [Fact]
    public void UnknownAttributesRemainUnevaluated()
    {
        var items = Look(); foreach (var item in items) item.StyleAttributes = OutfitStyleAttributes.Unknown;
        var evaluation = Evaluate(items);
        Assert.Equal(RecommendationTier.Compatible, evaluation.Tier);
        Assert.Contains("pattern", evaluation.UnevaluatedDimensions);
        Assert.Contains("fit", evaluation.UnevaluatedDimensions);
        Assert.Contains("footwear", evaluation.UnevaluatedDimensions);
        Assert.DoesNotContain(evaluation.Reasons, r => r.Code is "pattern.competing" or "fit.volume");
    }

    [Fact]
    public void BoldPatternsProduceAdviceNotManualSaveBan()
    {
        var items = Look();
        items[0].StyleAttributes = items[0].StyleAttributes with { Pattern = GarmentPattern.Stripes, PatternPresence = PatternPresence.Bold };
        items[1].StyleAttributes = items[1].StyleAttributes with { Pattern = GarmentPattern.Checks, PatternPresence = PatternPresence.Bold };
        var evaluation = Evaluate(items);
        Assert.Equal(RecommendationTier.NeedsReview, evaluation.Tier);
        Assert.Equal(new[] { "pants", "shirt" }, evaluation.Reasons.Single(r => r.Code == "pattern.competing").ItemIds);
        Assert.True(OutfitStyleRules.Assess(OutfitOccasion.Smart, items[0], items).IsCompatible);
    }

    [Theory]
    [InlineData(PaletteIntent.Balanced, ColorFamily.Mustard, RecommendationTier.NeedsReview)]
    [InlineData(PaletteIntent.Related, ColorFamily.LightBlue, RecommendationTier.Compatible)]
    [InlineData(PaletteIntent.Accent, ColorFamily.Burgundy, RecommendationTier.Compatible)]
    public void ColorIntentIsNotOverriddenByStyleAdvice(PaletteIntent intent, ColorFamily pants, RecommendationTier expected)
    {
        var items = Look(); items[1].PrimaryColor = pants;
        Assert.Equal(expected, Evaluate(items, intent).Tier);
    }

    [Fact]
    public void SameAttributesProduceSameEvidenceRegardlessOfIds()
    {
        var original = Evaluate(Look());
        var changed = Look();
        foreach (var item in changed) { item.Brand = "Otra marca"; item.Price = 999; item.Model = "Nombre sin valor estético"; }
        var renamed = changed.Select((item, index) => {
            var copy = Item($"renamed{index}", item.Category, item.PrimaryColor!.Value);
            copy.StyleAttributes = item.StyleAttributes; copy.Brand = item.Brand; copy.Price = item.Price;
            return copy;
        }).Reverse().ToArray();
        var result = OutfitQualityEvaluator.Evaluate(renamed, new(OutfitOccasion.Smart, null, "renamed0"));
        Assert.Equal(original.Tier, result.Tier);
        Assert.Equal(original.Reasons.Select(r => r.Code).Order(), result.Reasons.Select(r => r.Code).Order());
        Assert.Equal(original.UnevaluatedDimensions, result.UnevaluatedDimensions);
    }

    [Fact]
    public void UnknownStyleDoesNotHideKnownIncompatiblePair()
    {
        var items = Look(); items[0].SetStyleProfile(GarmentStyleProfile.Unknown);
        items[2].SetStyleProfile(GarmentStyleProfile.Training);
        var result = Evaluate(items);
        Assert.Equal(RecommendationTier.Incompatible, result.Tier);
        Assert.Contains("style", result.UnevaluatedDimensions);
        Assert.Contains(result.Reasons, r => r.Code == "style.incompatible");
    }

    [Fact]
    public void OversizedPairIsAdviceAndNeverInferredFromFreeText()
    {
        var items = Look(); items[0].Fit = "oversize"; items[1].Fit = "oversize";
        Assert.DoesNotContain(Evaluate(items).Reasons, r => r.Code == "fit.volume");
        items[0].StyleAttributes = items[0].StyleAttributes with { Fit = GarmentFitProfile.Oversized };
        items[1].StyleAttributes = items[1].StyleAttributes with { Fit = GarmentFitProfile.Oversized };
        Assert.Equal(RecommendationTier.NeedsReview, Evaluate(items).Tier);
        Assert.Contains(Evaluate(items).Reasons, r => r.Code == "fit.volume");
    }

    [Fact]
    public void SweaterWithoutBaseSuggestsLayerWithoutDeclaringInvalidStructure()
    {
        var items = Look(); items[0] = Item("shirt", "Jersey", ColorFamily.Navy);
        var evaluation = Evaluate(items);
        Assert.Equal(RecommendationTier.NeedsReview, evaluation.Tier);
        Assert.Contains(evaluation.Reasons, r => r.Code == "layers.base");
        Assert.DoesNotContain(evaluation.Reasons, r => r.Code == "structure.missing");
    }

    [Fact]
    public void EmptyMissingDuplicateAndUnknownSlotsAreHonest()
    {
        Assert.Equal(RecommendationTier.NeedsReview, Evaluate([]).Tier);
        Assert.Contains(Evaluate([Item("shirt", "Camisa")]).Reasons, r => r.Code == "structure.missing");
        Assert.Equal(RecommendationTier.Incompatible, Evaluate([.. Look(), Item("second", "Chino")]).Tier);
        Assert.Equal(RecommendationTier.Incompatible, Evaluate([.. Look(), Item("unknown", "Objeto")]).Tier);
    }

    [Fact]
    public void StaleReferenceAndInputPermutationDoNotChangeEvaluation()
    {
        var items = Look();
        var first = Evaluate(items, PaletteIntent.Balanced);
        var second = OutfitQualityEvaluator.Evaluate(items.Reverse().ToArray(), new(OutfitOccasion.Smart, PaletteIntent.Balanced, "missing"));
        Assert.Equal(first.Tier, second.Tier);
        Assert.Equal(first.Reasons.Select(r => r.Code), second.Reasons.Select(r => r.Code));
        Assert.Equal(first.UnevaluatedDimensions, second.UnevaluatedDimensions);
    }

    [Fact]
    public void EvaluatingDoesNotChangeClothingOrClaimThermalKnowledge()
    {
        var items = Look(); items[0].Materials = "100% algodón";
        Evaluate(items);
        Assert.Equal("100% algodón", items[0].Materials);
        Assert.All(items, item => Assert.Equal(Availability.Available, item.Availability));
        Assert.DoesNotContain(Evaluate(items).Reasons, r => r.Code.StartsWith("weather."));
    }

    [Fact]
    public void UnrecognizedMaterialTextRemainsUnevaluated()
    {
        var items = Look();
        foreach (var item in items) item.Materials = "sin especificar";
        Assert.Contains("material", Evaluate(items).UnevaluatedDimensions);
        foreach (var item in items) item.Materials = "100% algodón";
        Assert.DoesNotContain("material", Evaluate(items).UnevaluatedDimensions);
        items[1].Materials = "algodón y otros";
        Assert.Contains("material", Evaluate(items).UnevaluatedDimensions);
    }

    [Theory]
    [InlineData(PaletteIntent.Accent, ColorFamily.Beige, ColorFamily.White)]
    [InlineData(PaletteIntent.Accent, ColorFamily.Burgundy, ColorFamily.Burgundy)]
    [InlineData(PaletteIntent.Related, ColorFamily.Beige, ColorFamily.White)]
    public void MissingOrMultiplePaletteAccentsAreNotReportedAsMatching(PaletteIntent intent, ColorFamily pants, ColorFamily shoes)
    {
        var items = Look(); items[1].PrimaryColor = pants; items[2].PrimaryColor = shoes;
        Assert.Contains(Evaluate(items, intent).Reasons, r => r.Code == "color.intent");
    }

    [Fact]
    public void UnknownReferenceColorDoesNotInventAnIntentMismatch()
    {
        var items = Look(); items[0].PrimaryColor = ColorFamily.Unknown; items[0].Colors = null;
        var result = Evaluate(items, PaletteIntent.Accent);
        Assert.Contains("color", result.UnevaluatedDimensions);
        Assert.DoesNotContain(result.Reasons, r => r.Code == "color.intent");
    }

    [Fact]
    public void DailyKnownConflictSurvivesUnknownStyle()
    {
        var items = Look(); items[0].SetStyleProfile(GarmentStyleProfile.Unknown);
        items[2].SetStyleProfile(GarmentStyleProfile.Training);
        var result = OutfitQualityEvaluator.Evaluate(items, new(OutfitOccasion.Daily, null, "shirt"));
        Assert.Equal(RecommendationTier.Incompatible, result.Tier);
        Assert.Contains(result.Reasons, r => r.Code == "style.incompatible");
    }

    [Theory]
    [InlineData(FootwearProfile.Training, false)]
    [InlineData(FootwearProfile.Minimalist, true)]
    public void SportAdviceUsesExplicitFootwearProfile(FootwearProfile profile, bool needsAdvice)
    {
        var items = Look(); foreach (var item in items) item.SetStyleProfile(GarmentStyleProfile.Training);
        items[2].StyleAttributes = items[2].StyleAttributes with { Footwear = profile };
        var result = OutfitQualityEvaluator.Evaluate(items, new(OutfitOccasion.Sport, null, "shirt"));
        Assert.Equal(needsAdvice, result.Reasons.Any(r => r.Code == "footwear.occasion"));
    }

    [Fact]
    public void InvalidContextsAndAttributesAreRejected()
    {
        Assert.Throws<ArgumentNullException>(() => OutfitQualityEvaluator.Evaluate(null!, new(OutfitOccasion.Smart, null, null)));
        Assert.Throws<ArgumentOutOfRangeException>(() => OutfitQualityEvaluator.Evaluate(Look(), new((OutfitOccasion)77, null, null)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Evaluate(Look(), (PaletteIntent)77));
        var items = Look(); items[2].StyleAttributes = items[2].StyleAttributes with { Footwear = (FootwearProfile)77 };
        Assert.Throws<ArgumentOutOfRangeException>(() => Evaluate(items));
    }
}
