using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class LayeredOutfitTests
{
    private static ClothingItem Item(string id, string category)
    {
        var item = ClothingItem.Create(id, category);
        item.Colors = "Blanco";
        item.SetStyleProfile(GarmentStyleProfile.Casual);
        return item;
    }

    private static ClothingItem[] Wardrobe() => [Item("S", "Camisa"), Item("J", "Jersey"), Item("J2", "Jersey"),
        Item("P", "Pantalón"), Item("F", "Zapatillas"), Item("C", "Chaqueta")];

    [Fact]
    public void ShirtAndSweaterOccupySeparateSlotsAndFivePiecesAreComplete()
    {
        var composer = new OutfitComposer(Wardrobe(), "S");
        composer.Choose(OutfitSlot.MidLayer, "J");
        composer.Choose(OutfitSlot.Outerwear, "C");
        Assert.Equal("S", composer.Selected(OutfitSlot.Base)!.Id);
        Assert.Equal("J", composer.Selected(OutfitSlot.MidLayer)!.Id);
        Assert.Equal(5, composer.Build().Items.Count);
        Assert.True(composer.Build().IsComplete);
    }

    [Fact]
    public void SweaterProposesCompatibleBaseButManualRemovalRemainsOptional()
    {
        var composer = new OutfitComposer(Wardrobe(), "J");
        Assert.Equal("S", composer.Selected(OutfitSlot.Base)?.Id);
        Assert.True(composer.Build().IsComplete);
        composer.Choose(OutfitSlot.Base, null);
        Assert.True(composer.Build().IsComplete);
        composer.ChangeUnlocked();
        Assert.Null(composer.Selected(OutfitSlot.Base));
    }

    [Fact]
    public void EmptyOptionalLayersStayEmptyOnVariation()
    {
        var composer = new OutfitComposer(Wardrobe(), "S");
        composer.ChangeUnlocked(PaletteIntent.Balanced);
        Assert.Null(composer.Selected(OutfitSlot.MidLayer));
        Assert.Null(composer.Selected(OutfitSlot.Outerwear));
    }

    [Theory]
    [InlineData(PaletteIntent.Balanced)]
    [InlineData(PaletteIntent.Related)]
    [InlineData(PaletteIntent.Accent)]
    public void VariationKeepsFixedShirtAndDoesNotRemoveSelectedSweater(PaletteIntent intent)
    {
        var composer = new OutfitComposer(Wardrobe(), "S");
        composer.Choose(OutfitSlot.MidLayer, "J");
        composer.SetLocked(OutfitSlot.Bottoms, true);
        composer.SetLocked(OutfitSlot.Footwear, true);
        composer.ChangeUnlocked(intent);
        Assert.Equal("S", composer.Selected(OutfitSlot.Base)!.Id);
        Assert.NotNull(composer.Selected(OutfitSlot.MidLayer));
    }

    [Fact]
    public void SwimsuitDoesNotOfferWinterLayers()
    {
        var composer = new OutfitComposer([.. Wardrobe(), Item("B", "Bañador")], "B");
        Assert.DoesNotContain(OutfitSlot.MidLayer, composer.ActiveSlots);
        Assert.DoesNotContain(OutfitSlot.Outerwear, composer.ActiveSlots);
    }

    [Fact]
    public void PaletteRejectedBaseDoesNotBlockMatchingSweater()
    {
        var pants = Item("P", "Pantalón"); pants.Colors = "Azul marino";
        var shirt = Item("S", "Camisa"); shirt.Colors = "Rojo";
        var sweater = Item("J", "Jersey"); sweater.Colors = "Crema";
        var shoes = Item("F", "Zapatillas"); shoes.Colors = "Gris";
        var result = OutfitProposalSearch.Find(pants, [pants, shirt, sweater, shoes], OutfitStyleRules.DefaultOccasion(GarmentStyleProfile.Casual), PaletteIntent.Balanced);
        Assert.True(result.Outfit.IsComplete);
        Assert.Contains(result.Outfit.Items, i => i.Id == "J");
        Assert.DoesNotContain(result.Outfit.Items, i => i.Id == "S");
    }

    [Fact]
    public void NeutralShirtDoesNotBlockTonalOrContrastSweater()
    {
        var pants = Item("P", "Pantalón"); pants.Colors = "Azul marino";
        var shirt = Item("S", "Camisa"); shirt.Colors = "Beige";
        var sweater = Item("J", "Jersey");
        var shoes = Item("F", "Zapatillas"); shoes.Colors = "Gris";
        foreach (var (intent, color) in new[] { (PaletteIntent.Related, "Azul marino"), (PaletteIntent.Accent, "Burdeos") })
        {
            sweater.Colors = color;
            var result = OutfitProposalSearch.Find(pants, [pants, shirt, sweater, shoes], OutfitStyleRules.DefaultOccasion(GarmentStyleProfile.Casual), intent);
            Assert.True(result.Outfit.IsComplete);
            Assert.True(result.PaletteAvailable);
            Assert.Contains(result.Outfit.Items, i => i.Id == "J");
            Assert.Contains(result.Outfit.Items, i => i.Id == "S");
        }
    }

    [Fact]
    public void SweatshirtPrefersTshirtOverShirtForItsBase()
    {
        var sweatshirt = Item("H", "Sudadera");
        var shirt = Item("A", "Camisa");
        var tshirt = Item("Z", "Camiseta");
        var composer = new OutfitComposer([sweatshirt, shirt, tshirt, Item("P", "Pantalón"), Item("F", "Zapatillas")], "H");
        Assert.Equal("Z", composer.Selected(OutfitSlot.Base)?.Id);
    }

    [Fact]
    public void SweaterNeverAddsUnavailableOrIncompatibleBase()
    {
        var wardrobe = Wardrobe();
        wardrobe.Single(i => i.Id == "S").Availability = Availability.Laundry;
        var sport = Item("T", "Camiseta"); sport.SetStyleProfile(GarmentStyleProfile.Training);
        wardrobe.Single(i => i.Id == "J").SetStyleProfile(GarmentStyleProfile.Dress);
        var composer = new OutfitComposer([..wardrobe, sport], "J", OutfitOccasion.Daily);
        Assert.Null(composer.Selected(OutfitSlot.Base));
    }

    [Fact]
    public void OptionalBaseNeverDisplacesRequiredPantsWhenThoseStylesConflict()
    {
        var sweater=Item("J","Jersey");sweater.PrimaryColor=ColorFamily.Navy;
        var shirt=Item("S","Camisa");shirt.PrimaryColor=ColorFamily.Cream;shirt.SetStyleProfile(GarmentStyleProfile.SmartCasual);
        var pants=Item("P","Pantalón");pants.PrimaryColor=ColorFamily.Gray;pants.SetStyleProfile(GarmentStyleProfile.Training);
        var shoes=Item("F","Zapatillas");shoes.PrimaryColor=ColorFamily.Beige;
        var result=OutfitProposalSearch.Find(sweater,[sweater,shirt,pants,shoes],OutfitOccasion.Daily,PaletteIntent.Balanced);
        Assert.True(result.Outfit.IsComplete);
        Assert.Contains(result.Outfit.Items,i=>i.Id=="P");
        Assert.DoesNotContain(result.Outfit.Items,i=>i.Id=="S");
    }

    [Fact]
    public void SweatshirtPrefersCompatibleTshirtEvenWhenShirtHasCloserStyleAffinity()
    {
        var sweatshirt=Item("H","Sudadera");var shirt=Item("A","Camisa");
        var tshirt=Item("Z","Camiseta");tshirt.SetStyleProfile(GarmentStyleProfile.SmartCasual);
        var composer=new OutfitComposer([sweatshirt,shirt,tshirt,Item("P","Pantalón"),Item("F","Zapatillas")],"H");
        Assert.Equal("Z",composer.Selected(OutfitSlot.Base)?.Id);
    }

    [Fact]
    public void PantsCanUseSweaterWhenNoBaseIsAvailable()
    {
        var composer = new OutfitComposer(Wardrobe().Where(i => i.Id != "S").ToArray(), "P");
        Assert.True(composer.Build().IsComplete);
        Assert.NotNull(composer.Selected(OutfitSlot.MidLayer));
        Assert.Null(composer.Selected(OutfitSlot.Base));
    }
}
