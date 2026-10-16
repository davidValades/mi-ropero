using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class RecommendationSearchTests
{
    [Fact]
    public void RemovingAnOptionalCoatCannotReuseItsCachedCandidates()
    {
        var composer = new OutfitComposer([Item("T", "Camisa"), Item("P1", "Chino"), Item("P2", "Chino"),
            Item("S1", "Zapatos"), Item("S2", "Zapatos"), Item("C", "Chaqueta")], "T", OutfitOccasion.Smart);
        composer.Choose(OutfitSlot.Outerwear, "C");
        Assert.True(composer.ChangeUnlocked(PaletteIntent.Balanced) > 0);
        Assert.Equal("C", composer.Selected(OutfitSlot.Outerwear)!.Id);
        composer.Choose(OutfitSlot.Outerwear, null);
        Assert.True(composer.ChangeUnlocked(PaletteIntent.Balanced) > 0);
        Assert.Null(composer.Selected(OutfitSlot.Outerwear));
        Assert.DoesNotContain(composer.Build().Items, i => i.Id == "C");
    }

    [Fact]
    public void CachedAlternativesCannotReintroduceNewlyUnavailableGarment()
    {
        var first = Item("P1", "Chino"); var next = Item("P2", "Chino"); var other = Item("P3", "Chino");
        var composer = new OutfitComposer([Item("T", "Camisa"), first, next, other, Item("S", "Zapatos")], "T", OutfitOccasion.Smart);
        Assert.Equal("P1", composer.Selected(OutfitSlot.Bottoms)!.Id);
        Assert.Equal(1, composer.ChangeUnlocked(PaletteIntent.Balanced));
        Assert.Equal("P2", composer.Selected(OutfitSlot.Bottoms)!.Id);
        first.Availability = Availability.Retired;
        other.Availability = Availability.Laundry;
        Assert.Equal(0, composer.ChangeUnlocked(PaletteIntent.Balanced));
        Assert.Equal("P2", composer.Selected(OutfitSlot.Bottoms)!.Id);
        Assert.Equal(Availability.Laundry, other.Availability);
    }

    [Fact]
    public void ChangedPreferenceInvalidatesCachedRanking()
    {
        var preferences = new List<OutfitPreference>();
        var context = new RecommendationContext(Day, DateTimeOffset.UtcNow, [], preferences);
        var composer = new OutfitComposer([Item("T", "Camisa"), Item("P1", "Chino"), Item("P2", "Chino"), Item("P3", "Chino"), Item("P4", "Chino"), Item("S", "Zapatos")], "T", OutfitOccasion.Smart, null, context);
        Assert.Equal(1, composer.ChangeUnlocked(PaletteIntent.Balanced));
        Assert.Equal("P2", composer.Selected(OutfitSlot.Bottoms)!.Id);
        var ids = new[] { "T", "P4", "S" };
        preferences.Add(new(OutfitPreferenceKey.Create(ids), ids, OutfitPreferenceValue.Like));
        Assert.Equal(1, composer.ChangeUnlocked(PaletteIntent.Balanced));
        Assert.Equal("P4", composer.Selected(OutfitSlot.Bottoms)!.Id);
        Assert.Single(preferences);
    }

    private static readonly DateOnly Day = new(2026, 10, 16);
    private static ClothingItem Item(string id, string category) => StyleFixtures.Item(id, category, GarmentStyleProfile.SmartCasual,
        category == "Camisa" ? ColorFamily.Navy : ColorFamily.White);
    private static RecommendationSearchRequest Request(params ClothingItem[] items) => new(items[0], items,
        new(OutfitOccasion.Smart, PaletteIntent.Balanced, items[0].Id),
        new(Day, new DateTimeOffset(2026, 10, 16, 10, 0, 0, TimeSpan.Zero), [], []),
        [items[0].Id], [], new HashSet<string>(), false, false);

    [Fact]
    public void ComposerPrefersMatchingCasualStyleBeforeTrainingFallback()
    {
        var pants = StyleFixtures.Item("P", "Vaquero", GarmentStyleProfile.Casual, ColorFamily.Navy);
        var top = StyleFixtures.Item("T", "Camiseta", GarmentStyleProfile.Casual, ColorFamily.White);
        var sport = StyleFixtures.Item("A", "Zapatillas", GarmentStyleProfile.Training, ColorFamily.Cream);
        var casual = StyleFixtures.Item("Z", "Zapatillas", GarmentStyleProfile.Casual, ColorFamily.Cream);
        var composer = new OutfitComposer([pants, top, sport, casual], "P", OutfitOccasion.Daily);
        Assert.Equal("Z", composer.Selected(OutfitSlot.Footwear)!.Id);
    }

    [Fact]
    public async Task IncompatibleShirtDoesNotHideValidSweaterFallback()
    {
        var shirt = StyleFixtures.Item("T", "Camisa", GarmentStyleProfile.Training, ColorFamily.Navy);
        var jersey = StyleFixtures.Item("J", "Jersey", GarmentStyleProfile.SmartCasual, ColorFamily.White);
        var pants = StyleFixtures.Item("P", "Chino", GarmentStyleProfile.SmartCasual, ColorFamily.Navy);
        var result = await RecommendationSearch.FindAsync(Request(pants, shirt, jersey, Item("S", "Zapatos")), new(), default);
        Assert.NotEmpty(result.Candidates);
        Assert.Contains(result.Candidates, p => p.Outfit.Items.Any(i => i.Id == "J") && p.Outfit.IsComplete);
        Assert.All(result.Candidates, p => Assert.DoesNotContain(p.Outfit.Items, i => i.Id == "T"));
    }

    [Fact]
    public async Task DelimitedIdsDoNotCollideDuringRanking()
    {
        var result = await RecommendationSearch.FindAsync(Request(Item("T", "Camisa"),
            Item("A", "Chino"), Item("A|B", "Chino"), Item("B|C", "Zapatos"), Item("C", "Zapatos")), new(), default);
        Assert.Equal(4, result.Candidates.Count);
        Assert.Equal(4, result.Candidates.Select(p => OutfitPreferenceKey.Create(p.Outfit.Items.Select(i => i.Id).ToArray())).Distinct().Count());
    }

    [Fact]
    public async Task EquivalentGarmentsRotateBeforeRepeating()
    {
        var request = Request(Item("T", "Camisa"), Item("P1", "Chino"), Item("P2", "Chino"), Item("S", "Zapatos"));
        var first = await RecommendationSearch.FindAsync(request, new(), default);
        Assert.Equal(2, first.Candidates.Count);
        var shown = first.Candidates.Select(p => OutfitPreferenceKey.Create(p.Outfit.Items.Select(i => i.Id).ToArray())).ToHashSet();
        var exhausted = await RecommendationSearch.FindAsync(request with { ShownSignatures = shown }, new(), default);
        Assert.Empty(exhausted.Candidates);
        Assert.True(exhausted.IsExhausted);
        Assert.False(exhausted.IsPartial);
    }

    [Fact]
    public async Task RecentWearLosesTieButNeverChangesHistory()
    {
        var request = Request(Item("T", "Camisa"), Item("A", "Chino"), Item("Z", "Chino"), Item("S", "Zapatos"));
        var history = new[] { new WearEntry("A", Day.AddDays(-1)) };
        var result = await RecommendationSearch.FindAsync(request with { Context = request.Context with { History = history } }, new(), default);
        Assert.Contains(result.Candidates[0].Outfit.Items, i => i.Id == "Z");
        Assert.Single(history);
    }

    [Fact]
    public async Task PreferenceCannotOverrideLaundry()
    {
        var pants = Item("P", "Chino"); pants.Availability = Availability.Laundry;
        var request = Request(Item("T", "Camisa"), pants, Item("S", "Zapatos"));
        var ids = new[] { "T", "P", "S" };
        request = request with { Context = request.Context with { Preferences = [new(OutfitPreferenceKey.Create(ids), ids, OutfitPreferenceValue.Like)] } };
        var result = await RecommendationSearch.FindAsync(request, new(), default);
        Assert.Empty(result.Candidates);
    }

    [Fact]
    public async Task KnownFootwearCoherenceWinsOverLikedTrainingLook()
    {
        var good = Item("Z", "Zapatillas"); good.StyleAttributes = OutfitStyleAttributes.Unknown with { Footwear = FootwearProfile.Minimalist };
        var training = Item("A", "Zapatillas"); training.StyleAttributes = OutfitStyleAttributes.Unknown with { Footwear = FootwearProfile.Training };
        var request = Request(Item("T", "Camisa"), Item("P", "Chino"), training, good);
        var ids = new[] { "T", "P", "A" };
        request = request with { Context = request.Context with { Preferences = [new(OutfitPreferenceKey.Create(ids), ids, OutfitPreferenceValue.Like)] } };
        var result = await RecommendationSearch.FindAsync(request, new(), default);
        Assert.Contains(result.Candidates[0].Outfit.Items, i => i.Id == "Z");
        Assert.Equal(RecommendationTier.Compatible, result.Candidates[0].Evaluation!.Tier);
    }

    [Fact]
    public async Task ExactCombinationPreferenceWinsWithinSameTier()
    {
        var request = Request(Item("T", "Camisa"), Item("A", "Chino"), Item("Z", "Chino"), Item("S", "Zapatos"));
        var ids = new[] { "T", "Z", "S" };
        request = request with { Context = request.Context with { Preferences = [new(OutfitPreferenceKey.Create(ids), ids, OutfitPreferenceValue.Like)] } };
        var result = await RecommendationSearch.FindAsync(request, new(), default);
        Assert.Contains(result.Candidates[0].Outfit.Items, i => i.Id == "Z");
    }

    [Fact]
    public async Task BudgetExhaustionIsNotNoMatches()
    {
        var result = await RecommendationSearch.FindAsync(Request(Item("T", "Camisa"), Item("P", "Chino"), Item("S", "Zapatos")), new(1, 1), default);
        Assert.True(result.IsPartial);
        Assert.False(result.IsExhausted);
    }

    [Fact]
    public async Task CancellationStopsSearch()
    {
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RecommendationSearch.FindAsync(
            Request(Item("T", "Camisa"), Item("P", "Chino"), Item("S", "Zapatos")), new(), cancellation.Token));
    }

    [Fact]
    public async Task VariationPreservesLocksAndEmptyOptionalLayers()
    {
        var request = Request(Item("T", "Camisa"), Item("P", "Chino"), Item("S", "Zapatos"), Item("J", "Jersey"), Item("C", "Chaqueta"));
        var result = await RecommendationSearch.FindAsync(request with { FixedIds = ["T", "P"],
            ProtectedEmptySlots = [OutfitSlot.MidLayer, OutfitSlot.Outerwear], IncludeMidLayer = true, IncludeOuterwear = true }, new(), default);
        Assert.Single(result.Candidates);
        Assert.Equal(new[] { "P", "S", "T" }, result.Candidates[0].Outfit.Items.Select(i => i.Id).Order());
        Assert.True(result.Candidates[0].PaletteAvailable);
    }

    [Fact]
    public async Task SweaterCanSupplyUpperBodyWhenNoBaseExists()
    {
        var request = Request(Item("P", "Chino"), Item("S", "Zapatos"), Item("J", "Jersey"));
        request = request with { Quality = request.Quality with { Intent = null } };
        var result = await RecommendationSearch.FindAsync(request, new(), default);
        Assert.Single(result.Candidates);
        Assert.Contains(result.Candidates[0].Outfit.Items, i => i.Id == "J");
    }

    [Fact]
    public async Task CancellationAfterFirstYieldStopsPreparation()
    {
        using var cancel = new CancellationTokenSource();
        var request = Request(Item("T", "Camisa"), Item("P", "Chino"), Item("S", "Zapatos"));
        var work = RecommendationSearch.FindAsync(request, new(50000, 1), cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => work);
    }

    [Fact]
    public async Task UnknownColorCannotClaimSelectedPaletteAvailable()
    {
        var shirt = Item("T", "Camisa"); shirt.PrimaryColor = ColorFamily.Unknown;
        var result = await RecommendationSearch.FindAsync(Request(shirt, Item("P", "Chino"), Item("S", "Zapatos")), new(), default);
        Assert.All(result.Candidates, p => Assert.False(p.PaletteAvailable));
    }

    [Fact]
    public async Task PreparationAlsoRespectsWorkBudget()
    {
        var request = Request(Item("T", "Camisa"), Item("P", "Chino"), Item("S", "Zapatos"));
        var source = new ObservedWardrobe([.. request.Wardrobe, .. Enumerable.Range(0, 1000).Select(i => Item($"X{i}", "Chino"))]);
        var result = await RecommendationSearch.FindAsync(request with { Wardrobe = source }, new(1, 1), default);
        Assert.True(result.IsPartial);
        Assert.InRange(source.ReadCount, 0, 2);
    }

    private sealed class ObservedWardrobe(ClothingItem[] items) : IReadOnlyCollection<ClothingItem>
    {
        public int ReadCount { get; private set; }
        public int Count => items.Length;
        public IEnumerator<ClothingItem> GetEnumerator() { foreach (var item in items) { ReadCount++; yield return item; } }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void ComposerRanksKnownFootwearAgainstWholeOutfit()
    {
        var training = Item("A", "Zapatillas"); training.StyleAttributes = OutfitStyleAttributes.Unknown with { Footwear = FootwearProfile.Training };
        var good = Item("Z", "Zapatillas"); good.StyleAttributes = OutfitStyleAttributes.Unknown with { Footwear = FootwearProfile.Minimalist };
        var composer = new OutfitComposer([Item("T", "Camisa"), Item("P", "Chino"), training, good], "T", OutfitOccasion.Smart);
        Assert.Equal("Z", composer.RecommendedCandidates(OutfitSlot.Footwear)[0].Item.Id);
    }

    [Fact]
    public void ComposerVisitsWholeCombinationsBeforeExhaustion()
    {
        var composer = new OutfitComposer([Item("T", "Camisa"), Item("P1", "Chino"), Item("P2", "Chino"), Item("S1", "Zapatos"), Item("S2", "Zapatos")], "T", OutfitOccasion.Smart);
        var seen = new HashSet<string> { OutfitPreferenceKey.Create(composer.Build().Items.Select(i => i.Id).ToArray()) };
        for (var i = 0; i < 3; i++)
        {
            Assert.True(composer.ChangeUnlocked(PaletteIntent.Balanced) > 0);
            Assert.True(seen.Add(OutfitPreferenceKey.Create(composer.Build().Items.Select(i => i.Id).ToArray())));
        }
        Assert.Equal(4, seen.Count);
        Assert.Equal(0, composer.ChangeUnlocked(PaletteIntent.Balanced));
    }
}
