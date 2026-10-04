using System.Diagnostics;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class OutfitRotationTests
{
    [Fact]
    public void RotationRemainsResponsiveWithAThousandEquivalentGarments()
    {
        var items = Enumerable.Range(1, 998).Select(n => StyleFixtures.Item($"T{n:0000}", "Camiseta", GarmentStyleProfile.Casual))
            .Append(StyleFixtures.Item("P", "Vaquero", GarmentStyleProfile.Casual, ColorFamily.Navy))
            .Append(StyleFixtures.Item("S", "Zapatillas", GarmentStyleProfile.Casual, ColorFamily.Cream)).ToArray();
        var composer = new OutfitComposer(items, "P");
        composer.SetLocked(OutfitSlot.Footwear, true);
        composer.SetLocked(OutfitSlot.Outerwear, true);
        var seen = new HashSet<string> { composer.Selected(OutfitSlot.Base)!.Id };
        var timings = new List<double>();
        for (var n = 0; n < 20; n++)
        {
            var watch = Stopwatch.StartNew();
            Assert.Equal(1, composer.ChangeUnlocked(PaletteIntent.Balanced));
            watch.Stop(); timings.Add(watch.Elapsed.TotalMilliseconds);
            Assert.True(seen.Add(composer.Selected(OutfitSlot.Base)!.Id));
        }
        Assert.True(timings.Skip(1).Max() < 500, $"Warm rotation took {timings.Skip(1).Max():F1} ms.");
    }

    [Fact]
    public void ChangingTheReferencePieceDoesNotRestartItsSinglePieceCycle()
    {
        var items = Enumerable.Range(1, 5).Select(n => StyleFixtures.Item($"T{n:00}", "Camiseta", GarmentStyleProfile.Casual)).ToArray();
        var composer = new OutfitComposer(items, null);
        composer.Choose(OutfitSlot.Base, "T01");
        var seen = new HashSet<string> { "T01" };
        for (var n = 0; n < 4; n++)
        {
            Assert.True(composer.Change(OutfitSlot.Base));
            Assert.True(seen.Add(composer.Selected(OutfitSlot.Base)!.Id));
        }
        Assert.Equal(5, seen.Count);
    }

    [Fact]
    public void SinglePieceChangeVisitsAllFiveCompatibleTopsBeforeRepeating()
    {
        var items = Enumerable.Range(1, 5).Select(n => StyleFixtures.Item($"T{n:00}", "Camiseta", GarmentStyleProfile.Casual))
            .Append(StyleFixtures.Item("P", "Vaquero", GarmentStyleProfile.Casual, ColorFamily.Navy)).ToArray();
        var composer = new OutfitComposer(items, "P");
        var seen = new HashSet<string> { composer.Selected(OutfitSlot.Base)!.Id };
        for (var n = 0; n < 4; n++)
        {
            Assert.True(composer.Change(OutfitSlot.Base));
            Assert.True(seen.Add(composer.Selected(OutfitSlot.Base)!.Id));
        }
        Assert.Equal(5, seen.Count);
        Assert.True(composer.Change(OutfitSlot.Base));
        Assert.Equal("P", composer.Selected(OutfitSlot.Bottoms)!.Id);
    }
}
