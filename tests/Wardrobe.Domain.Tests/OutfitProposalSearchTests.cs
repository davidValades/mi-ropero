using System.Diagnostics;
using Wardrobe.Domain;
using Xunit;
using Xunit.Abstractions;

namespace Wardrobe.Domain.Tests;

public sealed class OutfitProposalSearchTests(ITestOutputHelper output)
{
    private static ClothingItem Item(string id, string category, GarmentStyleProfile style = GarmentStyleProfile.Casual, ColorFamily color = ColorFamily.White) => StyleFixtures.Item(id, category, style, color);
    private static (CompleteOutfit Outfit, bool Available) Search(ClothingItem anchor, ClothingItem[] items,
        PaletteIntent? intent = null, ClothingItem[]? fixedItems = null, string[]? previous = null, bool coat = false)
    {
        var type = typeof(ClothingItem).Assembly.GetType("Wardrobe.Domain.OutfitProposalSearch");
        Assert.NotNull(type);
        var result = type.GetMethod("Find")!.Invoke(null, [anchor, items, OutfitOccasion.Daily, intent, fixedItems, previous, coat])!;
        return ((CompleteOutfit)result.GetType().GetProperty("Outfit")!.GetValue(result)!,
            (bool)result.GetType().GetProperty("PaletteAvailable")!.GetValue(result)!);
    }

    [Fact]
    public void SearchRejectsNonAnchorIncompatiblePairs()
    {
        var anchor = Item("A", "Camiseta");
        ClothingItem[] items = [anchor, Item("P", "Chino", GarmentStyleProfile.SmartCasual), Item("S", "Zapatillas", GarmentStyleProfile.Training), Item("GOOD", "Zapatos")];
        var result = Search(anchor, items);
        Assert.True(result.Outfit.IsComplete);
        Assert.True(OutfitStyleRules.Assess(OutfitOccasion.Daily, anchor, result.Outfit.Items).IsCompatible);
        Assert.Contains(result.Outfit.Items, i => i.Id == "GOOD");
    }

    [Fact]
    public void SearchFindsOnlyValidSolutionBeyondFirstHundredCandidates()
    {
        var anchor = Item("A", "Camiseta");
        var candidates = Enumerable.Range(0, 150).Select(i => Item($"P{i:D3}", "Chino", GarmentStyleProfile.SmartCasual)).ToArray();
        ClothingItem[] items = [anchor, .. candidates, Item("ZVALID", "Vaquero"), Item("S", "Zapatillas", GarmentStyleProfile.Training)];
        Assert.Contains(Search(anchor, items).Outfit.Items, i => i.Id == "ZVALID");
        Assert.True(Search(anchor, items).Outfit.IsComplete);
    }

    [Fact]
    public void InputPermutationDoesNotChangeProposal()
    {
        var anchor = Item("A", "Camisa", color: ColorFamily.Navy);
        ClothingItem[] items = [anchor, Item("P1", "Chino", color: ColorFamily.LightBlue), Item("P2", "Chino", color: ColorFamily.Blue), Item("S", "Zapatos", color: ColorFamily.Cream)];
        Assert.Equal(Search(anchor, items, PaletteIntent.Related).Outfit.Items.Select(i => i.Id),
            Search(anchor, items.Reverse().ToArray(), PaletteIntent.Related).Outfit.Items.Select(i => i.Id));
    }

    [Fact]
    public void PartialProposalDoesNotUseUnknownAsFiller()
    {
        var anchor = Item("A", "Camisa");
        var result = Search(anchor, [anchor, Item("P", "Chino", GarmentStyleProfile.Unknown), Item("S", "Zapatos")]);
        Assert.False(result.Outfit.IsComplete);
        Assert.Contains(OutfitSlot.Bottoms, result.Outfit.MissingGroups);
        Assert.DoesNotContain(result.Outfit.Items, i => i.Id == "P");
    }

