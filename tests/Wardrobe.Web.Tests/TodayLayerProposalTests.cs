using Wardrobe.Domain;
using Wardrobe.Today.Models;
using Wardrobe.Web.State;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class TodayLayerProposalTests
{
    private static ClothingItem Item(string id,string category)
    {
        var item=ClothingItem.Create(id,category);item.PrimaryColor=ColorFamily.White;
        item.SetStyleProfile(GarmentStyleProfile.Casual);item.SleeveLength=SleeveLength.Short;return item;
    }
    [Theory]
    [InlineData(ThermalBand.Cold)]
    [InlineData(ThermalBand.Cool)]
    public void ColdAndCoolIdeasIncludeBothBaseAndSweaterWhenAvailable(ThermalBand band)
    {
        var items=new[]{Item("S","Camiseta"),Item("J","Jersey"),Item("P","Pantalón"),Item("F","Zapatillas")};
        items[0].PrimaryColor=ColorFamily.Navy;items[1].PrimaryColor=ColorFamily.Cream;items[3].PrimaryColor=ColorFamily.Gray;
        var catalog=new Wardrobe.Today.TodayCatalogInput(Guid.NewGuid(),"test",items,[]);
        var proposals=new Wardrobe.Today.TodayOutfitService().Generate(catalog,new(band,false,false,false,false),new(2026,10,8),OutfitOccasion.Daily);
        Assert.NotEmpty(proposals);
        Assert.All(proposals,p=>{Assert.Contains("S",p.ItemIds);Assert.Contains("J",p.ItemIds);});
    }
    [Fact] public void HotIdeasDoNotAddSweaterJustBecauseItExists()
    {
        var items=new[]{Item("S","Camiseta"),Item("J","Jersey"),Item("P","Pantalón"),Item("F","Zapatillas")};
        items[0].PrimaryColor=ColorFamily.Navy;items[1].PrimaryColor=ColorFamily.Cream;items[3].PrimaryColor=ColorFamily.Gray;
        var catalog=new Wardrobe.Today.TodayCatalogInput(Guid.NewGuid(),"test",items,[]);
        var proposals=new Wardrobe.Today.TodayOutfitService().Generate(catalog,new(ThermalBand.Hot,false,false,false,false),new(2026,10,8),OutfitOccasion.Daily);
        Assert.NotEmpty(proposals);Assert.All(proposals,p=>Assert.DoesNotContain("J",p.ItemIds));
    }

    [Fact] public void NewEditorUsesColdLayersWithoutChangingSavedOutfitsOrMakingDraftDirty()
    {
        var catalog=WebFixtures.EditingWardrobe();var garments=catalog.Garments.ToDictionary();
        garments["W001"]=garments["W001"] with {PrimaryColor=ColorFamily.Navy};
        garments["W003"]=garments["W003"] with {PrimaryColor=ColorFamily.Gray};
        garments["J"]=garments["W001"] with {Id="J",Category="Jersey",PrimaryColor=ColorFamily.Cream};
        catalog=catalog with {Garments=garments};
        var session=OutfitEditorSession.CreateForWeather(catalog,"W001",new(ThermalBand.Cool,false,false,false,false));
        Assert.Equal("J",session.Composer!.Selected(OutfitSlot.MidLayer)?.Id);
        Assert.False(session.IsDirty);Assert.DoesNotContain("J",catalog.Outfits["O001"].ItemIds);
        session.Choose(OutfitSlot.MidLayer,null);
        session.SetChangeSelected(OutfitSlot.Footwear,true);session.ChangeSelected();
        Assert.Null(session.Composer.Selected(OutfitSlot.MidLayer));
        var hot=OutfitEditorSession.CreateForWeather(catalog,"W001",new(ThermalBand.Hot,false,false,false,false));
        Assert.Null(hot.Composer!.Selected(OutfitSlot.MidLayer));
    }

    [Fact] public void DelayedWeatherOnlyEnrichesPristineDraftAndNeverReplacesExistingPieces()
    {
        var catalog=WebFixtures.EditingWardrobe();var garments=catalog.Garments.ToDictionary();
        garments["W001"]=garments["W001"] with {PrimaryColor=ColorFamily.Navy};
        garments["W003"]=garments["W003"] with {PrimaryColor=ColorFamily.Gray};
        garments["J"]=garments["W001"] with {Id="J",Category="Jersey",PrimaryColor=ColorFamily.Cream};
        catalog=catalog with {Garments=garments};var climate=new TodayClimateContext(ThermalBand.Cool,false,false,false,false);
        var session=OutfitEditorSession.Create(catalog,"W001");var pants=session.Composer!.Selected(OutfitSlot.Bottoms)?.Id;
        var footwear=session.Composer.Selected(OutfitSlot.Footwear)?.Id;
        Assert.True(session.SuggestInitialWeatherLayers(climate));
        Assert.Equal("J",session.Composer.Selected(OutfitSlot.MidLayer)?.Id);
        Assert.Equal(pants,session.Composer.Selected(OutfitSlot.Bottoms)?.Id);Assert.Equal(footwear,session.Composer.Selected(OutfitSlot.Footwear)?.Id);
        Assert.False(session.IsDirty);
        var manual=OutfitEditorSession.Create(catalog,"W001");manual.Name="Estoy editando";
        Assert.False(manual.SuggestInitialWeatherLayers(climate));Assert.Null(manual.Composer!.Selected(OutfitSlot.MidLayer));
        var prepared=OutfitEditorSession.Create(catalog,"W001");prepared.SelectVariationStyle(PaletteIntent.Related);
        Assert.False(prepared.SuggestInitialWeatherLayers(climate));Assert.Null(prepared.Composer!.Selected(OutfitSlot.MidLayer));
    }
}
