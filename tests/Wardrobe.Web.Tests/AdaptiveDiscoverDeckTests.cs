using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Discover;
using Wardrobe.Web.Offline;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class AdaptiveDiscoverDeckTests
{
    [Fact]
    public async Task BoundedBatchGivesEveryFeasibleAnchorAChanceBeforeOneAnchorFillsTheDeck()
    {
        // Each top alone has 25 * 3 = 75 compatible looks: enough to monopolize a 72-card batch.
        var catalog = LargeCatalog();
        var before = JsonSerializer.Serialize(catalog);

        var batch = await DiscoverDeckBuilder.BuildAsync(catalog, OutfitOccasion.Daily, new HashSet<string>(), CancellationToken.None);

        Assert.NotEmpty(batch.Cards);
        Assert.InRange(batch.Cards.Count, 4, 72);
        Assert.True(batch.IsPartial);
        Assert.Equal(new[] { "T0", "T1", "T2", "T3" }, batch.Cards
            .SelectMany(c => c.ItemIds).Where(id => id.StartsWith('T')).Distinct().Order(StringComparer.Ordinal));
        Assert.Equal(batch.Cards.Count, batch.Cards.Select(c => c.Key).Distinct().Count());
        Assert.All(batch.Cards, c => Assert.Equal(DiscoverOrigin.Generated, c.Origin));
        Assert.Equal(before, JsonSerializer.Serialize(catalog));
    }

    [Fact]
    public async Task APoolOfOneHundredCompatibleTopsProducesCardsAndCanAdvanceToUnseenAnchors()
    {
        var catalog = ManyTopsCatalog();
        var before = JsonSerializer.Serialize(catalog);

        var first = await DiscoverDeckBuilder.BuildAsync(catalog, OutfitOccasion.Daily, new HashSet<string>(), CancellationToken.None);

        Assert.InRange(first.Cards.Count, 2, 72);
        Assert.True(first.IsPartial);
        var shown = first.Cards.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        var next = await DiscoverDeckBuilder.BuildAsync(catalog, OutfitOccasion.Daily, shown, CancellationToken.None, turn: first.Cards.Count);

        Assert.NotEmpty(next.Cards);
        Assert.InRange(next.Cards.Count, 1, 72);
        Assert.DoesNotContain(next.Cards, c => shown.Contains(c.Key));
        Assert.Equal(before, JsonSerializer.Serialize(catalog));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task QuotaPartialityReflectsEligibleLooksRatherThanUninspectedQualityResults(bool tailRequiresReview)
    {
        var fixture = WebFixtures.OutfitReadyWardrobe();
        var oversized = new OutfitStyleAttributes(FootwearProfile.DressShoe, GarmentPattern.Solid, PatternPresence.Subtle, GarmentFitProfile.Oversized);
        var garments = new Dictionary<string, GarmentSnapshot>(StringComparer.Ordinal)
        {
            ["T0"] = Smart(fixture.Garments["W001"], "T0") with { StyleAttributes = oversized },
            ["T1-incompatible"] = Smart(fixture.Garments["W001"], "T1-incompatible") with { StyleProfile = GarmentStyleProfile.Training },
            ["W003"] = Smart(fixture.Garments["W003"], "W003")
        };
        foreach (var index in Enumerable.Range(0, 36))
            garments.Add($"P{index:00}", Smart(fixture.Garments["W002"], $"P{index:00}"));
        var tail = Smart(fixture.Garments["W002"], "P36");
        garments.Add("P36", tailRequiresReview ? tail with { StyleAttributes = oversized } : tail);
        var catalog = fixture with { Garments = garments };

        var batch = await DiscoverDeckBuilder.BuildAsync(catalog, OutfitOccasion.Smart, new HashSet<string>(), CancellationToken.None);

        var eligibleCount = tailRequiresReview ? 36 : 37;
        Assert.InRange(batch.Cards.Count, 36, eligibleCount);
        Assert.All(batch.Cards, c => Assert.Contains("T0", c.ItemIds));
        if (tailRequiresReview) Assert.DoesNotContain(batch.Cards, c => c.ItemIds.Contains("P36"));
        Assert.Equal(batch.Cards.Count < eligibleCount, batch.IsPartial);
    }

    [Fact]
    public async Task LaterAnchorsRecoverAllDeferredEligibleLooksWithoutLeavingAStickyPartialFlag()
    {
        var fixture = WebFixtures.OutfitReadyWardrobe();
        var garments = new Dictionary<string, GarmentSnapshot>(StringComparer.Ordinal)
        {
            ["A-layer"] = Smart(fixture.Garments["W001"], "A-layer") with { Category = "Jersey", PrimaryColor = ColorFamily.White },
            ["W002"] = Smart(fixture.Garments["W002"], "W002"),
            ["W003"] = Smart(fixture.Garments["W003"], "W003")
        };
        var tops = new[] { "B-top0", "B-top1", "B-top2", "B-top3" };
        foreach (var top in tops) garments.Add(top, Smart(fixture.Garments["W001"], top));
        for (var index = 0; index < 20; index++)
        {
            var id = $"Z-incompatible{index:00}";
            garments.Add(id, Smart(fixture.Garments["W001"], id) with { StyleProfile = GarmentStyleProfile.Training });
        }
        var catalog = fixture with { Garments = garments };
        // Four bare looks and four layered looks exhaust the eligible unique combinations.
        var expected = tops.SelectMany(top => new[]
        {
            OutfitPreferenceKey.Create([top, "W002", "W003"]),
            OutfitPreferenceKey.Create([top, "A-layer", "W002", "W003"])
        }).Order(StringComparer.Ordinal).ToArray();
        var before = JsonSerializer.Serialize(catalog);

        var batch = await DiscoverDeckBuilder.BuildAsync(catalog, OutfitOccasion.Smart, new HashSet<string>(), CancellationToken.None);

        Assert.Equal(expected, batch.Cards.Select(c => c.Key).Order(StringComparer.Ordinal));
        Assert.False(batch.IsPartial);
        Assert.Equal(before, JsonSerializer.Serialize(catalog));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SourceMixAndReviewKeepRatedAndShownLooksInTheirCorrectModeWithoutMutatingLaundry(bool reviewing)
    {
        var fixture = WebFixtures.OutfitReadyWardrobe();
        var tops = new[] { "unrated-worn", "unrated-saved", "unrated-generated", "liked-worn", "disliked-saved", "liked-generated", "shown", "rated-shown" };
        var garments = tops.ToDictionary(id => id, id => fixture.Garments["W001"] with { Id = id }, StringComparer.Ordinal);
        garments["W002"] = fixture.Garments["W002"];
        garments["W003"] = fixture.Garments["W003"];
        garments["unrated-generated"] = garments["unrated-generated"] with { Availability = Availability.Laundry };
        var preferences = new[]
        {
            Vote("liked-worn", OutfitPreferenceValue.Like), Vote("disliked-saved", OutfitPreferenceValue.Dislike),
            Vote("liked-generated", OutfitPreferenceValue.Like), Vote("rated-shown", OutfitPreferenceValue.Like)
        }.ToDictionary(p => p.Key, StringComparer.Ordinal);
        var catalog = fixture with
        {
            Garments = garments,
            WearLooks =
            [
                new(Guid.Parse("11111111-1111-1111-1111-111111111111"), new(2026, 11, 8), Ids("unrated-worn"), null, null, 1, false),
                new(Guid.Parse("22222222-2222-2222-2222-222222222222"), new(2026, 11, 7), Ids("liked-worn"), null, null, 1, false)
            ],
            Outfits = new Dictionary<string, OutfitSnapshot>
            {
                ["saved"] = new("saved", "Fixture", Ids("unrated-saved"), false, 1),
                ["rated-saved"] = new("rated-saved", "Fixture", Ids("disliked-saved"), false, 1)
            },
            OutfitPreferences = preferences
        };
        var shown = new HashSet<string>([Key("shown"), Key("rated-shown")], StringComparer.Ordinal);
        var before = JsonSerializer.Serialize(catalog);

        var batch = await DiscoverDeckBuilder.BuildAsync(catalog, OutfitOccasion.Daily, shown, CancellationToken.None, reviewing: reviewing);

        var expectedTops = reviewing
            ? new[] { "liked-worn", "disliked-saved", "liked-generated" }
            : new[] { "unrated-worn", "unrated-saved", "unrated-generated" };
        Assert.Equal(expectedTops.Select(Key), batch.Cards.Select(c => c.Key));
        Assert.Equal(new[] { DiscoverOrigin.Worn, DiscoverOrigin.Saved, DiscoverOrigin.Generated }, batch.Cards.Select(c => c.Origin));
        Assert.False(batch.IsPartial);
        Assert.Equal(before, JsonSerializer.Serialize(catalog));
    }

    [Fact]
    public async Task CancellationAtARealSearchYieldStopsWithoutReturningCardsOrChangingTheCatalog()
    {
        var catalog = ManyTopsCatalog();
        var before = JsonSerializer.Serialize(catalog);
        using var cancellation = new CancellationTokenSource();
        var searchContext = new QueuedSearchContext();
        var previousContext = SynchronizationContext.Current;
        Task<DiscoverDeckBatch> running;
        try
        {
            SynchronizationContext.SetSynchronizationContext(searchContext);
            running = DiscoverDeckBuilder.BuildAsync(catalog, OutfitOccasion.Daily, new HashSet<string>(), cancellation.Token);
            Assert.False(running.IsCompleted);
            Assert.True(searchContext.PendingCount > 0, "Search must yield control before returning the deck.");
            cancellation.Cancel();
            Assert.True(searchContext.ResumeOne(), "A real search continuation must be waiting to resume.");
            Assert.True(running.IsCompleted,
                "The first resumed search continuation must finish the batch; cancellation in a later Add is insufficient.");
        }
        finally
        {
            cancellation.Cancel();
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);

        Assert.Equal(before, JsonSerializer.Serialize(catalog));
    }

    private static LocalWardrobeState ManyTopsCatalog()
    {
        var fixture = WebFixtures.OutfitReadyWardrobe();
        var garments = Enumerable.Range(0, 100).ToDictionary(index => $"T{index:000}",
            index => fixture.Garments["W001"] with { Id = $"T{index:000}" }, StringComparer.Ordinal);
        garments["W002"] = fixture.Garments["W002"];
        garments["W003"] = fixture.Garments["W003"];
        return fixture with { Garments = garments };
    }

    private static GarmentSnapshot Smart(GarmentSnapshot template, string id)
        => template with
        {
            Id = id,
            StyleProfile = GarmentStyleProfile.SmartCasual,
            PrimaryColor = template.Category == "Camisa" ? ColorFamily.Navy : ColorFamily.White,
            StyleAttributes = new(FootwearProfile.DressShoe, GarmentPattern.Solid, PatternPresence.Subtle, GarmentFitProfile.Regular)
        };

    private static LocalWardrobeState LargeCatalog()
    {
        var fixture = WebFixtures.OutfitReadyWardrobe();
        var garments = new Dictionary<string, GarmentSnapshot>(StringComparer.Ordinal);
        foreach (var i in Enumerable.Range(0, 4))
            garments.Add($"T{i}", fixture.Garments["W001"] with { Id = $"T{i}" });
        foreach (var i in Enumerable.Range(0, 25))
            garments.Add($"P{i:00}", fixture.Garments["W002"] with { Id = $"P{i:00}" });
        foreach (var i in Enumerable.Range(0, 3))
            garments.Add($"S{i}", fixture.Garments["W003"] with { Id = $"S{i}" });
        return fixture with { Garments = garments };
    }

    private static string[] Ids(string top) => [top, "W002", "W003"];
    private static string Key(string top) => OutfitPreferenceKey.Create(Ids(top));
    private static OutfitPreferenceSnapshot Vote(string top, OutfitPreferenceValue value)
        => new(Key(top), Ids(top), value, false, 1);

    private sealed class QueuedSearchContext : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _callbacks = new();
        public int PendingCount => _callbacks.Count;
        public override void Post(SendOrPostCallback callback, object? state) => _callbacks.Enqueue((callback, state));
        public bool ResumeOne()
        {
            if (!_callbacks.TryDequeue(out var work)) return false;
            work.Callback(work.State);
            return true;
        }
    }
}