    [Fact]
    public void OneAccentOnlyAndMissingNeutralRemainHonest()
    {
        var anchor = Item("A", "Camisa", color: ColorFamily.Navy);
        var result = Search(anchor, [anchor, Item("P", "Chino", color: ColorFamily.Mustard), Item("S", "Zapatos", color: ColorFamily.Burgundy)], PaletteIntent.Accent);
        Assert.True(result.Available); Assert.False(result.Outfit.IsComplete);
        Assert.Equal(2, result.Outfit.Items.Count);
    }

    [Fact]
    public void PinnedCoatIsAssessedButOptionalCoatIsNotAdded()
    {
        var anchor = Item("A", "Camiseta");
        var coat = Item("J", "Chaqueta", GarmentStyleProfile.Dress);
        ClothingItem[] items = [anchor, coat, Item("P", "Vaquero"), Item("S", "Zapatillas", GarmentStyleProfile.Training), Item("GOOD", "Zapatos")];
        Assert.DoesNotContain(Search(anchor, items).Outfit.Items, i => i.Id == "J");
        var pinned = Search(anchor, items, fixedItems: [coat]);
        Assert.Contains(pinned.Outfit.Items, i => i.Id == "J");
        Assert.DoesNotContain(pinned.Outfit.Items, i => i.Id == "S");
        Assert.True(pinned.Outfit.IsComplete);
    }

    [Fact]
    public void LockedManualConflictIsKeptWithNoAutomaticFiller()
    {
        var anchor = Item("P", "Chino", GarmentStyleProfile.SmartCasual);
        var manual = Item("S", "Zapatillas", GarmentStyleProfile.Training);
        var result = Search(anchor, [anchor, manual, Item("T", "Camisa")], fixedItems: [manual]);
        Assert.False(result.Available);
        Assert.Equal(new[] { "P", "S" }, result.Outfit.Items.Select(i => i.Id).Order());
    }

    [Fact]
    public void ShuffleCanReplaceTwoUnpinnedPiecesWithoutGreedyDeadEnd()
    {
        var anchor = Item("A", "Camiseta");
        ClothingItem[] items = [anchor, Item("P1", "Chino", GarmentStyleProfile.Dress), Item("P2", "Vaquero", GarmentStyleProfile.Training),
            Item("S1", "Zapatos", GarmentStyleProfile.Dress), Item("S2", "Zapatillas", GarmentStyleProfile.Training)];
        var draft = new OutfitComposer(items, anchor.Id);
        draft.Choose(OutfitSlot.Bottoms, "P1"); draft.Choose(OutfitSlot.Footwear, "S1");
        Assert.Equal(2, draft.ChangeUnlocked());
        Assert.Equal("P2", draft.Selected(OutfitSlot.Bottoms)!.Id);
        Assert.Equal("S2", draft.Selected(OutfitSlot.Footwear)!.Id);
    }

    [Fact]
    public void ShuffleKeepsCompatibleOptionalCoatButNeverAddsUnchosenCoat()
    {
        var anchor = Item("A", "Camisa");
        ClothingItem[] items = [anchor, Item("P", "Chino"), Item("S", "Zapatos"), Item("J1", "Chaqueta"), Item("J2", "Chaqueta")];
        var draft = new OutfitComposer(items, anchor.Id);
        draft.ChangeUnlocked(); Assert.Null(draft.Selected(OutfitSlot.Outerwear));
        draft.Choose(OutfitSlot.Outerwear, "J1");
        Assert.True(draft.ChangeUnlocked() > 0);
        Assert.NotNull(draft.Selected(OutfitSlot.Outerwear));
    }

    [Fact]
    public void ThousandGarmentsHaveNoArbitrarySearchLimit()
    {
        var anchor = Item("A", "Camisa", color: ColorFamily.Navy);
        var items = Enumerable.Range(0, 1000).Select(i => Item($"W{i:D4}", i % 2 == 0 ? "Chino" : "Zapatos",
            (GarmentStyleProfile)(1 + i % 5), (ColorFamily)(1 + i % 19))).Prepend(anchor).ToArray();
        _ = Search(anchor, items);
        var timings = Enumerable.Range(0, 10).Select(_ =>
        {
            var watch = Stopwatch.StartNew(); var result = Search(anchor, items); watch.Stop();
            Assert.True(result.Outfit.IsComplete); return watch.Elapsed.TotalMilliseconds;
        }).Order().ToArray();
        output.WriteLine($"1000 garments, 10 warmed searches, p95={timings[^1]:F1} ms");
        Assert.True(timings[^1] < 500, $"Search p95: {timings[^1]:F1} ms");
    }

