using System.Text.Json;
using Wardrobe.Domain;
using Wardrobe.Today;
using Wardrobe.Today.Models;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class AdaptiveTodaySelectionTests
{
    private static readonly DateOnly Day = new(2026, 11, 9);
    private static readonly DateTimeOffset Now = new(2026, 11, 9, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void EqualTierIdeasIncludeAKnownLookAVariationAndANewCore()
    {
        var fixture = SelectionFixture();
        var taste = Taste(fixture);
        var coatVariant = Proposal(["T1", "B1", "S1", "C1"]);
        var proposals = new[] { fixture.Known[0], coatVariant, fixture.Known[1], fixture.Known[2], fixture.Variation, fixture.Novel };
        var before = JsonSerializer.Serialize(proposals);

        var selected = TodayProposalSelector.Select(proposals, fixture.Garments, taste: taste);

        Assert.Equal(3, selected.Count);
        Assert.Single(selected, p => fixture.Known.Any(known => known.Key == p.Key));
        Assert.Contains(selected, p => p.Key == fixture.Variation.Key);
        Assert.Contains(selected, p => p.Key == fixture.Novel.Key);
        Assert.Equal(3, selected.Select(p => string.Join("|", p.ItemIds.Where(id => id != "C1").Order(StringComparer.Ordinal))).Distinct().Count());
        Assert.All(selected, p =>
        {
            Assert.True(p.WeatherAdjusted);
            Assert.Equal(RecommendationTier.Compatible, p.Evaluation!.Tier);
        });
        Assert.Equal(before, JsonSerializer.Serialize(proposals));
    }

    [Fact]
    public void WornOnlyEvidenceReservesVariationForAnUnfamiliarCoreEvenWhenNovelAffinityIsPositive()
    {
        var fixture = SelectionFixture();
        var lookIds = new[]
        {
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            Guid.Parse("22222222-2222-2222-2222-222222222222"),
            Guid.Parse("33333333-3333-3333-3333-333333333333")
        };
        var worn = fixture.Known.Select((p, index) =>
            new WearLookEntry(lookIds[index], Day.AddDays(-index - 1), p.ItemIds, null, null)).ToArray();
        var taste = OutfitTasteProfile.Build(fixture.Garments.Values.ToArray(), [], worn, Day);
        var proposals = new[] { fixture.Known[0], fixture.Known[1], fixture.Known[2], fixture.Variation, fixture.Novel };

        var selected = TodayProposalSelector.Select(proposals, fixture.Garments, taste: taste);

        // The new garments share learned role attributes; positive transfer is not familiarity.
        Assert.True(taste.Affinity(fixture.Novel.ItemIds) > 0);
        Assert.Equal(3, selected.Count);
        Assert.Equal(fixture.Known[0].Key, selected[0].Key);
        Assert.Single(selected, p => fixture.Known.Any(known => known.Key == p.Key));
        Assert.Contains(selected, p => p.Key == fixture.Variation.Key);
        Assert.Contains(selected, p => p.Key == fixture.Novel.Key);
    }

    [Fact]
    public void ColdStartWithTwoCoresDoesNotInventAThirdIdeaFromCoatChanges()
    {
        var fixture = SelectionFixture();
        var proposals = new[]
        {
            fixture.Known[0], Proposal(["T1", "B1", "S1", "C1"]),
            Proposal(["T1", "B1", "S1", "C2"]), fixture.Known[1]
        };
        var emptyTaste = OutfitTasteProfile.Build(fixture.Garments.Values.ToArray(), [], [], Day);

        var selected = TodayProposalSelector.Select(proposals, fixture.Garments, taste: emptyTaste);
        var legacy = TodayProposalSelector.Select(proposals, fixture.Garments);

        Assert.Equal(new[] { fixture.Known[0].Key, fixture.Known[1].Key }, selected.Select(p => p.Key));
        Assert.Equal(legacy, selected);
        Assert.All(selected, p => Assert.Equal("Fixture idea", p.Reason));
    }

    [Theory]
    [InlineData(false, RecommendationTier.Compatible)]
    [InlineData(true, RecommendationTier.NeedsReview)]
    public void NoveltyNeverFillsEmptyPlacesByLoweringWeatherOrQuality(bool weatherAdjusted, RecommendationTier tier)
    {
        var fixture = SelectionFixture();
        var variation = fixture.Variation with { WeatherAdjusted = weatherAdjusted, Evaluation = new(tier, [], []) };
        var novel = fixture.Novel with { WeatherAdjusted = weatherAdjusted, Evaluation = new(tier, [], []) };
        // Put the weaker candidates first so input order cannot conceal a tier regression.
        var proposals = new[] { novel, variation, fixture.Known[0], fixture.Known[1] };

        var selected = TodayProposalSelector.Select(proposals, fixture.Garments, taste: Taste(fixture));

        Assert.Equal(new[] { fixture.Known[0].Key, fixture.Known[1].Key }, selected.Select(p => p.Key));
    }

    [Fact]
    public async Task ConfirmedWornLookReachesTodayIdeasWithoutAnExplicitVoteOrIndividualHistory()
    {
        var clothes = new[]
        {
            Item("TA", "Camisa"), Item("TB", "Camisa"), Item("TC", "Camisa"), Item("TZ", "Camisa"),
            Item("P", "Chino"), Item("S", "Zapatos")
        };
        var catalog = new TodayCatalogInput(Guid.Empty, "adaptive-worn-fixture", clothes, [])
        {
            WornLooks = [new(Guid.Parse("11111111-1111-1111-1111-111111111111"), Day.AddDays(-1), ["TZ", "P", "S"], null, null)]
        };
        var before = JsonSerializer.Serialize(catalog);

        var proposals = await new TodayOutfitService().GenerateAsync(catalog, TodayClimateContext.Empty, Day,
            OutfitOccasion.Smart, Now, CancellationToken.None);

        Assert.NotEmpty(proposals);
        Assert.Contains("TZ", proposals[0].ItemIds);
        Assert.Empty(catalog.Preferences);
        Assert.Empty(catalog.History);
        Assert.Equal(before, JsonSerializer.Serialize(catalog));
    }

    [Theory]
    [InlineData(GarmentStyleProfile.Training)]
    [InlineData(GarmentStyleProfile.SmartCasual)]
    public async Task SmartIdeasNeverTradeCoherentShoesForAnExactSuperlike(GarmentStyleProfile trainingStyle)
    {
        var training = Item("A-training", "Zapatillas");
        training.SetStyleProfile(trainingStyle);
        training.StyleAttributes = training.StyleAttributes with { Footwear = FootwearProfile.Training };
        var clothes = new[] { Item("T", "Camisa"), Item("P", "Chino"), Item("S-smart", "Zapatos"), training };
        var liked = new[] { "T", "P", "A-training" };
        var catalog = new TodayCatalogInput(Guid.Empty, "adaptive-style-fixture", clothes, [])
        {
            Preferences = [new(OutfitPreferenceKey.Create(liked), liked, OutfitPreferenceValue.Like) { IsSuperLike = true }]
        };

        var proposals = await new TodayOutfitService().GenerateAsync(catalog, TodayClimateContext.Empty, Day,
            OutfitOccasion.Smart, Now, CancellationToken.None);

        Assert.NotEmpty(proposals);
        Assert.All(proposals, p =>
        {
            Assert.Contains("S-smart", p.ItemIds);
            Assert.DoesNotContain("A-training", p.ItemIds);
            Assert.Equal(RecommendationTier.Compatible, p.Evaluation!.Tier);
        });
    }

    private static OutfitTasteProfile Taste(SelectionCandidates fixture)
        => OutfitTasteProfile.Build(fixture.Garments.Values.ToArray(), fixture.Known.Select((p, index) =>
            new OutfitPreference(p.Key, p.ItemIds, OutfitPreferenceValue.Like) { IsSuperLike = index == 0 }).ToArray(), [], Day);

    private static SelectionCandidates SelectionFixture()
    {
        var garments = new Dictionary<string, ClothingItem>(StringComparer.Ordinal);
        foreach (var suffix in new[] { "1", "2", "3", "N" })
        {
            garments.Add("T" + suffix, Item("T" + suffix, "Camisa"));
            garments.Add("B" + suffix, Item("B" + suffix, "Chino"));
            garments.Add("S" + suffix, Item("S" + suffix, "Zapatos"));
        }
        garments.Add("SV", Item("SV", "Zapatos"));
        garments.Add("C1", Item("C1", "Chaqueta"));
        garments.Add("C2", Item("C2", "Chaqueta"));
        return new(garments,
            [Proposal(["T1", "B1", "S1"]), Proposal(["T2", "B2", "S2"]), Proposal(["T3", "B3", "S3"])],
            Proposal(["T1", "B1", "SV"]), Proposal(["TN", "BN", "SN"]));
    }

    private static TodayOutfitProposal Proposal(string[] ids)
        => new(OutfitPreferenceKey.Create(ids), ids[0], ids, OutfitOccasion.Smart, "Fixture idea", true, null)
        {
            Evaluation = new(RecommendationTier.Compatible, [], [])
        };

    private static ClothingItem Item(string id, string category)
    {
        var item = ClothingItem.Create(id, category);
        item.SetStyleProfile(GarmentStyleProfile.SmartCasual);
        item.PrimaryColor = category == "Camisa" ? ColorFamily.Navy : ColorFamily.White;
        item.StyleAttributes = new(FootwearProfile.DressShoe, GarmentPattern.Solid, PatternPresence.Subtle, GarmentFitProfile.Regular);
        return item;
    }

    private sealed record SelectionCandidates(Dictionary<string, ClothingItem> Garments, TodayOutfitProposal[] Known,
        TodayOutfitProposal Variation, TodayOutfitProposal Novel);
}
