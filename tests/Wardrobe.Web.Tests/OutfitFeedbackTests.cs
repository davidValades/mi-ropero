using Wardrobe.Domain;
using Wardrobe.Today;
using Wardrobe.Today.Models;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class OutfitFeedbackTests
{
    private static readonly DateTimeOffset Now = new(2026,10,8,12,0,0,TimeSpan.Zero);
    private static ClothingItem Item(string id, string category, ColorFamily color = ColorFamily.White,
        GarmentStyleProfile style = GarmentStyleProfile.Casual)
    {
        var item = ClothingItem.Create(id, category); item.PrimaryColor = color; item.SetStyleProfile(style); return item;
    }
    private static ClothingItem[] Outfit() => [Item("S","Camisa",ColorFamily.Navy), Item("P","Pantalón",ColorFamily.Beige), Item("F","Zapatillas")];
    private static OutfitFeedback Rate(ClothingItem[] items, PaletteIntent? mode = null, TodayClimateContext? climate = null,
        OutfitOccasion? occasion = OutfitOccasion.Daily, int missing = 0)
        => OutfitFeedbackService.Evaluate(items,items.FirstOrDefault(),occasion,mode,climate ?? TodayClimateContext.Empty,Now,missing);
    private static OutfitFeedbackDimension Dimension(OutfitFeedback feedback, OutfitFeedbackArea area)
        => Assert.Single(feedback.Dimensions,d=>d.Area==area);

    [Fact] public void CompleteCompatibleOutfitHasCoherenceScoreButNoInventedWeather()
    {
        var rating=Rate(Outfit(),PaletteIntent.Balanced);
        Assert.Equal(100,rating.Score); Assert.True(rating.IsPartial);
        Assert.Null(Dimension(rating,OutfitFeedbackArea.Weather).Score);
        Assert.Empty(rating.Tips);
    }
    [Fact] public void EmptyOutfitHasNoNumericRating() { Assert.Null(Rate([]).Score); Assert.True(Rate([]).IsPartial); }
    [Theory]
    [InlineData(PaletteIntent.Related,ColorFamily.LightBlue)]
    [InlineData(PaletteIntent.Accent,ColorFamily.Burgundy)]
    public void ValidTonalAndContrastAreBothFullyRated(PaletteIntent mode,ColorFamily color)
    {
        var items=Outfit(); items[1].PrimaryColor=color;
        Assert.Equal(100,Dimension(Rate(items,mode),OutfitFeedbackArea.Color).Score);
    }
    [Fact] public void WrongPaletteGetsAdviceInsteadOfBeingRatedAsValid()
    {
        var items=Outfit(); items[1].PrimaryColor=ColorFamily.Burgundy;
        var feedback=Rate(items,PaletteIntent.Related);
        Assert.True(Dimension(feedback,OutfitFeedbackArea.Color).Score<100);
        Assert.Contains(feedback.Tips,t=>t.Contains("tonal",StringComparison.OrdinalIgnoreCase));
    }
    [Fact] public void UnknownColorIsNotInvented()
    {
        var items=Outfit(); items[1].PrimaryColor=ColorFamily.Unknown;
        var feedback=Rate(items); Assert.True(feedback.IsPartial);
        Assert.Null(Dimension(feedback,OutfitFeedbackArea.Color).Score);
    }
    [Fact] public void KnownStyleMismatchStillAppearsAlongsideUnknownStyle()
    {
        var items=Outfit();items[0].SetStyleProfile(GarmentStyleProfile.Dress);
        items[1].SetStyleProfile(GarmentStyleProfile.Unknown);items[2].SetStyleProfile(GarmentStyleProfile.Training);
        var feedback=Rate(items);Assert.True(feedback.IsPartial);
        Assert.True(Dimension(feedback,OutfitFeedbackArea.Style).Score<100);
        Assert.Contains(feedback.Tips,t=>t.Contains("deportivo",StringComparison.OrdinalIgnoreCase));
    }
    [Fact] public void UnknownStyleWithoutKnownMismatchHasNoStyleScore()
    {
        var items=Outfit();items[2].SetStyleProfile(GarmentStyleProfile.Unknown);
        Assert.Null(Dimension(Rate(items),OutfitFeedbackArea.Style).Score);
    }
    [Theory]
    [InlineData("Jersey","camisa")]
    [InlineData("Sudadera","camiseta")]
    public void MissingBaseUnderLayerGetsActionableAdvice(string category,string advice)
    {
        var items=Outfit();items[0]=Item("J",category);
        var feedback=Rate(items);
        Assert.True(Dimension(feedback,OutfitFeedbackArea.Layers).Score<100);
        Assert.Contains(feedback.Tips,t=>t.Contains(advice,StringComparison.OrdinalIgnoreCase));
        var withBase=items.Append(Item("T","Camiseta")).ToArray();
        Assert.True(Rate(withBase).Score>feedback.Score);
    }
    [Fact] public void LaundryWarningIsSeparateAndDoesNotLowerCoherence()
    {
        var items=Outfit();var before=Rate(items);
        items[1].Availability=Availability.Laundry;
        var after=Rate(items);Assert.Equal(before.Score,after.Score); Assert.Single(after.AvailabilityWarnings);
    }

    [Fact]
    public void LayerFeedbackAcceptsAStandaloneHighNeckAndWarnsAboutTheCollaredBase()
    {
        var items = Outfit();
        var sweater = Item("J", "Jersey", ColorFamily.Navy);
        sweater.Model = "Cuello alto";
        var standalone = Dimension(Rate([sweater, items[1], items[2]]), OutfitFeedbackArea.Layers);
        var withShirt = Dimension(Rate([.. items, sweater]), OutfitFeedbackArea.Layers);

        Assert.Equal(100, standalone.Score);
        Assert.Null(standalone.Advice);
        Assert.True(withShirt.Score < 100);
        Assert.Contains("cuello alto", withShirt.Advice);
    }

    [Fact]
    public void LayerFeedbackSuggestsALighterLayerWithSummerTrousers()
    {
        var items = Outfit();
        items[1].Materials = "Lino";
        items[1].Season = "Primavera, Verano";
        var sweater = Item("J", "Jersey", ColorFamily.Navy);
        sweater.Materials = "Lana";
        var feedback = Dimension(Rate([.. items, sweater]), OutfitFeedbackArea.Layers);

        Assert.True(feedback.Score < 100);
        Assert.Contains("capa ligera", feedback.Advice);
    }
    [Fact] public void ColdWeatherPenalizesMissingLayersButHotWeatherPenalizesExtraLayers()
    {
        var cold=new TodayClimateContext(ThermalBand.Cold,false,false,false,false);
        var hot=cold with {Band=ThermalBand.Hot};var items=Outfit();
        Assert.True(Dimension(Rate(items,climate:cold),OutfitFeedbackArea.Weather).Score<100);
        var layered=items.Append(Item("J","Jersey")).ToArray();
        Assert.Equal(100,Dimension(Rate(layered,climate:cold),OutfitFeedbackArea.Weather).Score);
        Assert.True(Dimension(Rate(layered,climate:hot),OutfitFeedbackArea.Weather).Score<100);
    }
    [Fact] public void MissingGarmentIsPartialAndDoesNotMasqueradeAsComplete()
    {
        var feedback=Rate(Outfit(),missing:1);Assert.True(feedback.IsPartial);
        Assert.True(Dimension(feedback,OutfitFeedbackArea.Structure).Score<100);
    }
    [Fact] public void DuplicateIdsDoNotImproveRatingAndTipsNeverExceedTwo()
    {
        var items=Outfit();Assert.Equal(Rate(items).Score,Rate([..items,items[0]]).Score);
        items[0]=Item("J","Jersey",ColorFamily.Green,GarmentStyleProfile.Dress);
        items[2].SetStyleProfile(GarmentStyleProfile.Training);
        var feedback=Rate([items[0],items[2]],PaletteIntent.Accent,new(ThermalBand.Hot,false,false,false,false));
        Assert.InRange(feedback.Tips.Count,1,2);Assert.InRange(feedback.Score!.Value,0,100);
    }
    [Fact] public void SavedOutfitWithoutOccasionDoesNotInventAnEvent()
    {
        var items=Outfit();items[0].SetStyleProfile(GarmentStyleProfile.SmartCasual);
        var feedback=Rate(items,occasion:null);Assert.Equal(100,Dimension(feedback,OutfitFeedbackArea.Style).Score);
        Assert.True(feedback.IsPartial);
    }

    [Fact] public void OccasionAdviceIdentifiesThePieceThatDoesNotFitInsteadOfBlamingSportsShoes()
    {
        var items=Outfit();items[1].SetStyleProfile(GarmentStyleProfile.Training);items[2].SetStyleProfile(GarmentStyleProfile.Training);
        var feedback=Rate(items,occasion:OutfitOccasion.Sport);
        Assert.Contains(feedback.Tips,t=>t.Contains("Camisa",StringComparison.OrdinalIgnoreCase));
        Assert.Contains(feedback.Tips,t=>t.Contains("Deportivo",StringComparison.OrdinalIgnoreCase));
    }

    [Fact] public void UnknownColorDoesNotHideKnownPaletteViolationOrImproveItsScore()
    {
        var items=Outfit();items[1].PrimaryColor=ColorFamily.Burgundy;
        var before=Rate(items,PaletteIntent.Balanced);items[2].PrimaryColor=ColorFamily.Unknown;
        var after=Rate(items,PaletteIntent.Balanced);
        Assert.True(after.IsPartial);Assert.Equal(before.Score,after.Score);
        Assert.Equal(60,Dimension(after,OutfitFeedbackArea.Color).Score);
    }
    [Fact] public void CoolingLaterSuggestsAnOptionalLayerRatherThanGivingPerfectWeatherScore()
    {
        var feedback=Rate(Outfit(),climate:new(ThermalBand.Mild,false,false,false,true));
        Assert.True(Dimension(feedback,OutfitFeedbackArea.Weather).Score<100);
        Assert.Contains(feedback.Tips,t=>t.Contains("refrescar",StringComparison.OrdinalIgnoreCase));
    }
}