    [Theory]
    [InlineData(PaletteIntent.Balanced, ColorFamily.Beige)]
    [InlineData(PaletteIntent.Related, ColorFamily.LightBlue)]
    [InlineData(PaletteIntent.Accent, ColorFamily.Mustard)]
    public void AnotherCombinationStaysInActivePaletteAndCanChangeOnlyOnePiece(PaletteIntent intent, ColorFamily color)
    {
        var anchor = Item("A", "Camisa", color: ColorFamily.Navy);
        ClothingItem[] items = [anchor, Item("P1", "Chino", color: color), Item("P2", "Chino", color: color), Item("S", "Zapatos", color: ColorFamily.Cream)];
        var draft = new OutfitComposer(items, anchor.Id);
        draft.Choose(OutfitSlot.Bottoms, "P1");
        var method = typeof(OutfitComposer).GetMethod("ChangeUnlocked", [typeof(PaletteIntent?)]);
        Assert.NotNull(method);
        Assert.Equal(1, method.Invoke(draft, new object?[] { intent }));
        Assert.Equal("P2", draft.Selected(OutfitSlot.Bottoms)!.Id);
        Assert.Equal("S", draft.Selected(OutfitSlot.Footwear)!.Id);
        Assert.Equal(anchor.Id, draft.Selected(OutfitSlot.Base)!.Id);
        Assert.True(Search(anchor, items, intent, fixedItems: draft.Build().Items.ToArray()).Available);
        Assert.Equal(0, method.Invoke(draft, new object?[] { intent }));
        draft.RestartAlternatives();
        Assert.Equal(1, method.Invoke(draft, new object?[] { intent }));
        Assert.Equal("P1", draft.Selected(OutfitSlot.Bottoms)!.Id);
    }

    [Fact]
    public void ThousandGarmentsWithCoatAnchorRemainResponsive()
    {
        var anchor = Item("A", "Chaqueta", color: ColorFamily.Navy);
        var categories = new[] { "Camisa", "Chino", "Zapatos" };
        var items = Enumerable.Range(0, 1000).Select(i => Item($"W{i:D4}", categories[i % 3],
            (GarmentStyleProfile)(1 + i / 3 % 5), (ColorFamily)(1 + i / 15 % 19))).Prepend(anchor).ToArray();
        _ = Search(anchor, items);
        var timings = Enumerable.Range(0, 10).Select(_ =>
        {
            var watch = Stopwatch.StartNew(); var result = Search(anchor, items); watch.Stop();
            Assert.True(result.Outfit.IsComplete); return watch.Elapsed.TotalMilliseconds;
        }).Order().ToArray();
        output.WriteLine($"1000 garments, fixed coat, 10 warmed searches, p95={timings[^1]:F1} ms");
        Assert.True(timings[^1] < 500, $"Coat search p95: {timings[^1]:F1} ms");
    }
    [Fact]
    public void NoAlternativeInSelectedPaletteDoesNotFallBackToDifferentHarmony()
    {
        var anchor = Item("A", "Camisa", color: ColorFamily.Navy);
        ClothingItem[] items = [anchor, Item("P1", "Chino", color: ColorFamily.LightBlue),
            Item("P2", "Chino", color: ColorFamily.Mustard), Item("S", "Zapatos", color: ColorFamily.Cream)];
        var draft = new OutfitComposer(items, anchor.Id); draft.Choose(OutfitSlot.Bottoms, "P1");
        var before = draft.Build().Items.Select(i => i.Id).ToArray();
        var method = typeof(OutfitComposer).GetMethod("ChangeUnlocked", [typeof(PaletteIntent?)]);
        Assert.NotNull(method);
        Assert.Equal(0, method.Invoke(draft, new object?[] { PaletteIntent.Related }));
        Assert.Equal(before, draft.Build().Items.Select(i => i.Id));
    }
}
