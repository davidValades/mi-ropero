using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class UnrankedRecommendationSearchTests
{
    private static readonly DateOnly Day = new(2026, 11, 10);
    private static readonly DateTimeOffset Now = new(2026, 11, 10, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(50000, false, true)]
    [InlineData(24, true, true)]
    [InlineData(50000, false, false)]
    [InlineData(24, true, false)]
    public async Task RankedAndUnrankedPreserveCandidatesEvaluationsAndSearchAccounting(int budget, bool partial, bool asynchronous)
    {
        var request = Request();
        var ranked = await Search(request, new(budget, RankCandidates: true), asynchronous);
        var unranked = await Search(request, new(budget, RankCandidates: false), asynchronous);

        var expectedKeys = partial ? new[] { "A|S|T" } : new[] { "A|S|T", "S|T|Z" };
        Assert.Equal(expectedKeys, ranked.Candidates.Select(Canonical).Order(StringComparer.Ordinal));
        Assert.Equal(expectedKeys, unranked.Candidates.Select(Canonical).Order(StringComparer.Ordinal));
        Assert.Equal(partial, ranked.IsPartial);
        Assert.Equal(ranked.IsPartial, unranked.IsPartial);
        Assert.Equal(!partial, ranked.IsExhausted);
        Assert.Equal(ranked.IsExhausted, unranked.IsExhausted);
        Assert.InRange(ranked.VisitedNodes, 1, budget);
        Assert.Equal(ranked.VisitedNodes, unranked.VisitedNodes);
        if (partial) Assert.Equal(budget, unranked.VisitedNodes);
        foreach (var candidate in ranked.Candidates)
            AssertCandidateData(candidate, Assert.Single(unranked.Candidates, other => Canonical(other) == Canonical(candidate)));

        var rankedDraft = Assert.IsType<OutfitSearchResult>(ranked.PartialOutfit);
        var unrankedDraft = Assert.IsType<OutfitSearchResult>(unranked.PartialOutfit);
        Assert.Equal("A|T", Canonical(unrankedDraft));
        Assert.Equal(new[] { OutfitSlot.Footwear }, unrankedDraft.Outfit.MissingGroups);
        AssertCandidateData(rankedDraft, unrankedDraft);
        Assert.Equal(rankedDraft.Explanation, unrankedDraft.Explanation);
    }

    [Fact]
    public async Task DefaultOptionsKeepRankedPersonalizedResults()
    {
        var request = Request();
        var defaults = await RecommendationSearch.FindAsync(request, new(), default);
        var explicitRanking = await RecommendationSearch.FindAsync(request, new(RankCandidates: true), default);

        Assert.Equal(new[] { "S|T|Z", "A|S|T" }, defaults.Candidates.Select(Canonical));
        Assert.Equal(defaults.Candidates.Select(Canonical), explicitRanking.Candidates.Select(Canonical));
        Assert.Contains("superlike", defaults.Candidates[0].Explanation);
        Assert.Contains("Ya has utilizado", defaults.Candidates[1].Explanation);
        Assert.Equal(defaults.Candidates.Select(c => c.Explanation), explicitRanking.Candidates.Select(c => c.Explanation));
        Assert.Equal(defaults.VisitedNodes, explicitRanking.VisitedNodes);
        Assert.False(defaults.IsPartial);
        Assert.True(defaults.IsExhausted);
    }

    [Fact]
    public async Task UnrankedKeepsKnownVotedAndWornCandidatesWithoutPersonalizedExplanations()
    {
        var result = await RecommendationSearch.FindAsync(Request(), new(RankCandidates: false), default);

        Assert.Equal(new[] { "A|S|T", "S|T|Z" }, result.Candidates.Select(Canonical).Order(StringComparer.Ordinal));
        var voted = Assert.Single(result.Candidates, c => Canonical(c) == "S|T|Z");
        var worn = Assert.Single(result.Candidates, c => Canonical(c) == "A|S|T");
        Assert.Equal(RecommendationTier.Compatible, voted.Evaluation!.Tier);
        Assert.Equal(RecommendationTier.NeedsReview, worn.Evaluation!.Tier);
        Assert.Equal("Prendas coherentes con la ocasión y la armonía elegida.", voted.Explanation);
        Assert.DoesNotContain("superlike", voted.Explanation);
        Assert.DoesNotContain("Ya has utilizado", worn.Explanation);
        Assert.All(result.Candidates, candidate => Assert.True(candidate.Outfit.IsComplete));
    }

    [Fact]
    public async Task UnrankedStillRejectsUnavailableStyleAndPaletteMismatches()
    {
        var request = Request();
        var laundry = Item("L", "Chino");
        laundry.Availability = Availability.Laundry;
        var sport = Item("X", "Chino");
        sport.SetStyleProfile(GarmentStyleProfile.Training);
        var accent = Item("C", "Chino");
        accent.PrimaryColor = ColorFamily.Mustard;
        var clothes = request.Wardrobe.Concat(new[] { laundry, sport, accent }).ToArray();
        request = request with { Wardrobe = clothes, Context = request.Context with { LearningWardrobe = clothes } };

        var result = await RecommendationSearch.FindAsync(request, new(RankCandidates: false), default);

        Assert.Equal(new[] { "A|S|T", "S|T|Z" }, result.Candidates.Select(Canonical).Order(StringComparer.Ordinal));
        Assert.All(result.Candidates, candidate =>
        {
            Assert.True(candidate.Outfit.IsComplete);
            Assert.True(candidate.PaletteAvailable);
            Assert.DoesNotContain(candidate.Outfit.Items, item => item.Id is "L" or "X" or "C");
        });
        Assert.Equal(Availability.Laundry, laundry.Availability);
    }

    [Fact]
    public async Task UnrankedHonorsAlreadyCancelledToken()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RecommendationSearch.FindAsync(
            Request(), new(RankCandidates: false), cancellation.Token));
    }

    [Fact]
    public async Task UnrankedHonorsCancellationAtThePostTraversalYield()
    {
        using var cancellation = new CancellationTokenSource();
        var context = new CancelOnPostContext(cancellation);
        var previous = SynchronizationContext.Current;
        Task<RecommendationSearchResult> pending;
        try
        {
            SynchronizationContext.SetSynchronizationContext(context);
            // No periodic yield can occur in this small search: the first post is after traversal.
            pending = RecommendationSearch.FindAsync(Request(), new(50000, int.MaxValue, RankCandidates: false), cancellation.Token);
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.True(context.Posted);
    }

    private static Task<RecommendationSearchResult> Search(RecommendationSearchRequest request,
        RecommendationSearchOptions options, bool asynchronous)
        => asynchronous ? RecommendationSearch.FindAsync(request, options, default)
            : Task.FromResult(RecommendationSearch.Find(request, options));

    private static RecommendationSearchRequest Request()
    {
        var shirt = Item("T", "Camisa");
        var first = Item("A", "Chino");
        var liked = Item("Z", "Chino");
        shirt.StyleAttributes = OutfitStyleAttributes.Unknown with { Fit = GarmentFitProfile.Oversized };
        first.StyleAttributes = OutfitStyleAttributes.Unknown with { Fit = GarmentFitProfile.Oversized };
        liked.StyleAttributes = OutfitStyleAttributes.Unknown with { Fit = GarmentFitProfile.Regular };
        ClothingItem[] clothes = [shirt, first, liked, Item("S", "Zapatos")];
        string[] votedIds = ["T", "Z", "S"];
        var context = new RecommendationContext(Day, Now, [new("T", Day.AddDays(-1))],
            [new(OutfitPreferenceKey.Create(votedIds), votedIds, OutfitPreferenceValue.Like) { IsSuperLike = true }])
        {
            LearningWardrobe = clothes,
            WornLooks = [new(Guid.Parse("11111111-1111-1111-1111-111111111111"), Day.AddDays(-2), ["T", "A", "S"], null, null)]
        };
        return new(shirt, clothes, new(OutfitOccasion.Smart, PaletteIntent.Balanced, shirt.Id), context,
            [shirt.Id], [], new HashSet<string>(), false, false);
    }

    private static ClothingItem Item(string id, string category)
        => StyleFixtures.Item(id, category, GarmentStyleProfile.SmartCasual,
            category == "Camisa" ? ColorFamily.Navy : ColorFamily.White);

    private static string Canonical(OutfitSearchResult candidate)
        => string.Join("|", candidate.Outfit.Items.Select(item => item.Id).Order(StringComparer.Ordinal));

    private static void AssertCandidateData(OutfitSearchResult expected, OutfitSearchResult actual)
    {
        Assert.Equal(Canonical(expected), Canonical(actual));
        Assert.Equal(expected.Outfit.MissingGroups.ToArray(), actual.Outfit.MissingGroups.ToArray());
        Assert.Equal(expected.PaletteAvailable, actual.PaletteAvailable);
        Assert.Equal(expected.CandidateRepresentatives, actual.CandidateRepresentatives);
        var expectedEvaluation = Assert.IsType<OutfitQualityEvaluation>(expected.Evaluation);
        var actualEvaluation = Assert.IsType<OutfitQualityEvaluation>(actual.Evaluation);
        Assert.Equal(expectedEvaluation.Tier, actualEvaluation.Tier);
        Assert.Equal(expectedEvaluation.UnevaluatedDimensions.ToArray(), actualEvaluation.UnevaluatedDimensions.ToArray());
        Assert.Equal(expectedEvaluation.Reasons.Count, actualEvaluation.Reasons.Count);
        for (var index = 0; index < expectedEvaluation.Reasons.Count; index++)
        {
            var reason = expectedEvaluation.Reasons[index];
            var other = actualEvaluation.Reasons[index];
            Assert.Equal(reason.Code, other.Code);
            Assert.Equal(reason.Text, other.Text);
            Assert.Equal(reason.ItemIds.ToArray(), other.ItemIds.ToArray());
        }
    }

    private sealed class CancelOnPostContext(CancellationTokenSource cancellation) : SynchronizationContext
    {
        public bool Posted { get; private set; }
        public override void Post(SendOrPostCallback callback, object? state)
        {
            Posted = true;
            cancellation.Cancel();
            ThreadPool.QueueUserWorkItem(_ => callback(state));
        }
    }
}
