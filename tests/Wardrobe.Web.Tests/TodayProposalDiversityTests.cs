using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Today;
using Wardrobe.Web.State;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class TodayProposalDiversityTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TodayPrefersMatchingCasualShoesBeforeTrainingFallback(bool likedTraining)
    {
        var catalog = TodayOutfitRotationTests.Catalog(1);
        var garments = catalog.Garments.ToDictionary(p => p.Key, p => p.Value with { StyleProfile = GarmentStyleProfile.Casual });
        garments["A"] = garments["F"] with { Id = "A", StyleProfile = GarmentStyleProfile.Training };
        var ids = new[] { "T00", "B", "A" }; var key = OutfitPreferenceKey.Create(ids);
        catalog = catalog with { Garments = garments, OutfitPreferences = likedTraining
            ? new Dictionary<string, OutfitPreferenceSnapshot> { [key] = new(key, ids, OutfitPreferenceValue.Like, false, 1) }
            : new Dictionary<string, OutfitPreferenceSnapshot>() };
        var ideas = new TodayOutfitService().Generate(catalog, TodayClimateContext.Empty, new(2026, 10, 16), OutfitOccasion.Daily);
        Assert.NotEmpty(ideas);
        Assert.Contains("F", ideas[0].ItemIds);
        Assert.DoesNotContain("A", ideas[0].ItemIds);
        Assert.Empty(catalog.Outbox);
        Assert.Empty(catalog.WearHistory);
    }

    [Theory]
    [InlineData(ThermalBand.Hot)]
    [InlineData(ThermalBand.Mild)]
    public void CoolEveningLayerWinsOverLikedLayerlessOutfit(ThermalBand band)
    {
        var catalog = TodayOutfitRotationTests.Catalog(1);
        var garments = catalog.Garments.ToDictionary();
        garments["T00"] = garments["T00"] with { SleeveLength = SleeveLength.Short };
        garments["J"] = garments["T00"] with { Id = "J", Category = "Jersey", PrimaryColor = ColorFamily.Cream };
        var ids = new[] { "T00", "B", "F" };
        var key = OutfitPreferenceKey.Create(ids);
        catalog = catalog with { Garments = garments, OutfitPreferences = new Dictionary<string, OutfitPreferenceSnapshot>
            { [key] = new(key, ids, OutfitPreferenceValue.Like, false, 1) } };
        var ideas = new TodayOutfitService().Generate(catalog, new(band, false, false, false, true), new(2026, 10, 16), OutfitOccasion.Daily);
        Assert.NotEmpty(ideas);
        Assert.All(ideas, p => { Assert.True(p.WeatherAdjusted); Assert.Contains("J", p.ItemIds); });
    }

    [Fact]
    public async Task InterruptedBudgetIsReportedEvenWithoutAnyProposal()
    {
        var catalog = new global::Wardrobe.Today.TodayCatalogInput(Guid.NewGuid(), "test",
            WebCatalogMapper.ToDomain(TodayOutfitRotationTests.Catalog(1).Garments.Values).ToArray(), []);
        var service = new global::Wardrobe.Today.TodayOutfitService(1);
        var batch = await service.GenerateBatchAsync(catalog, TodayClimateContext.Empty,
            new(2026, 10, 16), OutfitOccasion.Daily, DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.True(batch.IsPartial);
        Assert.Empty(batch.Proposals);
    }

    [Fact]
    public void AvailableBottomsAndShoesAreDiversified()
    {
        var catalog = TodayOutfitRotationTests.Catalog(3);
        var garments = catalog.Garments.ToDictionary();
        for (var i = 1; i <= 2; i++)
        {
            garments[$"B{i}"] = garments["B"] with { Id = $"B{i}" };
            garments[$"F{i}"] = garments["F"] with { Id = $"F{i}" };
        }
        var ideas = new TodayOutfitService().Generate(catalog with { Garments = garments }, TodayClimateContext.Empty, new(2026, 10, 16), OutfitOccasion.Daily);
        Assert.Equal(3, ideas.Count);
        Assert.Equal(3, ideas.Select(p => p.ItemIds.Single(id => id.StartsWith('B'))).Distinct().Count());
        Assert.Equal(3, ideas.Select(p => p.ItemIds.Single(id => id.StartsWith('F'))).Distinct().Count());
    }

    [Fact]
    public void OnlyCompatibleShoeMayRepeatWithReason()
    {
        var ideas = new TodayOutfitService().Generate(TodayOutfitRotationTests.Catalog(3), TodayClimateContext.Empty, new(2026, 10, 16), OutfitOccasion.Daily);
        Assert.Equal(3, ideas.Count);
        Assert.All(ideas, p => Assert.Contains("F", p.ItemIds));
        Assert.Contains(ideas, p => p.Reason.Contains("calzado", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AValidThirteenthBaseRemainsReachableWithoutHistory()
    {
        var catalog = TodayOutfitRotationTests.Catalog(13);
        var garments = catalog.Garments.ToDictionary();
        garments["B"] = garments["B"] with { StyleProfile = GarmentStyleProfile.SmartCasual };
        for (var i = 0; i < 12; i++) garments[$"T{i:00}"] = garments[$"T{i:00}"] with { StyleProfile = GarmentStyleProfile.Training };
        var date = new DateOnly(2026, 10, 16);
        date = date.AddDays(-(date.DayNumber % 13));
        var ideas = new TodayOutfitService().Generate(catalog with { Garments = garments }, TodayClimateContext.Empty, date, OutfitOccasion.Daily);
        Assert.Contains(ideas, p => p.BaseId == "T12");
    }
}
