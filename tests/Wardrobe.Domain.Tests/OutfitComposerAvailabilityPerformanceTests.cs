using System.Diagnostics;
using Wardrobe.Domain;
using Xunit;
using Xunit.Abstractions;

namespace Wardrobe.Domain.Tests;

public sealed class OutfitComposerAvailabilityPerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public void RepeatedThousandGarmentAvailabilityChecksAvoidPerItemSearchAllocations()
    {
        string[] categories = ["Camisa", "Chino", "Zapatos"];
        var items = Enumerable.Range(0, 1000).Select(i => Item($"P{i:0000}", categories[i % 3])).ToArray();
        var composer = new OutfitComposer(items, items[0].Id, populateRecommendations: false);
        _ = composer.EligibleCandidates(OutfitSlot.Bottoms);
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var timer = Stopwatch.StartNew();
        var total = 0;
        for (var i = 0; i < 10; i++) total += composer.EligibleCandidates(OutfitSlot.Bottoms).Count;
        var bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        output.WriteLine($"10 availability checks / 1000 garments: {timer.Elapsed.TotalMilliseconds:F2} ms; {bytes} bytes");
        Assert.Equal(3330, total);
        // Covers returned candidate arrays and ordering, without allocating a predicate
        // and enumeration for every catalog item on every availability check.
        Assert.True(bytes < 256_000, $"Availability checks allocated {bytes} bytes");
    }

    [Fact]
    public async Task ThousandGarmentVariationsKeepFixedCoatAndVisitDistinctCompleteLooks()
    {
        string[] categories = ["Camisa", "Chino", "Zapatos"];
        var items = Enumerable.Range(0, 1000).Select(i => Item($"G{i:0000}", categories[i % 3])).ToList();
        foreach (var item in items) item.PrimaryColor = ColorFamily.White;
        var coat = Item("C", "Chaqueta");
        items.Add(coat);
        var composer = new OutfitComposer(items, "C", OutfitOccasion.Daily, populateRecommendations: false);
        composer.Choose(OutfitSlot.Base, "G0000");
        composer.Choose(OutfitSlot.Bottoms, "G0001");
        composer.Choose(OutfitSlot.Footwear, "G0002");
        var signatures = new HashSet<string>(StringComparer.Ordinal)
            { OutfitPreferenceKey.Create(composer.Build().Items.Select(i => i.Id).ToArray()) };
        for (var i = 0; i < 11; i++)
        {
            Assert.True(await composer.ChangeUnlockedAsync(PaletteIntent.Balanced, default) > 0);
            var outfit = composer.Build();
            Assert.True(outfit.IsComplete);
            Assert.Equal(4, outfit.Items.Count);
            Assert.Equal("C", composer.Selected(OutfitSlot.Outerwear)!.Id);
            Assert.True(composer.IsLocked(OutfitSlot.Outerwear));
            Assert.Null(composer.Selected(OutfitSlot.MidLayer));
            Assert.True(composer.StyleAssessment.IsCompatible);
            Assert.True(signatures.Add(OutfitPreferenceKey.Create(outfit.Items.Select(item => item.Id).ToArray())));
        }
        Assert.Equal(12, signatures.Count);
    }

    [Fact]
    public void AvailabilityChecksStillObserveHoldExpiryAndReplacementCatalog()
    {
        var clock = new Clock();
        var shirt = Item("T", "Camisa");
        var pants = Item("P", "Chino");
        var operation = Guid.NewGuid();
        pants.Availability = Availability.Laundry;
        pants.Laundry = new(operation, operation, clock.Now, clock.Now.AddHours(96));
        var composer = new OutfitComposer([shirt, pants], "T", clock: clock, populateRecommendations: false);
        Assert.Empty(composer.EligibleCandidates(OutfitSlot.Bottoms));
        clock.Now = clock.Now.AddHours(96);
        Assert.Equal("P", Assert.Single(composer.EligibleCandidates(OutfitSlot.Bottoms)).Id);
        composer.Choose(OutfitSlot.Bottoms, "P");
        var replacement = Item("Q", "Chino");
        Assert.Equal(1, composer.RefreshWardrobe([replacement, shirt]));
        Assert.Equal("Q", Assert.Single(composer.EligibleCandidates(OutfitSlot.Bottoms)).Id);
        Assert.Null(composer.Selected(OutfitSlot.Bottoms));
        Assert.True(composer.IsLocked(OutfitSlot.Base));
        Assert.Equal(Availability.Laundry, pants.Availability);
    }

    private static ClothingItem Item(string id, string category)
    {
        var item = ClothingItem.Create(id, category);
        item.SetStyleProfile(GarmentStyleProfile.Casual);
        item.PrimaryColor = ColorFamily.Navy;
        return item;
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 10, 17, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
