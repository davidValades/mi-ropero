using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class WardrobeUsageInsightsTests
{
    [Fact]
    public void RankTodayUsesMostRecentPieceAndOrdinalKeyForTies()
    {
        var day = new DateOnly(2026, 10, 11);
        UsageCandidate[] candidates = [new("recent", ["old", "recent"]), new("unused-b", ["B"]),
            new("old", ["old"]), new("unused-a", ["A"])];
        WearEntry[] history = [new("recent", day), new("old", day.AddDays(-9)), new("old", day.AddDays(-10)), new("A", day.AddDays(1))];
        var result = WardrobeUsageInsights.RankToday(candidates, history, day);
        Assert.Equal(new[] { "unused-a", "unused-b", "old", "recent" }, result.Select(x => x.Key));
        Assert.Equal(new[] { "recent", "unused-b", "old", "unused-a" }, candidates.Select(x => x.Key));
        Assert.Equal(new[] { "old", "recent" }, result[3].ItemIds);
    }

    [Fact]
    public void RankTodayRemovesOnlyExactSortedDuplicatesKeepingFirstCallerSelection()
    {
        UsageCandidate[] candidates = [new("z-first", ["B", "A"]), new("a-duplicate", ["A", "B"]),
            new("distinct", ["A"]), new("delimiter-one", ["A|B", "C"]), new("delimiter-two", ["A", "B|C"])];
        var result = WardrobeUsageInsights.RankToday(candidates, [], new(2026, 10, 11));
        Assert.Equal(new[] { "delimiter-one", "delimiter-two", "distinct", "z-first" }, result.Select(x => x.Key));
        Assert.Equal(new[] { "B", "A" }, result[3].ItemIds);
        Assert.Equal(new[] { "B", "A" }, candidates[0].ItemIds);
    }

    [Fact]
    public void RankTodayKeepsOldLooksAndEmptyCandidatesReturnEmpty()
    {
        var result = WardrobeUsageInsights.RankToday([new("old-look", ["W001"])],
            [new("W001", new(2025, 1, 1))], new(2026, 10, 11));
        Assert.Equal("old-look", Assert.Single(result).Key);
        Assert.Empty(WardrobeUsageInsights.RankToday([], [], new(2026, 10, 11)));
    }

    [Fact]
    public void QualityQueueIncludesAllMissingFieldsAndUsesPriorityThenOrdinalId()
    {
        var missing = ClothingItem.Create("W001", "Camisa");
        var tied = ClothingItem.Create("W002", "Camisa");
        var season = Complete("SEASON"); season.Season = " "; season.Uses = null;
        var price = Complete("PRICE"); price.Price = null;
        var materials = Complete("MATERIALS"); materials.Materials = " ";
        var retired = ClothingItem.Create("A", "Camisa"); retired.Availability = Availability.Retired;
        var items = new[] { materials, price, season, tied, missing, retired, Complete("DONE") };
        var result = WardrobeUsageInsights.GetDataQualityQueue(items);
        Assert.Equal(new[] { "W001", "W002", "SEASON", "PRICE", "MATERIALS" }, result.Select(x => x.GarmentId));
        Assert.Equal(new[] { 0, 0, 1, 2, 3 }, result.Select(x => x.Priority));
        Assert.Equal(new[] { "Colors", "StyleProfile", "Season", "Uses", "Price", "Materials" }, result[0].MissingFields);
        Assert.Equal(new[] { "Season", "Uses" }, result[2].MissingFields);
        Assert.Equal(new[] { "Price" }, result[3].MissingFields);
        Assert.Equal(new[] { "Materials" }, result[4].MissingFields);
        Assert.Equal("MATERIALS", items[0].Id);
        Assert.Null(missing.Price);
    }

    [Fact]
    public void QualityQueueUsesResolvedLegacyColorAndIncludesLaundryAndRepair()
    {
        var laundry = Complete("L"); laundry.PrimaryColor = null; laundry.Colors = "negro"; laundry.Availability = Availability.Laundry;
        var repair = Complete("R"); repair.Availability = Availability.Repair; repair.Materials = null;
        Assert.Equal("R", Assert.Single(WardrobeUsageInsights.GetDataQualityQueue([laundry, repair])).GarmentId);
        Assert.Empty(WardrobeUsageInsights.GetDataQualityQueue([]));
    }

    [Fact]
    public void SummaryIgnoresRetiredAndOrphansCountsDistinctDaysAndUsesCurrentPrices()
    {
        var a = Complete("A"); a.Price = 30m; a.Availability = Availability.Laundry;
        var b = Complete("B"); b.Price = null;
        var unused = Complete("UNUSED"); unused.Availability = Availability.Repair;
        var retired = Complete("RETIRED"); retired.Availability = Availability.Retired;
        WearEntry[] history = [new("A", new(2026, 10, 1)), new("A", new(2026, 10, 1)), new("A", new(2026, 10, 2)),
            new("B", new(2026, 10, 3)), new("RETIRED", new(2026, 10, 4)), new("ORPHAN", new(2026, 10, 4))];
        var items = new[] { unused, b, retired, a };
        var summary = WardrobeUsageInsights.ComputeUsageSummary(items, history);
        Assert.Equal(3, summary.Visual.Total);
        Assert.Equal(new[] { "UNUSED" }, summary.UnusedItemIds);
        Assert.Equal(new[] { "A", "B" }, summary.MostUsed.Select(x => x.ItemId));
        Assert.Equal(new WearStats(2, new(2026, 10, 2), 15m), summary.MostUsed[0].Stats);
        Assert.Null(summary.MostUsed[1].Stats.CostPerWear);
        Assert.Equal("A", Assert.Single(summary.CostPerWearItems).ItemId);
        a.Price = 10m;
        Assert.Equal(5m, WardrobeUsageInsights.ComputeUsageSummary(items, history).CostPerWearItems[0].Stats.CostPerWear);
        Assert.Equal(15m, summary.CostPerWearItems[0].Stats.CostPerWear);
        Assert.Equal(new[] { "UNUSED", "B", "RETIRED", "A" }, items.Select(x => x.Id));
        Assert.Equal(6, history.Length);
    }

    [Fact]
    public void SummarySortsTiesByIdAndCostAscendingIncludingZeroPrice()
    {
        var b = Complete("B"); b.Price = 40m;
        var a = Complete("A"); a.Price = 0m;
        var c = Complete("C"); c.Price = 20m;
        var result = WardrobeUsageInsights.ComputeUsageSummary([c, b, a],
            [new("B", new(2026, 10, 1)), new("A", new(2026, 10, 1)), new("C", new(2026, 10, 1))]);
        Assert.Equal(new[] { "A", "B", "C" }, result.MostUsed.Select(x => x.ItemId));
        Assert.Equal(new[] { "A", "C", "B" }, result.CostPerWearItems.Select(x => x.ItemId));
        Assert.Equal(0m, result.CostPerWearItems[0].Stats.CostPerWear);
    }

    [Fact]
    public void SummaryReturnsExplicitEmptiesAndStableUnusedOrder()
    {
        var result = WardrobeUsageInsights.ComputeUsageSummary([], [new("ORPHAN", new(2026, 10, 1))]);
        Assert.Equal(0, result.Visual.Total);
        Assert.Empty(result.Visual.Categories); Assert.Empty(result.Visual.Colors); Assert.Empty(result.Visual.Brands);
        Assert.Empty(result.UnusedItemIds); Assert.Empty(result.MostUsed); Assert.Empty(result.CostPerWearItems);
        Assert.Equal(new[] { "A", "B" }, WardrobeUsageInsights.ComputeUsageSummary([Complete("B"), Complete("A")], []).UnusedItemIds);
    }

    [Fact]
    public void VisualStatisticsExcludeRetiredFromEveryBucket()
    {
        var retained = Complete("A"); retained.Availability = Availability.Laundry;
        var retired = ClothingItem.Create("R", "Retired category"); retired.Availability = Availability.Retired;
        retired.Brand = "Retired brand";
        var result = WardrobeVisualStatistics.Compute([retired, retained]);
        Assert.Equal(1, result.Total); Assert.Equal(0, result.UnknownColors);
        Assert.Equal(1, Assert.Single(result.Categories).Value);
        Assert.Equal("Camisa", Assert.Single(result.Categories).Key);
        Assert.Equal(1, result.Colors[ColorFamily.White]); Assert.Equal(1, result.Brands["Sin marca"]);
        Assert.False(result.Brands.ContainsKey("Retired brand"));
        Assert.Equal(Availability.Retired, retired.Availability);
    }

    private static ClothingItem Complete(string id)
    {
        var item = StyleFixtures.Item(id, "Camisa", GarmentStyleProfile.Unknown, ColorFamily.White);
        item.SetStyleProfile(Enum.GetValues<GarmentStyleProfile>().First(x => x != GarmentStyleProfile.Unknown));
        item.Season = "Todo el año"; item.Uses = "Diario"; item.Price = 10m; item.Materials = "Algodón";
        return item;
    }
}
