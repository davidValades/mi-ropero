using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Wardrobe.Web.Today;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class SharedTodayParityTests
{
    private static readonly DateOnly Day = new(2026, 10, 5);
    private static Wardrobe.Today.TodayCatalogInput Map(LocalWardrobeState catalog) => new(catalog.DeviceId ?? Guid.Empty,
        "synthetic-fixture", WebCatalogMapper.ToDomain(catalog.Garments.Values).ToArray(),
        catalog.Outfits.Values.Where(o => !o.IsDeleted).Select(o => new Wardrobe.Today.TodaySavedOutfit(o.Id, o.ItemIds)).ToArray());
    private static string Capture(IEnumerable<TodayOutfitProposal> proposals) => JsonSerializer.Serialize(proposals);

    [Theory]
    [InlineData(ThermalBand.None, "Una idea con tu ropa", false)]
    [InlineData(ThermalBand.Cold, "Sin ajuste meteorológico · revisa las capas y mangas · tiempo guardado", false)]
    [InlineData(ThermalBand.Cool, "Sin ajuste meteorológico · revisa las capas y mangas · tiempo guardado", false)]
    [InlineData(ThermalBand.Mild, "Sin ajuste meteorológico · revisa las capas y mangas · tiempo guardado", false)]
    [InlineData(ThermalBand.Hot, "Sin ajuste meteorológico · revisa las capas y mangas · tiempo guardado", false)]
    public void SameInputsYieldIdenticalWebAndSharedProposals(ThermalBand band, string goldenReason, bool goldenAdjusted)
    {
        var catalog = WebFixtures.EditingWardrobe();
        var climate = new TodayClimateContext(band, true, true, true, true);
        var web = new TodayOutfitService().Generate(catalog, climate, Day, OutfitOccasion.Daily);
        Assert.NotEmpty(web);
        var golden = new TodayOutfitProposal("[\"W001\",\"W002\",\"W003\"]", "W001", ["W001", "W002", "W003"],
            OutfitOccasion.Daily, goldenReason, goldenAdjusted, "O001");
        Assert.All(web, p => Assert.Equal(RecommendationTier.Compatible, p.Evaluation!.Tier));
        Assert.Equal(Capture(new[] { golden }), Capture(web.Select(p => p with { Evaluation = null })));
        var core = new Wardrobe.Today.TodayOutfitService().Generate(Map(catalog), climate, Day, OutfitOccasion.Daily);
        Assert.Equal(Capture(web), Capture(core));
    }

    [Fact]
    public void SavedProposalKeepsExactIds()
    {
        var catalog = WebFixtures.OutfitReadyWardrobe() with
        {
            Outfits = new Dictionary<string, OutfitSnapshot> { ["SAVED"] = new("SAVED", "Literal", ["W003", "W001", "W002"], false, 0) }
        };
        var existing = Assert.Single(new TodayOutfitService().Generate(catalog, TodayClimateContext.Empty, Day, OutfitOccasion.Daily));
        // Hand-derived golden result captured against original web body before moving it.
        Assert.Equal("[\"W001\",\"W002\",\"W003\"]", existing.Key);
        Assert.Equal(new[] { "W001", "W002", "W003" }, existing.ItemIds);
        Assert.Equal("SAVED", existing.SourceOutfitId);
        Assert.Equal("Una idea con tu ropa", existing.Reason);
        Assert.False(existing.WeatherAdjusted);
        var shared = Assert.Single(new Wardrobe.Today.TodayOutfitService().Generate(Map(catalog), TodayClimateContext.Empty, Day, OutfitOccasion.Daily));
        Assert.Equal(Capture(new[] { existing }), Capture(new[] { shared }));
    }

    [Fact]
    public void UnknownStyleAndLaundryDoNotMakeIncompleteOutfits()
    {
        var catalog = WebFixtures.OutfitReadyWardrobe(); var garments = catalog.Garments.ToDictionary();
        garments["W003"] = garments["W003"] with { Availability = Availability.Laundry };
        var core = new Wardrobe.Today.TodayOutfitService();
        Assert.Empty(core.Generate(Map(catalog with { Garments = garments }), TodayClimateContext.Empty, Day, OutfitOccasion.Daily));
        garments["W003"] = garments["W003"] with { Availability = Availability.Available, StyleProfile = GarmentStyleProfile.Unknown };
        Assert.Empty(core.Generate(Map(catalog with { Garments = garments }), TodayClimateContext.Empty, Day, OutfitOccasion.Daily));
        garments["W003"] = garments["W003"] with { StyleProfile = GarmentStyleProfile.SmartCasual, IsDeleted = true };
        Assert.Empty(core.Generate(Map(catalog with { Garments = garments }), TodayClimateContext.Empty, Day, OutfitOccasion.Daily));
    }

    [Fact]
    public void ThreeIdeasMaximumAndDeterministicDailyOrder()
    {
        var catalog = Map(WebFixtures.EditingWardrobe()); var core = new Wardrobe.Today.TodayOutfitService();
        var result = core.Generate(catalog, TodayClimateContext.Empty, Day, OutfitOccasion.Daily);
        Assert.InRange(result.Count, 1, 3);
        Assert.Equal(Capture(result), Capture(core.Generate(catalog, TodayClimateContext.Empty, Day, OutfitOccasion.Daily)));
        Assert.Equal(result.Count, result.Select(p => p.Key).Distinct().Count());
        Assert.All(result, p => Assert.Empty(OutfitSlots.Missing(OutfitEligibility.ActiveSlotsFor(catalog.Garments.Single(i => i.Id == p.BaseId)),
            catalog.Garments.Where(i => p.ItemIds.Contains(i.Id)).ToArray())));
    }

    [Fact]
    public void TodayIdeasDoNotRepeatTheSameCoreLookOnlyChangingOuterwear()
    {
        var catalog = WebFixtures.EditingWardrobe();
        var garments = catalog.Garments.ToDictionary();
        garments["J002"] = garments["W007"] with { Id = "J002" };
        garments["J003"] = garments["W007"] with { Id = "J003" };
        var outfits = new Dictionary<string, OutfitSnapshot>
        {
            ["O1"] = new("O1", "Con abrigo uno", ["W001", "W002", "W003", "W007"], false, 0),
            ["O2"] = new("O2", "Con abrigo dos", ["W001", "W002", "W003", "J002"], false, 0),
            ["O3"] = new("O3", "Con abrigo tres", ["W001", "W002", "W003", "J003"], false, 0)
        };

        var proposals = new Wardrobe.Today.TodayOutfitService().Generate(Map(catalog with { Garments = garments, Outfits = outfits }),
            TodayClimateContext.Empty, Day, OutfitOccasion.Daily);

        Assert.Single(proposals);
        Assert.Equal(["W001", "W002", "W003", "W007"], proposals[0].ItemIds);
    }
}
