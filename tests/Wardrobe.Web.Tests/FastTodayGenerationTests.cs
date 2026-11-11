using System.Text.Json;
using Wardrobe.Domain;
using Wardrobe.Today;
using Wardrobe.Today.Models;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class FastTodayGenerationTests
{
    private static readonly DateOnly Day = new(2026, 11, 10);
    private static readonly DateTimeOffset Now = new(2026, 11, 10, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task DefaultPreviewReturnsThreePartialIdeasWhileExplicitLargerBudgetCanExhaustTheCatalog()
    {
        var catalog = Catalog(20, 30, 30);

        var preview = await Generate(new(), catalog);
        var exhaustive = await Generate(new(50000), catalog);

        Assert.Equal(3, preview.Proposals.Count);
        Assert.True(preview.IsPartial);
        Assert.False(exhaustive.IsPartial);
        Assert.Equal(3, exhaustive.Proposals.Count);
        AssertComplete(preview, catalog);
    }

    [Fact]
    public async Task BoundedNoveltySearchGivesOtherAnchorsAProductiveShare()
    {
        var catalog = Catalog(3, 30, 30);

        var batch = await Generate(new(1500), catalog);

        Assert.Equal(3, batch.Proposals.Count);
        Assert.Equal(new[] { "T000", "T001", "T002" }, batch.Proposals.Select(p => p.BaseId).Order());
        Assert.True(batch.IsPartial);
        AssertComplete(batch, catalog);
    }

    [Fact]
    public async Task ProductiveQuotaIncludesLearningMetadataHistoryPreferencesAndWornLookSetup()
    {
        var catalog = Catalog(20, 30, 30) with
        {
            History = Enumerable.Range(0, 100).Select(i => new WearEntry("B000", Day.AddDays(-i - 1))).ToArray(),
            Preferences = Enumerable.Range(0, 100).Select(_ => Vote(["T000"]) with { Value = OutfitPreferenceValue.Dislike }).ToArray(),
            WornLooks = Enumerable.Range(0, 100).Select(_ => Worn(["T000", "B000", "S000"], Day.AddDays(1))).ToArray()
        };

        var batch = await Generate(new(6000), catalog);

        Assert.Equal(3, batch.Proposals.Count);
        Assert.True(batch.IsPartial);
        AssertComplete(batch, catalog);
    }

    [Fact]
    public async Task DefaultPreviewReachesCompatibleBottomBeyondOversizedFirstBottom()
    {
        var catalog = Catalog(20, 30, 30);
        foreach (var item in catalog.Garments.Where(i => i.Category == "Camisa" || i.Id == "B000"))
            item.StyleAttributes = OutfitStyleAttributes.Unknown with { Fit = GarmentFitProfile.Oversized };
        catalog.Garments.Single(i => i.Id == "B001").StyleAttributes =
            OutfitStyleAttributes.Unknown with { Fit = GarmentFitProfile.Regular };

        var batch = await Generate(new(), catalog);

        Assert.Equal(3, batch.Proposals.Count);
        Assert.All(batch.Proposals, p => Assert.DoesNotContain("B000", p.ItemIds));
        Assert.True(batch.IsPartial);
        AssertComplete(batch, catalog);
    }

    [Fact]
    public async Task UnproductiveLayerAnchorsCannotConsumeTheWholeAutomaticPreview()
    {
        var catalog = Catalog(28, 18, 14);
        catalog = catalog with { Garments = catalog.Garments.Concat(
            Enumerable.Range(0, 12).Select(i => Item($"M{i:000}", "Jersey")))
            .Concat(Enumerable.Range(0, 8).Select(i => Item($"O{i:000}", "Chaqueta"))).ToArray() };

        var batch = await Generate(new(), catalog);

        Assert.Equal(3, batch.Proposals.Count);
        Assert.All(batch.Proposals, p => Assert.StartsWith("T", p.BaseId));
        AssertComplete(batch, catalog);
    }

    [Fact]
    public async Task AutomaticPreviewContinuesToLaterAnchorsWhenEarlyLooksNeedReview()
    {
        var catalog = Catalog(20, 30, 30);
        foreach (var item in catalog.Garments.Where(i => i.Category == "Chino" ||
                     i.Category == "Camisa" && StringComparer.Ordinal.Compare(i.Id, "T004") < 0))
            item.StyleAttributes = OutfitStyleAttributes.Unknown with { Fit = GarmentFitProfile.Oversized };
        foreach (var item in catalog.Garments.Where(i => i.Category == "Camisa" &&
                     StringComparer.Ordinal.Compare(i.Id, "T004") >= 0))
            item.StyleAttributes = OutfitStyleAttributes.Unknown with { Fit = GarmentFitProfile.Regular };

        var batch = await Generate(new(), catalog);

        Assert.Equal(3, batch.Proposals.Count);
        Assert.All(batch.Proposals, p => Assert.True(StringComparer.Ordinal.Compare(p.BaseId, "T004") >= 0));
        AssertComplete(batch, catalog);
    }

    [Fact]
    public async Task AutomaticQualityFallbackExploresBeyondTwoReviewTierBottoms()
    {
        var catalog = Catalog(20, 30, 30);
        foreach (var item in catalog.Garments.Where(i => i.Category == "Camisa" || i.Id is "B000" or "B001"))
            item.StyleAttributes = OutfitStyleAttributes.Unknown with { Fit = GarmentFitProfile.Oversized };
        catalog.Garments.Single(i => i.Id == "B002").StyleAttributes =
            OutfitStyleAttributes.Unknown with { Fit = GarmentFitProfile.Regular };

        var batch = await Generate(new(), catalog);

        Assert.Equal(3, batch.Proposals.Count);
        Assert.All(batch.Proposals, p => Assert.DoesNotContain(p.ItemIds, id => id is "B000" or "B001"));
        AssertComplete(batch, catalog);
    }

    [Fact]
    public async Task AutomaticQualityFallbackRevisitsATruncatedFinalAnchor()
    {
        var catalog = Catalog(1, 30, 30);
        foreach (var item in catalog.Garments.Where(i => i.Category != "Zapatos" && i.Id != "B029"))
            item.StyleAttributes = OutfitStyleAttributes.Unknown with { Fit = GarmentFitProfile.Oversized };
        catalog.Garments.Single(i => i.Id == "B029").StyleAttributes =
            OutfitStyleAttributes.Unknown with { Fit = GarmentFitProfile.Regular };

        var batch = await Generate(new(), catalog);

        Assert.Equal(3, batch.Proposals.Count);
        Assert.All(batch.Proposals, p => Assert.Contains("B029", p.ItemIds));
        AssertComplete(batch, catalog);
    }

    [Theory]
    [InlineData(50, 50)]
    [InlineData(100, 195)]
    public async Task AutomaticQualityFallbackLeavesRoomForLaterUnsearchedAnchors(int bottoms, int shoes)
    {
        var catalog = Catalog(5, bottoms, shoes);
        foreach (var item in catalog.Garments.Where(i => i.Category != "Zapatos" && i.Id != "T004"))
            item.StyleAttributes = OutfitStyleAttributes.Unknown with { Fit = GarmentFitProfile.Oversized };
        catalog.Garments.Single(i => i.Id == "T004").StyleAttributes =
            OutfitStyleAttributes.Unknown with { Fit = GarmentFitProfile.Regular };

        var batch = await Generate(new(), catalog);

        Assert.Equal(3, batch.Proposals.Count);
        Assert.All(batch.Proposals, p => Assert.Equal("T004", p.BaseId));
        AssertComplete(batch, catalog);
    }

    [Fact]
    public async Task LongHistoryPreservesLatestWearRotationWithoutConsumingNoveltyBudget()
    {
        var catalog = Catalog(20, 30, 30) with
        {
            History = Enumerable.Range(0, 5760).Select(i => new WearEntry("T000", Day.AddDays(-1 - i % 96)))
                .Append(new("T001", Day.AddDays(1))).ToArray()
        };
        var before = JsonSerializer.Serialize(catalog);
        var compact = catalog with { History = [new("T000", Day.AddDays(-1))] };

        var batch = await Generate(new(), catalog);
        var expected = await Generate(new(), compact);

        Assert.Equal(3, batch.Proposals.Count);
        Assert.DoesNotContain("T000", batch.Proposals[0].ItemIds);
        Assert.Equal(expected.Proposals.Select(p => p.Key), batch.Proposals.Select(p => p.Key));
        Assert.Equal(before, JsonSerializer.Serialize(catalog));
        AssertComplete(batch, catalog);
    }

    [Fact]
    public async Task DuplicatePreferenceRowsUseLatestValueWithoutConsumingNoveltyBudget()
    {
        string[] ids = ["T000", "B000", "S000"];
        var latest = Vote(ids) with { Value = OutfitPreferenceValue.Dislike };
        var catalog = Catalog(20, 30, 30) with
        {
            Preferences = Enumerable.Repeat(Vote(ids, true), 6000).Append(latest).ToArray()
        };

        var batch = await Generate(new(), catalog);
        var expected = await Generate(new(), catalog with { Preferences = [latest] });

        Assert.Equal(3, batch.Proposals.Count);
        Assert.DoesNotContain(batch.Proposals, p => p.ItemIds.Order().SequenceEqual(ids.Order()));
        Assert.Equal(expected.Proposals.Select(p => p.Key), batch.Proposals.Select(p => p.Key));
        AssertComplete(batch, catalog);
    }

    [Fact]
    public async Task AutomaticPreviewAllowsLinearSetupForLargeCatalogWhileExplicitTinyBudgetRemainsStrict()
    {
        var catalog = Catalog(20, 990, 990);

        var automatic = await Generate(new(), catalog);
        var tiny = await Generate(new(1), catalog);

        Assert.Equal(3, automatic.Proposals.Count);
        Assert.True(automatic.IsPartial);
        AssertComplete(automatic, catalog);
        Assert.Empty(tiny.Proposals);
        Assert.True(tiny.IsPartial);
    }

    [Fact]
    public async Task RepeatedWornSeedsYieldInBoundedRawChunksSoTheViewCanCancel()
    {
        var look = Worn(["T000", "B000", "S000"], Day.AddDays(-1));
        var observed = new ObservedLooks(Enumerable.Repeat(look, 1000).ToArray());
        var catalog = Catalog(1, 1, 1) with { WornLooks = observed };
        using var cancellation = new CancellationTokenSource();
        var context = new PausedContext();
        var previous = SynchronizationContext.Current;
        Task<TodayOutfitBatch> pending;
        try
        {
            SynchronizationContext.SetSynchronizationContext(context);
            pending = new TodayOutfitService(1).GenerateBatchAsync(catalog, TodayClimateContext.Empty,
                Day, OutfitOccasion.Smart, Now, cancellation.Token);
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
        var yielded = !pending.IsCompleted;
        if (yielded) await context.Posted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var readBeforeCancellation = observed.ReadCount;
        cancellation.Cancel();
        context.Resume();

        Assert.True(yielded, "Raw seed preparation must yield before completing the request.");
        Assert.InRange(readBeforeCancellation, 1, 256);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }

    [Fact]
    public async Task DuplicateWornSeedsRetainRealDateEvidenceWithoutInventingExtraLooks()
    {
        var actual = Enumerable.Range(1, 3).Select(i => Worn(["T000", "B000", "S000"], Day.AddDays(-i))).ToArray();
        var catalog = Catalog(2, 2, 2) with { WornLooks = Enumerable.Range(0, 1000).Select(i => actual[i % 3]).ToArray() };

        var duplicated = await Generate(new(1), catalog);
        var compact = await Generate(new(1), catalog with { WornLooks = actual });

        Assert.Equal(new[] { "B000", "S000", "T000" }, Assert.Single(duplicated.Proposals).ItemIds);
        Assert.Equal(Assert.Single(compact.Proposals).Reason, duplicated.Proposals[0].Reason);
        Assert.True(duplicated.IsPartial);
        AssertComplete(duplicated, catalog);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LexicallyLatePositiveLookSurvivesEvenWhenNoveltyBudgetCannotStart(bool superLike)
    {
        string[] known = ["T019", "B029", "S029"];
        var catalog = Catalog(20, 30, 30) with { Preferences = [Vote(known, superLike)] };
        var before = JsonSerializer.Serialize(catalog);

        var batch = await Generate(new(1), catalog);

        Assert.Equal(known.Order(), Assert.Single(batch.Proposals).ItemIds);
        Assert.Contains(superLike ? "superlike" : "gustado", batch.Proposals[0].Reason);
        Assert.True(batch.IsPartial);
        Assert.Equal(before, JsonSerializer.Serialize(catalog));
        AssertComplete(batch, catalog);
    }

    [Fact]
    public async Task LexicallyLateConfirmedWornLookSurvivesWithoutAnExplicitVote()
    {
        string[] known = ["T019", "B029", "S029"];
        var catalog = Catalog(20, 30, 30) with { WornLooks = [Worn(known, Day.AddDays(-1))] };

        var batch = await Generate(new(1), catalog);

        Assert.Equal(known.Order(), Assert.Single(batch.Proposals).ItemIds);
        Assert.Contains("Ya has utilizado", batch.Proposals[0].Reason);
        Assert.True(batch.IsPartial);
        AssertComplete(batch, catalog);
    }

    [Fact]
    public async Task KnownSeedDoesNotReplaceUndisplayedCompatibleAlternatives()
    {
        string[] known = ["T002", "B029", "S029"];
        var catalog = Catalog(3, 30, 30) with { Preferences = [Vote(known, true)] };

        var batch = await Generate(new(1500), catalog);

        Assert.Equal(3, batch.Proposals.Count);
        Assert.Equal(known.Order(), batch.Proposals[0].ItemIds);
        Assert.Equal(2, batch.Proposals.Count(p => !p.ItemIds.Order().SequenceEqual(known.Order())));
        Assert.Equal(3, batch.Proposals.Select(p => p.Key).Distinct().Count());
        Assert.True(batch.IsPartial);
        AssertComplete(batch, catalog);
    }

    [Theory]
    [InlineData("laundry")]
    [InlineData("style")]
    [InlineData("palette")]
    [InlineData("incomplete")]
    [InlineData("cold-shorts")]
    [InlineData("hot-layer")]
    public async Task PositiveSeedsCannotBypassCurrentOutfitConstraints(string problem)
    {
        var catalog = Catalog(1, 1, 1);
        var pieces = catalog.Garments.ToList();
        var climate = TodayClimateContext.Empty;
        if (problem == "laundry") pieces[1].Availability = Availability.Laundry;
        if (problem == "style") pieces[1].SetStyleProfile(GarmentStyleProfile.Training);
        if (problem == "palette") pieces[1].PrimaryColor = ColorFamily.Mustard;
        if (problem == "incomplete") pieces.RemoveAt(2);
        if (problem == "cold-shorts")
        {
            pieces[1].SetCategory("Short deportivo");
            pieces.Add(Item("C", "Chaqueta"));
            climate = new(ThermalBand.Cold, false, false, false, false);
        }
        if (problem == "hot-layer")
        {
            pieces.Add(Item("C", "Chaqueta"));
            climate = new(ThermalBand.Hot, false, false, false, false);
        }
        catalog = catalog with { Garments = pieces, Preferences = [Vote(pieces.Select(p => p.Id).ToArray(), true)] };

        var batch = await new TodayOutfitService(1).GenerateBatchAsync(catalog, climate, Day, OutfitOccasion.Smart, Now, default);

        Assert.Empty(batch.Proposals);
        Assert.True(batch.IsPartial);
    }

    [Fact]
    public async Task LatestDislikeAndFutureWearDoNotBecomePositiveSeeds()
    {
        string[] ids = ["T000", "B000", "S000"];
        var catalog = Catalog(1, 1, 1) with
        {
            Preferences = [Vote(ids, true), Vote(ids) with { Value = OutfitPreferenceValue.Dislike }],
            WornLooks = [Worn(ids, Day.AddDays(1))]
        };

        var batch = await Generate(new(1), catalog);

        Assert.Empty(batch.Proposals);
        Assert.True(batch.IsPartial);
    }

    [Fact]
    public async Task ForecastLearningMetadataCannotRestoreASeedMissingFromAvailableForecastGarments()
    {
        var actual = Catalog(2, 1, 1);
        var forecast = actual with
        {
            Garments = actual.Garments.Where(i => i.Id != "T001").ToArray(),
            LearningWardrobe = actual.Garments,
            Preferences = [Vote(["T001", "B000", "S000"], true)]
        };

        var batch = await Generate(new(1000), forecast);

        Assert.NotEmpty(batch.Proposals);
        Assert.All(batch.Proposals, p => Assert.DoesNotContain("T001", p.ItemIds));
        AssertComplete(batch, forecast);
    }

    [Fact]
    public async Task SeededSavedOutfitDoesNotMakeAnUnsearchedCatalogExhaustive()
    {
        var catalog = Catalog(1, 1, 1) with { SavedOutfits = [new("saved", ["T000", "B000", "S000"])] };

        var batch = await Generate(new(1), catalog);

        Assert.Equal("saved", Assert.Single(batch.Proposals).SourceOutfitId);
        Assert.True(batch.IsPartial);
        AssertComplete(batch, catalog);
    }

    [Fact]
    public async Task CancellationIsHonoredBeforeKnownSeedsCanBePublished()
    {
        var catalog = Catalog(1, 1, 1) with { Preferences = [Vote(["T000", "B000", "S000"], true)] };
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new TodayOutfitService().GenerateBatchAsync(
            catalog, TodayClimateContext.Empty, Day, OutfitOccasion.Smart, Now, cancellation.Token));
    }

    private static Task<TodayOutfitBatch> Generate(TodayOutfitService service, TodayCatalogInput catalog)
        => service.GenerateBatchAsync(catalog, TodayClimateContext.Empty, Day, OutfitOccasion.Smart, Now, default);

    private static TodayCatalogInput Catalog(int tops, int bottoms, int shoes)
        => new(Guid.Empty, "fast-today", Enumerable.Range(0, tops).Select(i => Item($"T{i:000}", "Camisa"))
            .Concat(Enumerable.Range(0, bottoms).Select(i => Item($"B{i:000}", "Chino")))
            .Concat(Enumerable.Range(0, shoes).Select(i => Item($"S{i:000}", "Zapatos"))).ToArray(), []);

    private static ClothingItem Item(string id, string category)
    {
        var item = ClothingItem.Create(id, category);
        item.SetStyleProfile(GarmentStyleProfile.SmartCasual);
        item.PrimaryColor = category == "Camisa" ? ColorFamily.Navy : ColorFamily.White;
        item.SleeveLength = SleeveLength.Short;
        return item;
    }

    private static OutfitPreference Vote(string[] ids, bool superLike = false)
        => new(OutfitPreferenceKey.Create(ids), ids, OutfitPreferenceValue.Like) { IsSuperLike = superLike };

    private static WearLookEntry Worn(string[] ids, DateOnly day)
        => new(Guid.Parse("11111111-1111-1111-1111-111111111111"), day, ids, null, null);

    private sealed class ObservedLooks(WearLookEntry[] looks) : IReadOnlyList<WearLookEntry>
    {
        public int ReadCount { get; private set; }
        public int Count => looks.Length;
        public WearLookEntry this[int index] { get { ReadCount++; return looks[index]; } }
        public IEnumerator<WearLookEntry> GetEnumerator()
        {
            foreach (var look in looks) { ReadCount++; yield return look; }
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class PausedContext : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _pending = new();
        public TaskCompletionSource Posted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override void Post(SendOrPostCallback callback, object? state)
        {
            _pending.Enqueue((callback, state));
            Posted.TrySetResult();
        }
        public void Resume()
        {
            while (_pending.TryDequeue(out var continuation)) continuation.Callback(continuation.State);
        }
    }

    private static void AssertComplete(TodayOutfitBatch batch, TodayCatalogInput catalog)
    {
        var byId = catalog.Garments.ToDictionary(i => i.Id);
        Assert.All(batch.Proposals, p =>
        {
            Assert.Contains(p.BaseId, p.ItemIds);
            Assert.All(p.ItemIds, id => Assert.Equal(Availability.Available, byId[id].Availability));
            Assert.Equal(RecommendationTier.Compatible, p.Evaluation!.Tier);
            Assert.Contains(p.ItemIds, id => OutfitSlots.Resolve(byId[id].Category) == OutfitSlot.Base);
            Assert.Contains(p.ItemIds, id => OutfitSlots.Resolve(byId[id].Category) == OutfitSlot.Bottoms);
            Assert.Contains(p.ItemIds, id => OutfitSlots.Resolve(byId[id].Category) == OutfitSlot.Footwear);
        });
    }
}
