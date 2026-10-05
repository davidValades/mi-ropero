using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Domain.Tests;

public class WearStatisticsTests
{
    [Fact]
    public void DuplicateDaysCountOnceAndLastWornIsMaximum()
    {
        var stats = WearStatistics.Calculate(29.95m,
            [new("W001", new(2026,10,3)), new("W001", new(2026,10,1)), new("W001", new(2026,10,2)), new("W001", new(2026,10,1))]);
        Assert.Equal(3, stats.Count); Assert.Equal(new DateOnly(2026,10,3), stats.LastWorn); Assert.Equal(29.95m / 3m, stats.CostPerWear);
    }
    [Fact]
    public void UnknownPriceAndZeroUsesAreNotCalculated()
    {
        Assert.Null(WearStatistics.Calculate(29.95m, []).CostPerWear);
        Assert.Null(WearStatistics.Calculate(null, [new("W001", new(2026,10,3))]).CostPerWear);
        Assert.Equal(0m, WearStatistics.Calculate(0m, [new("W001", new(2026,10,3))]).CostPerWear);
    }
}
