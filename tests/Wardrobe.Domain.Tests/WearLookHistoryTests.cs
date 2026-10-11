using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class WearLookHistoryTests
{
    [Fact]
    public void ForMonthFiltersYearAndMonthAndOrdersDatesWithoutReorderingGarments()
    {
        var later = new WearLookEntry(Guid.NewGuid(), new(2026, 10, 31), ["B", "A"], "deleted", "Original name");
        var earlier = new WearLookEntry(Guid.NewGuid(), new(2026, 10, 1), ["C"], null, null);
        var looks = new[] { later, new WearLookEntry(Guid.NewGuid(), new(2025, 10, 1), [], null, null),
            earlier, new WearLookEntry(Guid.NewGuid(), new(2026, 11, 1), [], null, null) };

        var result = WearLookHistory.ForMonth(looks, new(2026, 10, 15));

        Assert.Equal(new[] { earlier.Id, later.Id }, result.Select(x => x.Id));
        Assert.Equal(new[] { "B", "A" }, result[1].ItemIds);
        Assert.Equal("deleted", result[1].SourceOutfitId);
        Assert.Equal("Original name", result[1].SourceOutfitName);
        Assert.Equal(later.Id, looks[0].Id);
    }

    [Fact]
    public void SnapshotCopiesCallerListAndCannotBeChangedThroughReturnedList()
    {
        var ids = new List<string> { "B", "A" };
        var entry = new WearLookEntry(Guid.NewGuid(), new(2026, 10, 1), ids, "outfit", "Before edit");
        ids[0] = "EDITED";
        ids.Clear();
        var result = WearLookHistory.ForMonth([entry], entry.Date);
        Assert.Equal(new[] { "B", "A" }, result[0].ItemIds);
        Assert.Throws<NotSupportedException>(() => { ((IList<string>)result[0].ItemIds)[0] = "EDITED"; });
        Assert.Throws<NotSupportedException>(() => ((IList<WearLookEntry>)result).Clear());
    }

    [Fact]
    public void EmptySnapshotHistoryDoesNotInventLookForLegacyWear()
    {
        var legacy = new[] { new WearEntry("W001", new(2026, 10, 1)) };
        Assert.Empty(WearLookHistory.ForMonth([], legacy[0].Date));
        Assert.Equal(1, WardrobeUsageInsights.ComputeUsageSummary([ClothingItem.Create("W001", "Camisa")], legacy).MostUsed[0].Stats.Count);
    }
}
