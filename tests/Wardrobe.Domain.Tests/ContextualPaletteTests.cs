using Wardrobe.Domain;
using Wardrobe.Persistence;
using Xunit;

namespace Wardrobe.Domain.Tests;

public class ContextualPaletteTests
{
    [Fact]
    public void ExplicitNavyOverridesWhiteLogoInAllColorConsumers()
    {
        var item = ClothingItem.Create("base", "Camisa");
        item.Colors = "Azul marino con logo blanco";
        item.PrimaryColor = ColorFamily.Navy;
        Assert.Equal(ColorFamily.Navy, GarmentColor.For(item));
        Assert.True(new CatalogFilter(Color: ColorFamily.Navy).Matches(item));
        Assert.False(new CatalogFilter(Color: ColorFamily.White).Matches(item));
    }

    [Fact]
    public void NavyPaletteSeparatesSafeRelatedAndAccentColors()
    {
        var palette = ContextualPalette.For(ColorFamily.Navy);
        Assert.Contains(palette, p => p.Color == ColorFamily.Beige && p.Intent == PaletteIntent.Balanced);
        Assert.Contains(palette, p => p.Color == ColorFamily.LightBlue && p.Intent == PaletteIntent.Related);
        Assert.Contains(palette, p => p.Color == ColorFamily.Burgundy && p.Intent == PaletteIntent.Accent);
        Assert.Contains(palette, p => p.Color == ColorFamily.Mustard && p.Intent == PaletteIntent.Accent);
        Assert.Equal(palette.Count, palette.Select(p => p.Color).Distinct().Count());
        Assert.NotEqual(string.Join(',', palette.Select(p => p.Color)), string.Join(',', ContextualPalette.For(ColorFamily.Green).Select(p => p.Color)));
        Assert.Empty(ContextualPalette.For(ColorFamily.Unknown));
    }

    [Fact]
    public void ColorCountsOnlyIncludeAvailableCompatibleGarmentsAndNeverAnchor()
    {
        var anchor = Item("A", "Camisa", ColorFamily.Navy);
        var pants = Item("B", "Pantalón", ColorFamily.Beige);
        var shoes = Item("C", "Zapatillas", ColorFamily.Beige);
        var sameSlot = Item("D", "Camisa", ColorFamily.Beige);
        var laundry = Item("E", "Pantalón", ColorFamily.Beige); laundry.Availability = Availability.Laundry;
        var results = ContextualPalette.MatchingItems(anchor, [anchor, pants, shoes, sameSlot, laundry], ColorFamily.Beige);
        Assert.Equal(new[] { "B", "C" }, results.Select(s => s.Item.Id));
        Assert.Empty(ContextualPalette.MatchingItems(anchor, [anchor, pants], ColorFamily.Burgundy));
    }

    [Theory]
    [InlineData("Azul claro", ColorFamily.LightBlue)]
    [InlineData("Crema", ColorFamily.Cream)]
    [InlineData("Teja", ColorFamily.Terracotta)]
    [InlineData("Mostaza", ColorFamily.Mustard)]
    [InlineData("Burdeos", ColorFamily.Burgundy)]
    public void SpecificShadesAreNotCollapsedIntoGenericFamilies(string text, ColorFamily expected)
        => Assert.Equal(expected, ColorFamilyDetector.Detect(text));

    [Fact]
    public void ColorMetadataPersistsWithoutRewritingOriginalDescription()
    {
        var root = Directory.CreateTempSubdirectory("wardrobe-colors-").FullName;
        var store = new WardrobeStore(Path.Combine(root, "wardrobe.db")); store.Initialize();
        var item = Item("A", "Camisa", ColorFamily.Navy);
        item.Colors = "Azul marino con logo blanco"; item.SecondaryColors = "Blanco";
        store.Save(item);
        var reopened = new WardrobeStore(Path.Combine(root, "wardrobe.db")); reopened.Initialize();
        var saved = reopened.GetById("A")!;
        Assert.Equal(ColorFamily.Navy, saved.PrimaryColor);
        Assert.Equal("Blanco", saved.SecondaryColors);
        Assert.Equal("Azul marino con logo blanco", saved.Colors);
        saved.PrimaryColor = null; reopened.Save(saved);
        Assert.Null(reopened.GetById("A")!.PrimaryColor);
    }

    private static ClothingItem Item(string id, string category, ColorFamily color)
    { var item = ClothingItem.Create(id, category); item.SetStyleProfile(GarmentStyleProfile.Casual); item.PrimaryColor = color; return item; }
}
