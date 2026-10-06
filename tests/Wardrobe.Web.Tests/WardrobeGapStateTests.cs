using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.Tests.Fakes;
using Wardrobe.Web.Today;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class WardrobeGapStateTests
{
    internal static LocalWardrobeState UsefulCatalog()
    {
        var source = WebFixtures.EditingWardrobe();
        var garments = new Dictionary<string, GarmentSnapshot>();
        foreach (var (id, category, color) in new[]
        {
            ("W001", "Camisa", ColorFamily.Navy), ("W004", "Camisa", ColorFamily.Blue),
            ("W002", "Chino", ColorFamily.Beige), ("W003", "Zapatos", ColorFamily.White)
        })
            garments[id] = source.Garments[id] with
            {
                Category = category, PrimaryColor = color, Colors = color.ToString(),
                StyleProfile = GarmentStyleProfile.SmartCasual, Condition = Condition.Good, Photos = []
            };
        return source with { Garments = garments };
    }

    [Fact]
    public async Task OldGenerationCannotPublishAfterOccasionOrCatalogChange()
    {
        var local = new FakeLocalWardrobeStore(); var catalog = UsefulCatalog();
        await local.SaveSnapshotAsync(catalog, default);
        using var state = new WardrobeGapState(local);
        var first = state.AnalyzeAsync(catalog, OutfitOccasion.Daily, default);
        Assert.False(first.IsCompleted);
        await state.AnalyzeAsync(catalog, OutfitOccasion.Sport, default);
        await first;
        Assert.Empty(state.Result!.Ideas);
        await state.AnalyzeAsync(catalog, OutfitOccasion.Daily, default);
        Assert.NotEmpty(state.Result!.Ideas);
        var pending = state.AnalyzeAsync(catalog, OutfitOccasion.Daily, default);
        await local.ClearForSignOutAsync(default);
        state.Reset(); await pending;
        Assert.Null(state.Result); Assert.False(state.IsBusy);
    }

    [Theory]
    [InlineData("version")]
    [InlineData("color")]
    [InlineData("availability")]
    [InlineData("deleted")]
    public async Task ChangedOrDeletedWitnessRequiresReanalysis(string change)
    {
        var local = new FakeLocalWardrobeStore(); var catalog = UsefulCatalog();
        await local.SaveSnapshotAsync(catalog, default);
        using var state = new WardrobeGapState(local);
        await state.AnalyzeAsync(catalog, OutfitOccasion.Daily, default);
        var idea = state.Result!.Ideas[0]; var example = idea.Examples[0];
        Assert.True(await state.ValidateExampleAsync(idea, example, default));
        var id = example.ItemIds[0]; var garments = catalog.Garments.ToDictionary();
        garments[id] = change switch
        {
            "version" => garments[id] with { Version = garments[id].Version + 1 },
            "color" => garments[id] with { PrimaryColor = ColorFamily.Red },
            "availability" => garments[id] with { Availability = Availability.Laundry },
            _ => garments[id] with { IsDeleted = true }
        };
        await local.SaveSnapshotAsync(catalog with { Garments = garments }, default);
        Assert.False(await state.ValidateExampleAsync(idea, example, default));
        Assert.Null(state.Result);
    }

    [Fact]
    public async Task YieldsBetweenSearchesAndCancels()
    {
        var local = new FakeLocalWardrobeStore(); var catalog = UsefulCatalog();
        var garments = catalog.Garments.ToDictionary();
        for (var n = 0; n < 996; n++) garments[$"EX{n}"] = garments["W001"] with { Id = $"EX{n}" };
        catalog = catalog with { Garments = garments };
        await local.SaveSnapshotAsync(catalog, default);
        using var state = new WardrobeGapState(local); using var cancel = new CancellationTokenSource();
        var running = state.AnalyzeAsync(catalog, OutfitOccasion.Daily, cancel.Token);
        Assert.False(running.IsCompleted);
        await Task.Yield(); cancel.Cancel(); await running;
        Assert.Null(state.Result); Assert.False(state.IsBusy);
    }

    [Fact]
    public async Task HiddenIdeasOnlyLiveInSession()
    {
        var local = new FakeLocalWardrobeStore(); var catalog = UsefulCatalog();
        await local.SaveSnapshotAsync(catalog, default); var original = local.RawJson;
        using var state = new WardrobeGapState(local);
        await state.AnalyzeAsync(catalog, OutfitOccasion.Daily, default);
        var key = state.Result!.Ideas[0].Key;
        state.Hide(key); Assert.True(state.IsHidden(key));
        Assert.Equal(original, local.RawJson);
        state.Reset(); Assert.False(state.IsHidden(key));
        await state.AnalyzeAsync(catalog, OutfitOccasion.Daily, default); state.Hide(key);
        catalog = catalog with { DeviceId = Guid.NewGuid() };
        await local.SaveSnapshotAsync(catalog, default);
        await state.AnalyzeAsync(catalog, OutfitOccasion.Daily, default);
        Assert.False(state.IsHidden(key)); Assert.Empty(catalog.Outbox);
    }

    [Fact]
    public async Task UntrustedCatalogAndLateLocalEditCannotPublish()
    {
        var local = new FakeLocalWardrobeStore(); var catalog = UsefulCatalog();
        await local.SaveSnapshotAsync(catalog, default);
        using var state = new WardrobeGapState(local);
        var running = state.AnalyzeAsync(catalog, OutfitOccasion.Daily, default);
        await local.SaveSnapshotAsync(catalog with { IsOfflineEligible = false }, default);
        await running;
        Assert.Null(state.Result);
        await state.AnalyzeAsync(LocalWardrobeState.Empty, OutfitOccasion.Daily, default);
        Assert.Null(state.Result);
    }
}
