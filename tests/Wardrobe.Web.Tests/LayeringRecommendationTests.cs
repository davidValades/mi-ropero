using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Discover;
using Wardrobe.Web.Today;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class LayeringRecommendationTests
{
    [Fact]
    public async Task TodayAndDiscoverExcludeIncompatibleLayersEvenFromSavedAndWornLooks()
    {
        var seed = WebFixtures.OutfitReadyWardrobe();
        var template = seed.Garments["W001"] with { StyleProfile = GarmentStyleProfile.SmartCasual, Season = null, Photos = [] };
        GarmentSnapshot Make(string id, string category, ColorFamily color) =>
            template with { Id = id, Category = category, PrimaryColor = color };
        var garments = new[]
        {
            Make("shirt", "Camisa", ColorFamily.Navy),
            Make("tee", "Camiseta", ColorFamily.White),
            Make("knit", "Jersey", ColorFamily.Navy) with
            {
                Model = "Jersey de cuello alto", Materials = "65% lana, 30% poliéster, 5% alpaca"
            },
            Make("linen", "Pantalón", ColorFamily.White) with { Materials = "Lino", Season = "Primavera, Verano" },
            Make("chino", "Chino", ColorFamily.Cream),
            Make("shoes", "Zapatos", ColorFamily.Beige)
        };
        string[] collared = ["shirt", "knit", "chino", "shoes"];
        string[] seasonal = ["tee", "knit", "linen", "shoes"];
        string[] standalone = ["knit", "chino", "shoes"];
        string[] summer = ["shirt", "linen", "shoes"];
        var saved = new[]
        {
            new OutfitSnapshot("collared", "Con camisa", collared, false, 1),
            new OutfitSnapshot("seasonal", "Con lino y lana", seasonal, false, 1),
            new OutfitSnapshot("standalone", "Cuello alto solo", standalone, false, 1),
            new OutfitSnapshot("summer", "Conjunto de verano", summer, false, 1)
        };
        var day = DateOnly.FromDateTime(DateTime.Today);
        var catalog = seed with
        {
            Garments = garments.ToDictionary(g => g.Id),
            Outfits = saved.ToDictionary(o => o.Id),
            WearLooks = [
                new(Guid.NewGuid(), day.AddDays(-1), collared, null, null, 1, false),
                new(Guid.NewGuid(), day.AddDays(-2), seasonal, null, null, 1, false)
            ]
        };
        var votes = new[] { collared, seasonal }.Select(ids => new OutfitPreferenceSnapshot(
            OutfitPreferenceKey.Create(ids), ids, OutfitPreferenceValue.Like, true, 1)).ToDictionary(vote => vote.Key);

        var today = await new TodayOutfitService().GenerateBatchAsync(catalog with { OutfitPreferences = votes },
            TodayClimateContext.Empty, day, OutfitOccasion.Smart, default);
        var discover = await DiscoverDeckBuilder.BuildAsync(catalog, OutfitOccasion.Smart, new HashSet<string>(), default);

        Assert.NotEmpty(today.Proposals);
        Assert.All(today.Proposals, proposal => AssertCoherent(proposal.ItemIds));
        Assert.Contains(discover.Cards, card => card.ItemIds.Order().SequenceEqual(standalone.Order()));
        Assert.Contains(discover.Cards, card => card.ItemIds.Order().SequenceEqual(summer.Order()));
        Assert.All(discover.Cards, card => AssertCoherent(card.ItemIds));
    }

    private static void AssertCoherent(IReadOnlyList<string> ids)
    {
        if (!ids.Contains("knit")) return;
        Assert.DoesNotContain("shirt", ids);
        Assert.DoesNotContain("linen", ids);
    }
}
