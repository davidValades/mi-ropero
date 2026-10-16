using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.Today;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class TodayOutfitRotationTests
{
    private static readonly DateOnly Day = new(2026, 10, 12);

    [Fact]
    public void UnwornAnchorOutsideTwelveCandidateCapIsSelected()
    {
        var catalog = Catalog(15);
        catalog = catalog with { WearHistory = catalog.Garments.Values.Where(g => g.Category == "Camisa" && g.Id != "T14")
            .Select(g => new WearSnapshot(g.Id, Day.AddDays(-1), false, 1)).ToArray() };
        var ideas = new TodayOutfitService().Generate(catalog, TodayClimateContext.Empty, Day, OutfitOccasion.Daily);
        Assert.Contains(ideas, p => p.BaseId == "T14");
        Assert.Equal(3, ideas.Count);
        Assert.Equal(3, ideas.Select(p => p.Key).Distinct().Count());
    }

    [Fact]
    public void RecentSavedLooksDoNotDominateUnwornGeneratedLooks()
    {
        var catalog = Catalog(6);
        catalog = catalog with {
            Outfits = Enumerable.Range(0, 3).Select(i => new OutfitSnapshot($"O{i}", "Guardado", [$"T{i:00}", "B", "F"], false, 1)).ToDictionary(o => o.Id),
            WearHistory = Enumerable.Range(0, 3).Select(i => new WearSnapshot($"T{i:00}", Day.AddDays(-1), false, 1)).ToArray()
        };
        var ideas = new TodayOutfitService().Generate(catalog, TodayClimateContext.Empty, Day, OutfitOccasion.Daily);
        Assert.Equal(new[] { "T03", "T04", "T05" }, ideas.Select(p => p.BaseId).Order().ToArray());
    }

    [Fact]
    public void UnwornEquivalentCompanionRanksFirstWithoutDiscardingAlternatives()
    {
        var catalog = Catalog(1);
        catalog = catalog with { Garments = new Dictionary<string, GarmentSnapshot>(catalog.Garments) { ["Z"] = catalog.Garments["B"] with { Id = "Z" } },
            WearHistory = [new("B", Day.AddDays(-1), false, 1)] };
        var ideas = new TodayOutfitService().Generate(catalog, TodayClimateContext.Empty, Day, OutfitOccasion.Daily);
        Assert.Equal(2, ideas.Count);
        var idea = ideas[0];
        Assert.Contains("Z", idea.ItemIds);
        Assert.DoesNotContain("B", idea.ItemIds);
    }

    [Fact]
    public void EquivalentBottomsCategoriesRankLessRecentlyWornFirst()
    {
        var catalog = Catalog(1);
        catalog = catalog with { Garments = new Dictionary<string, GarmentSnapshot>(catalog.Garments) { ["Z"] = catalog.Garments["B"] with { Id = "Z", Category = "Vaquero" } },
            WearHistory = [new("B", Day.AddDays(-1), false, 1)] };
        var ideas = new TodayOutfitService().Generate(catalog, TodayClimateContext.Empty, Day, OutfitOccasion.Daily);
        Assert.Equal(2, ideas.Count);
        var idea = ideas[0];
        Assert.Contains("Z", idea.ItemIds);
        Assert.DoesNotContain("B", idea.ItemIds);
    }

    [Fact]
    public void LastWornUsesLatestPastPieceAndIgnoresFutureOrDeletedWear()
    {
        var catalog = Catalog(1) with { WearHistory = [new("T00", Day.AddDays(-5), false, 1), new("B", Day.AddDays(-2), false, 1),
            new("F", Day.AddDays(1), false, 1), new("F", Day, true, 2)] };
        var idea = Assert.Single(new TodayOutfitService().Generate(catalog, TodayClimateContext.Empty, Day, OutfitOccasion.Daily));
        Assert.Equal(new DateOnly(2026, 10, 10), idea.LastWorn);
    }

    [Fact]
    public void SmallWardrobeReturnsOneValidCoreAndEmptyReturnsNone()
    {
        var catalog = Catalog(1);
        var single = Assert.Single(new TodayOutfitService().Generate(catalog, TodayClimateContext.Empty, Day, OutfitOccasion.Daily));
        Assert.Equal(new[] { "B", "F", "T00" }, single.ItemIds.Order().ToArray());
        Assert.Empty(new TodayOutfitService().Generate(LocalWardrobeState.Empty, TodayClimateContext.Empty, Day, OutfitOccasion.Daily));
    }

    internal static LocalWardrobeState Catalog(int tops)
    {
        var seed = WebFixtures.OutfitReadyWardrobe();
        var garments = new Dictionary<string, GarmentSnapshot> {
            ["B"] = seed.Garments["W002"] with { Id = "B", PrimaryColor = ColorFamily.White },
            ["F"] = seed.Garments["W003"] with { Id = "F", PrimaryColor = ColorFamily.Cream }
        };
        for (var i = 0; i < tops; i++) garments[$"T{i:00}"] = seed.Garments["W001"] with { Id = $"T{i:00}", PrimaryColor = ColorFamily.Navy };
        return seed with { Garments = garments };
    }
}
