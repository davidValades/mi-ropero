using Wardrobe.Domain;
using Xunit;
namespace Wardrobe.Domain.Tests;
public class StyledOutfitTests
{
    [Fact]
    public void DesktopDefaultsStillExcludeSwimwearProposals()
    {
        var anchor = Item("B", "Bañador", ColorFamily.Navy);
        Assert.Empty(StyledOutfitEngine.GetFor(anchor, [anchor, Item("T", "Camiseta", ColorFamily.White),
            Item("S", "Zapatillas", ColorFamily.White)]));
    }

    [Fact]
    public void SwimwearProposalsKeepTheBaseAndDoNotAddTrousersCoatsOrFormalShoes()
    {
        var anchor = Item("B", "Bañador", ColorFamily.Navy);
        var proposals = StyledOutfitEngine.GetFor(anchor, [anchor, Item("T", "Camiseta", ColorFamily.White),
            Item("S", "Zapatillas", ColorFamily.Cream), Item("P", "Chino", ColorFamily.White),
            Item("J", "Chaqueta", ColorFamily.White), Item("F", "Zapatos", ColorFamily.White)], includeSwimwear: true);
        Assert.Equal(3, proposals.Count);
        var balanced = proposals.Single(p => p.Intent == PaletteIntent.Balanced);
        Assert.True(balanced.StyleAvailable);
        Assert.True(balanced.Outfit.IsComplete);
        Assert.Equal(new[] { "B", "S", "T" }, balanced.Outfit.Items.Select(item => item.Id).Order());
        Assert.All(proposals.Where(p => p.Intent != PaletteIntent.Balanced), proposal =>
        {
            // White/cream companions cannot be relabelled tonal or contrast.
            Assert.False(proposal.StyleAvailable);
            Assert.Contains(proposal.Outfit.Items, item => item.Id == "B");
            Assert.DoesNotContain(proposal.Outfit.Items, item => item.Id is "P" or "J" or "F");
        });
    }

    private static ClothingItem Item(string id,string category,ColorFamily color)
    { var i=ClothingItem.Create(id,category); i.SetStyleProfile(GarmentStyleProfile.Casual); i.PrimaryColor=color; return i; }
    [Fact]
    public void ThreeStylesUseRealDifferentColorStrategiesAndKeepAnchor()
    {
        var anchor=Item("P","Chino",ColorFamily.Navy);
        ClothingItem[] items=[anchor,Item("N","Camisa",ColorFamily.White),Item("T","Camisa",ColorFamily.LightBlue),Item("A","Camisa",ColorFamily.Mustard),Item("S","Zapatos",ColorFamily.Cream)];
        var proposals=StyledOutfitEngine.GetFor(anchor,items);
        Assert.Equal(3,proposals.Count);
        Assert.Equal(new[]{"Fácil y equilibrada","Tonal y análoga","Contraste medido"},proposals.Select(proposal=>proposal.Name));
        Assert.Equal(new[]{PaletteIntent.Balanced,PaletteIntent.Related,PaletteIntent.Accent},proposals.Select(proposal=>proposal.Intent));
        Assert.Contains(proposals[0].Outfit.Items,i=>i.Id=="N");
        Assert.Contains(proposals[1].Outfit.Items,i=>i.Id=="T");
        Assert.Contains(proposals[2].Outfit.Items,i=>i.Id=="A");
        Assert.All(proposals,p=>Assert.Contains(p.Outfit.Items,i=>i.Id=="P"));
        Assert.All(proposals,p=>Assert.True(p.Outfit.IsComplete));
    }
    [Fact]
    public void AccentCanBeFootwearWhenThatAllowsACompleteOutfit()
    {
        var anchor=Item("P","Chino",ColorFamily.Navy);
        var proposal=StyledOutfitEngine.GetFor(anchor,[anchor,Item("A","Camisa",ColorFamily.Mustard),Item("N","Camisa",ColorFamily.White),Item("S","Zapatos",ColorFamily.Burgundy)])[2];
        Assert.True(proposal.Outfit.IsComplete);
        Assert.Equal(new[]{"N","P","S"},proposal.Outfit.Items.Select(i=>i.Id).Order().ToArray());
    }
    [Fact]
    public void ContrastUsesOneAccentAndDoesNotReplaceMissingNeutralWithSecondAccent()
    {
        var anchor=Item("P","Chino",ColorFamily.Navy);
        var proposal=StyledOutfitEngine.GetFor(anchor,[anchor,Item("T","Camisa",ColorFamily.Mustard),Item("S","Zapatos",ColorFamily.Burgundy)])[2];
        Assert.Equal(2,proposal.Outfit.Items.Count);
        Assert.Single(proposal.Outfit.MissingGroups);
        Assert.False(proposal.Outfit.IsComplete);
        Assert.True(proposal.StyleAvailable);
    }
    [Fact]
    public void MissingStyleDoesNotInventItAndLaundryIsExcluded()
    {
        var anchor=Item("P","Chino",ColorFamily.Navy);
        var dirty=Item("A","Camisa",ColorFamily.Mustard); dirty.Availability=Availability.Laundry;
        var proposals=StyledOutfitEngine.GetFor(anchor,[anchor,dirty]);
        Assert.All(proposals,p=>{Assert.False(p.StyleAvailable); Assert.Single(p.Outfit.Items); Assert.False(p.Outfit.IsComplete);});
        anchor.PrimaryColor=ColorFamily.Unknown;
        Assert.Empty(StyledOutfitEngine.GetFor(anchor,[anchor]));
        anchor.PrimaryColor=ColorFamily.Navy; anchor.Availability=Availability.Retired;
        Assert.Empty(StyledOutfitEngine.GetFor(anchor,[anchor]));
    }
}
