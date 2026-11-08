using Wardrobe.Domain;
using Wardrobe.Today;
using Wardrobe.Today.Models;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class SuperLikeTodayOutfitServiceTests
{
    private static readonly DateOnly Day = new(2026, 11, 8);
    private static readonly DateTimeOffset Now = new(2026, 11, 8, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task StrongLikeOutranksNormalLikeAndNeutralBeforeRotationAndSavedOutfits()
    {
        var clothes = new[] { Item("T", "Camisa"), Item("A", "Chino"), Item("B", "Chino"), Item("Z", "Chino"), Item("S", "Zapatos") };
        var catalog = Catalog(clothes, [Vote(["T", "A", "S"]), Vote(["T", "Z", "S"], true)]) with
        {
            SavedOutfits = [new("saved", ["T", "A", "S"])],
            History = [new("Z", Day)]
        };
        var service = new TodayOutfitService();
        var proposals = await service.GenerateAsync(catalog, TodayClimateContext.Empty, Day, OutfitOccasion.Smart, Now, default);

        Assert.Equal(new[] { "Z", "A", "B" }, proposals.Select(p => p.ItemIds.Single(id => id is "A" or "B" or "Z")));
        Assert.Equal(proposals.Select(p => p.Key), service.Generate(catalog, TodayClimateContext.Empty, Day, OutfitOccasion.Smart, Now).Select(p => p.Key));
        Assert.Single(catalog.History);
        Assert.Single(catalog.SavedOutfits);
    }

    [Fact]
    public async Task LatestStrongReplacementIsUsedInsteadOfFirstNormalVote()
    {
        var clothes = new[] { Item("T", "Camisa"), Item("A", "Chino"), Item("Z", "Chino"), Item("S", "Zapatos") };
        var previous = Vote(["T", "Z", "S"]) with { Value = OutfitPreferenceValue.Dislike };
        var catalog = Catalog(clothes, [previous, Vote(["T", "A", "S"]), previous with { Value = OutfitPreferenceValue.Like, IsSuperLike = true }]);
        var proposals = await new TodayOutfitService().GenerateAsync(catalog, TodayClimateContext.Empty, Day, OutfitOccasion.Smart, Now, default);

        Assert.Contains("Z", proposals[0].ItemIds);
    }

    [Fact]
    public async Task WeatherAdjustmentPrecedesExactStrongLike()
    {
        var clothes = new[] { Item("T", "Camisa"), Item("P", "Chino"), Item("S", "Zapatos"), Item("C", "Chaqueta") };
        var catalog = Catalog(clothes, [Vote(["T", "P", "S"], true)]) with { SavedOutfits = [new("unlayered", ["T", "P", "S"])] };
        var proposals = await new TodayOutfitService().GenerateAsync(catalog, new(ThermalBand.Cold, false, false, false, false),
            Day, OutfitOccasion.Smart, Now, default);

        Assert.NotEmpty(proposals);
        Assert.True(proposals[0].WeatherAdjusted);
        Assert.Contains("C", proposals[0].ItemIds);
    }

    [Fact]
    public async Task InvalidStrongDislikeCannotOutrankNormalLike()
    {
        var clothes = new[] { Item("T", "Camisa"), Item("A", "Chino"), Item("Z", "Chino"), Item("S", "Zapatos") };
        var catalog = Catalog(clothes, [Vote(["T", "A", "S"], true) with { Value = OutfitPreferenceValue.Dislike }, Vote(["T", "Z", "S"])]);
        var proposals = await new TodayOutfitService().GenerateAsync(catalog, TodayClimateContext.Empty, Day, OutfitOccasion.Smart, Now, default);

        Assert.Contains("Z", proposals[0].ItemIds);
    }

    private static TodayCatalogInput Catalog(ClothingItem[] clothes, OutfitPreference[] preferences)
        => new(Guid.Empty, "superlike-fixture", clothes, []) { Preferences = preferences };
    private static OutfitPreference Vote(string[] ids, bool strong = false)
        => new(OutfitPreferenceKey.Create(ids), ids, OutfitPreferenceValue.Like) { IsSuperLike = strong };
    private static ClothingItem Item(string id, string category)
    {
        var item = ClothingItem.Create(id, category);
        item.SetStyleProfile(GarmentStyleProfile.SmartCasual);
        item.PrimaryColor = category == "Camisa" ? ColorFamily.Navy : ColorFamily.White;
        return item;
    }
}
