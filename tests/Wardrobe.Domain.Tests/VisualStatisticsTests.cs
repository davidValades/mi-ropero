using Wardrobe.Persistence;
using Xunit;
namespace Wardrobe.Domain.Tests;
public sealed class VisualStatisticsTests
{
    [Fact] public void DeletedDoesNotCountLaundryDoes()
    {
        var root = Directory.CreateTempSubdirectory("wardrobe-statistics-").FullName;
        var store = new WardrobeStore(Path.Combine(root, "wardrobe.db")); store.Initialize();
        var retained = ClothingItem.Create("ONE", "Camisa"); retained.Availability = Availability.Laundry; retained.PrimaryColor = ColorFamily.Navy; retained.Brand = "Zara";
        store.Save(retained); store.Save(ClothingItem.Create("TRASH", "Pantalón")); store.Trash("TRASH");
        var before = store.GetPendingSyncOperations().Count;
        var summary = WardrobeVisualStatistics.Compute(store.GetAll());
        Assert.Equal(1, summary.Total); Assert.Equal(1, summary.Categories["Camisa"]); Assert.Equal(1, summary.Colors[ColorFamily.Navy]);
        Assert.Equal(1, summary.Brands["Zara"]); Assert.Equal(before, store.GetPendingSyncOperations().Count); Assert.Equal(Availability.Laundry, store.GetById("ONE")!.Availability);
    }
    [Fact] public void AbsentBrandAndColorHaveHonestBuckets()
    {
        var first = ClothingItem.Create("A", "Camiseta"); var second = ClothingItem.Create("B", "Camiseta"); second.Brand = " "; second.PrimaryColor = ColorFamily.Unknown;
        var summary = WardrobeVisualStatistics.Compute([first, second]);
        Assert.Equal(2, summary.Total); Assert.Equal(2, summary.UnknownColors); Assert.Empty(summary.Colors); Assert.Equal(2, summary.Brands["Sin marca"]);
        Assert.Equal(0, WardrobeVisualStatistics.Compute([]).Total);
    }
    [Fact] public void BrandsAreTrimmedAndGroupedWithoutGuessing()
    {
        var items = new[] { ClothingItem.Create("A", "Camisa"), ClothingItem.Create("B", "Camisa") };
        items[0].Brand = " Zara "; items[1].Brand = "zara"; items[0].PrimaryColor = ColorFamily.White; items[1].PrimaryColor = ColorFamily.Black;
        var result = WardrobeVisualStatistics.Compute(items); Assert.Single(result.Brands); Assert.Equal(2, result.Brands["Zara"]); Assert.Equal(2, result.Colors.Values.Sum());
        Assert.Equal(" Zara ", items[0].Brand);
    }
    [Fact] public void NoPriceOrNoWearHasNoInventedCost()
    {
        var day = new DateOnly(2026, 10, 7);
        Assert.Null(WearStatistics.Calculate(30m, []).CostPerWear);
        Assert.Null(WearStatistics.Calculate(null, [new("ONE", day)]).CostPerWear);
        var stats = WearStatistics.Calculate(30m, [new("ONE", day), new("ONE", day), new("ONE", day.AddDays(-1))]);
        Assert.Equal(2, stats.Count); Assert.Equal(15m, stats.CostPerWear);
    }
}
