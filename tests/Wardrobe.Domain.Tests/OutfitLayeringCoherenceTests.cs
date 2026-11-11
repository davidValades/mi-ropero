using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class OutfitLayeringCoherenceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HighNeckRejectsACollaredBaseAndCanBeWornAlone(bool legacyDescription)
    {
        var sweater = Item("knit", "Jersey", ColorFamily.Navy);
        if (legacyDescription) sweater.Colors = "Gris de cuello alto";
        else sweater.Model = "Punto de cuello cisne";
        var shirt = Item("shirt", "Camisa", ColorFamily.White);
        var tee = Item("tee", "Camiseta", ColorFamily.White);
        var pants = Item("pants", "Chino", ColorFamily.Beige);
        var shoes = Item("shoes", "Zapatos", ColorFamily.Beige);

        var conflict = Evaluate(sweater, shirt, pants, shoes);
        Assert.Equal(RecommendationTier.Incompatible, conflict.Tier);
        Assert.Equal(new[] { "knit", "shirt" }, Assert.Single(conflict.Reasons, r => r.Code == "layers.neckline").ItemIds);
        var alone = Evaluate(sweater, pants, shoes);
        Assert.Equal(RecommendationTier.Compatible, alone.Tier);
        Assert.DoesNotContain(alone.Reasons, r => r.Code == "layers.base");
        Assert.Equal(RecommendationTier.Compatible, Evaluate(sweater, tee, pants, shoes).Tier);
    }

    [Theory]
    [InlineData("100% lino", null, "80% lana, 20% algodón", null, true)]
    [InlineData("Lino", null, "65% lana, 30% poliéster, 5% alpaca", null, true)]
    [InlineData("Lino", "Primavera, Verano", "Lana", "Otoño, Invierno", true)]
    [InlineData("Lino", "Primavera, Verano, Otoño", "65% lana, 30% poliéster, 5% alpaca", null, true)]
    [InlineData("Lino", "Primavera, Verano", "Lana", "Primavera, Otoño, Invierno", true)]
    [InlineData(null, "Verano", null, "Invierno", true)]
    [InlineData("100% lino", "Todo el año", "100% lana", "Invierno", false)]
    [InlineData("100% lino", null, "100% lana", "Primavera, Verano", false)]
    [InlineData("95% algodón, 5% lino", null, "100% lana", null, false)]
    [InlineData("100% lino", null, "90% algodón, 10% lana", null, false)]
    [InlineData("lino o mezcla", null, "lana o mezcla", null, false)]
    public void SeasonalConflictUsesDeclaredSeasonAndDominantFibres(
        string? bottomsMaterial, string? bottomsSeason, string? knitMaterial, string? knitSeason, bool conflict)
    {
        var pants = Item("pants", "Pantalón", ColorFamily.Beige);
        pants.Materials = bottomsMaterial;
        pants.Season = bottomsSeason;
        var sweater = Item("knit", "Jersey", ColorFamily.Navy);
        sweater.Materials = knitMaterial;
        sweater.Season = knitSeason;
        var tee = Item("tee", "Camiseta", ColorFamily.White);
        var shoes = Item("shoes", "Zapatos", ColorFamily.Beige);

        var evaluation = Evaluate(sweater, tee, pants, shoes);

        Assert.Equal(conflict ? RecommendationTier.Incompatible : RecommendationTier.Compatible, evaluation.Tier);
        if (conflict)
            Assert.Equal(new[] { "knit", "pants" }, Assert.Single(evaluation.Reasons, r => r.Code == "season.layers").ItemIds);
        else
            Assert.DoesNotContain(evaluation.Reasons, r => r.Code == "season.layers");
    }

    [Fact]
    public void ComposerSkipsCollaredBaseAutomaticallyButAllowsManualChoice()
    {
        var sweater = Item("knit", "Jersey", ColorFamily.Navy);
        sweater.Subcategory = "Cuello alto";
        var shirt = Item("shirt", "Camisa", ColorFamily.White);
        var pants = Item("pants", "Chino", ColorFamily.Beige);
        var shoes = Item("shoes", "Zapatos", ColorFamily.Beige);
        var composer = new OutfitComposer([sweater, shirt, pants, shoes], sweater.Id);

        Assert.True(composer.Build().IsComplete);
        Assert.Null(composer.Selected(OutfitSlot.Base));
        Assert.Empty(composer.RecommendedCandidates(OutfitSlot.Base));
        Assert.Contains(composer.EligibleCandidates(OutfitSlot.Base), item => item.Id == shirt.Id);

        composer.Choose(OutfitSlot.Base, shirt.Id);

        Assert.True(composer.Build().IsComplete);
        Assert.Equal(shirt.Id, composer.Selected(OutfitSlot.Base)?.Id);
    }

    [Fact]
    public void ClassicalLayerSearchKeepsCompatibleSweaterOfTheSameColourAndStyle()
    {
        var high = Item("M0", "Jersey", ColorFamily.Navy);
        high.Model = "Cuello alto";
        var crew = Item("M1", "Jersey", ColorFamily.Navy);
        var shirt = Item("shirt", "Camisa", ColorFamily.White);
        var pants = Item("pants", "Chino", ColorFamily.Beige);
        var shoes = Item("shoes", "Zapatos", ColorFamily.Beige);

        var result = OutfitProposalSearch.FindWithLayers(shoes, [high, crew, shirt, pants, shoes], OutfitOccasion.Smart, null);

        Assert.True(result.Outfit.IsComplete);
        Assert.Contains(result.Outfit.Items, item => item.Id == shirt.Id);
        Assert.Contains(result.Outfit.Items, item => item.Id == crew.Id);
        Assert.DoesNotContain(result.Outfit.Items, item => item.Id == high.Id);
    }

    [Fact]
    public void PaletteSuggestionsExcludeTheSeasonalMismatchInBothDirections()
    {
        var linen = Item("linen", "Pantalón", ColorFamily.Beige);
        linen.Materials = "Lino";
        var wool = Item("wool", "Jersey", ColorFamily.Navy);
        wool.Materials = "Lana";
        var shirt = Item("shirt", "Camisa", ColorFamily.Navy);
        var chino = Item("chino", "Chino", ColorFamily.Beige);
        ClothingItem[] wardrobe = [linen, wool, shirt, chino];

        Assert.Equal(shirt.Id, Assert.Single(OutfitRecommendationEngine.GetFor(linen, wardrobe)).Item.Id);
        Assert.Equal(chino.Id, Assert.Single(OutfitRecommendationEngine.GetFor(wool, wardrobe)).Item.Id);
    }

    private static OutfitQualityEvaluation Evaluate(params ClothingItem[] items) =>
        OutfitQualityEvaluator.Evaluate(items, new(OutfitOccasion.Smart, null, items[0].Id));

    private static ClothingItem Item(string id, string category, ColorFamily color) =>
        StyleFixtures.Item(id, category, GarmentStyleProfile.SmartCasual, color);
}
