using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.State;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class RecommendationEditorFlowTests
{
    [Fact]
    public async Task WeatherEnrichmentYieldsAndPreservesNewerEdits()
    {
        var catalog = TodayOutfitRotationTests.Catalog(100);
        var garments = catalog.Garments.ToDictionary();
        garments["C"] = garments["F"] with { Id = "C", Category = "Chaqueta" };
        catalog = catalog with { Garments = garments };
        var session = await OutfitEditorSession.CreateAsync(catalog, "T00", null, CancellationToken.None);
        var before = session.IntendedIds.ToArray();
        var search = session.SuggestInitialWeatherLayersAsync(new(global::Wardrobe.Today.Models.ThermalBand.Cool, false, false, false, false), CancellationToken.None);
        Assert.False(search.IsCompleted);
        session.Name = "Mi edición reciente";
        Assert.False(await search);
        Assert.Equal(before, session.IntendedIds);
        Assert.Equal("Mi edición reciente", session.Name);
        Assert.Empty(catalog.Outbox);
    }

    [Fact]
    public async Task WeatherEnrichmentAddsALayerWithoutSaving()
    {
        var catalog = TodayOutfitRotationTests.Catalog(1);
        var garments = catalog.Garments.ToDictionary();
        garments["C"] = garments["F"] with { Id = "C", Category = "Chaqueta" };
        catalog = catalog with { Garments = garments };
        var session = await OutfitEditorSession.CreateAsync(catalog, "T00", null, CancellationToken.None);
        Assert.True(await session.SuggestInitialWeatherLayersAsync(new(global::Wardrobe.Today.Models.ThermalBand.Cool, false, false, false, false), CancellationToken.None));
        Assert.Contains("C", session.IntendedIds);
        Assert.Contains("T00", session.IntendedIds);
        Assert.Contains("B", session.IntendedIds);
        Assert.Contains("F", session.IntendedIds);
        Assert.False(session.IsDirty);
        Assert.Empty(catalog.Outbox);
        Assert.Empty(catalog.Outfits);
        Assert.Empty(catalog.WearHistory);
    }

    [Fact]
    public async Task ChangedHostCatalogPreventsPublishingAnOldSuggestion()
    {
        var catalog = TodayOutfitRotationTests.Catalog(100);
        var session = OutfitEditorSession.FromProposal(catalog, "T00", ["T00", "B", "F"], OutfitOccasion.Daily);
        session.SelectAllChanges();
        var hostIsCurrent = true;
        var variation = session.ChangeSelectedAsync(CancellationToken.None, () => hostIsCurrent);
        Assert.False(variation.IsCompleted);
        hostIsCurrent = false;
        Assert.Equal(0, await variation);
        Assert.Equal(new[] { "B", "F", "T00" }, session.IntendedIds.Order());
        Assert.Empty(catalog.Outbox);
    }

    [Fact]
    public async Task InitialCreationYieldsAndNeverPersistsItsSuggestion()
    {
        var catalog = TodayOutfitRotationTests.Catalog(100);
        var creating = OutfitEditorSession.CreateAsync(catalog, "T00", null, CancellationToken.None);
        Assert.False(creating.IsCompleted);
        var session = await creating;
        Assert.True(session.Composer!.Build().IsComplete);
        Assert.Contains("T00", session.IntendedIds);
        Assert.False(session.IsDirty);
        Assert.Empty(catalog.Outbox);
        Assert.Empty(catalog.Outfits);
        Assert.Empty(catalog.WearHistory);
    }

    [Fact]
    public async Task NewManualChoiceWinsOverAnInFlightVariation()
    {
        var catalog = TodayOutfitRotationTests.Catalog(100);
        var garments = catalog.Garments.ToDictionary();
        garments["Z"] = garments["B"] with { Id = "Z" };
        catalog = catalog with { Garments = garments };
        var session = OutfitEditorSession.FromProposal(catalog, "T00", ["T00", "B", "F"], OutfitOccasion.Daily);
        session.SelectAllChanges();
        var variation = session.ChangeSelectedAsync(CancellationToken.None);
        Assert.False(variation.IsCompleted);
        session.Choose(OutfitSlot.Bottoms, "Z");
        Assert.Equal(0, await variation);
        Assert.Equal(new[] { "F", "T00", "Z" }, session.IntendedIds.Order());
        Assert.Empty(catalog.Outbox);
        Assert.Empty(catalog.Outfits);
        Assert.Empty(catalog.WearHistory);
    }

    [Fact]
    public async Task SelectedBottomAlternativesExhaustAndRestartWithoutSaving()
    {
        var catalog = TodayOutfitRotationTests.Catalog(1);
        var garments = catalog.Garments.ToDictionary();
        garments["Z"] = garments["B"] with { Id = "Z" };
        catalog = catalog with { Garments = garments };
        var session = OutfitEditorSession.FromProposal(catalog, "T00", ["T00", "B", "F"], OutfitOccasion.Daily);
        foreach (var slot in session.ChangeSlots.ToArray()) session.SetChangeSelected(slot, false);
        session.SetChangeSelected(OutfitSlot.Bottoms, true);
        Assert.Equal(1, await session.ChangeSelectedAsync(CancellationToken.None));
        Assert.Contains("Z", session.IntendedIds);
        Assert.Equal(0, await session.ChangeSelectedAsync(CancellationToken.None));
        Assert.True(session.RecommendationAlternativesExhausted);
        Assert.False(session.RecommendationSearchIsPartial);
        session.RestartRecommendationAlternatives();
        Assert.False(session.RecommendationAlternativesExhausted);
        Assert.Equal(1, await session.ChangeSelectedAsync(CancellationToken.None));
        Assert.Contains("B", session.IntendedIds);
        Assert.Contains("T00", session.IntendedIds);
        Assert.Contains("F", session.IntendedIds);
        Assert.Empty(catalog.Outbox);
        Assert.Empty(catalog.WearHistory);
    }

    [Fact]
    public async Task CancelledVariationCannotEditOrSaveDraft()
    {
        var catalog = TodayOutfitRotationTests.Catalog(3);
        var session = OutfitEditorSession.FromProposal(catalog, "T00", ["T00", "B", "F"], OutfitOccasion.Daily);
        session.SelectAllChanges();
        var before = session.IntendedIds.ToArray();
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.ChangeSelectedAsync(cancel.Token));
        Assert.Equal(before, session.IntendedIds);
        Assert.Empty(catalog.Outbox);
        Assert.Empty(catalog.Outfits);
        Assert.Empty(catalog.WearHistory);
    }

    [Fact]
    public void EditorUsesExactPreferenceWithoutSavingOrWearingIt()
    {
        var catalog = TodayOutfitRotationTests.Catalog(1);
        var garments = catalog.Garments.ToDictionary(); garments["Z"] = garments["B"] with { Id = "Z" };
        var ids = new[] { "T00", "Z", "F" }; var key = OutfitPreferenceKey.Create(ids);
        catalog = catalog with { Garments = garments, OutfitPreferences = new Dictionary<string, OutfitPreferenceSnapshot>
            { [key] = new(key, ids, OutfitPreferenceValue.Like, false, 1) } };
        var session = OutfitEditorSession.Create(catalog, "T00");
        Assert.Contains("Z", session.IntendedIds);
        Assert.DoesNotContain("B", session.IntendedIds);
        Assert.Empty(catalog.Outbox);
        Assert.Empty(catalog.Outfits);
        Assert.Empty(catalog.WearHistory);
    }
}
