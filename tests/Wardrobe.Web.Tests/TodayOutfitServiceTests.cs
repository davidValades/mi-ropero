using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Today;
using Wardrobe.Web.State;
using Xunit;

namespace Wardrobe.Web.Tests;
public sealed class TodayOutfitServiceTests
{
    private static readonly DateOnly Day=new(2026,10,5);
    private static TodayClimateContext Climate(ThermalBand band) => new(band,false,false,false,false);
    [Fact] public void KnownSummerSeasonIsConsideredBeforeTwelveBaseSample()
    {
        var catalog = WebFixtures.OutfitReadyWardrobe();
        var garments = catalog.Garments.Where(p => p.Key != "W001").ToDictionary();
        garments["W003"] = garments["W003"] with { PrimaryColor = ColorFamily.White };
        for (var index = 0; index < 13; index++)
        {
            var id = $"A{index:000}";
            garments[id] = catalog.Garments["W001"] with { Id = id, Season = "Invierno" };
        }
        garments["SUMMER"] = catalog.Garments["W001"] with { Id = "SUMMER", Season = "Verano" };
        var day = Day.AddDays((14 - Day.DayNumber % 14) % 14);
        var result = new TodayOutfitService().Generate(catalog with { Garments = garments }, Climate(ThermalBand.Hot), day, OutfitOccasion.Daily);
        Assert.Contains(result, p => p.ItemIds.Contains("SUMMER") && p.WeatherAdjusted);
    }
    [Fact] public void AtMostThreeCompleteUniqueIdeas()
    {
        var catalog=WebFixtures.EditingWardrobe(); var result=new TodayOutfitService().Generate(catalog,TodayClimateContext.Empty,Day,OutfitOccasion.Daily);
        Assert.NotEmpty(result); Assert.InRange(result.Count,1,3);
        Assert.Equal(result.Count,result.Select(p=>string.Join("|",p.ItemIds.Order())).Distinct().Count());
        Assert.All(result,p=>Assert.True(OutfitEditorSession.FromProposal(catalog,p.BaseId,p.ItemIds,p.Occasion).Composer!.Build().IsComplete));
        Assert.Contains(result,p=>p.SourceOutfitId=="O001"); Assert.Empty(catalog.Outbox); Assert.Empty(catalog.WearHistory);
    }
    [Fact] public void StyleBeforeColorAndSwimIsNotBecauseOfHeat()
    {
        var catalog=WebFixtures.EditingWardrobe(); var garments=catalog.Garments.ToDictionary();
        foreach(var id in garments.Keys.ToArray()) garments[id]=garments[id] with {StyleProfile=GarmentStyleProfile.SmartCasual};
        garments["W003"]=garments["W003"] with {StyleProfile=GarmentStyleProfile.Training}; catalog=catalog with {Garments=garments};
        Assert.Empty(new TodayOutfitService().Generate(catalog,Climate(ThermalBand.Hot),Day,OutfitOccasion.Smart));
        var daily=new TodayOutfitService().Generate(WebFixtures.EditingWardrobe(),Climate(ThermalBand.Hot),Day,OutfitOccasion.Daily);
        Assert.All(daily,p=>Assert.DoesNotContain(p.ItemIds,id=>id is "W005" or "W006"));
    }
    [Fact] public void HotOmitsNewLayersAndUnknownDataStaysUnknown()
    {
        var result=new TodayOutfitService().Generate(WebFixtures.EditingWardrobe(),Climate(ThermalBand.Hot),Day,OutfitOccasion.Daily);
        Assert.NotEmpty(result); Assert.All(result,p=>Assert.DoesNotContain("W007",p.ItemIds));
        Assert.All(result,p=>Assert.DoesNotContain("impermeable",p.Reason,StringComparison.OrdinalIgnoreCase));
    }
    [Fact] public void ColdAndCoolPreferKnownLongBottomsAndLayers()
    {
        var catalog=WebFixtures.EditingWardrobe(); var garments=catalog.Garments.ToDictionary();
        garments["J001"]=garments["W001"] with {Id="J001",Category="Jersey",PrimaryColor=ColorFamily.Gray};
        catalog=catalog with {Garments=garments};
        var result=new TodayOutfitService().Generate(catalog,Climate(ThermalBand.Cold),Day,OutfitOccasion.Daily);
        Assert.NotEmpty(result); Assert.Contains(result,p=>p.ItemIds.Contains("J001")||p.ItemIds.Contains("W007"));
        Assert.All(result,p=>Assert.Contains("W002",p.ItemIds));
    }
    [Fact] public void SmallCatalogAndSavedOnlyDoNotDuplicate()
    {
        var catalog=WebFixtures.OutfitReadyWardrobe();
        catalog=catalog with {Outfits=new Dictionary<string,OutfitSnapshot>{["O1"]=new("O1","Uno",["W001","W002","W003"],false,0),["O2"]=new("O2","Dos",["W003","W001","W002"],false,0)}};
        Assert.Single(new TodayOutfitService().Generate(catalog,TodayClimateContext.Empty,Day,OutfitOccasion.Daily));
        var reduced=catalog with {Garments=catalog.Garments.Where(p=>p.Key!="W003").ToDictionary()};
        Assert.Empty(new TodayOutfitService().Generate(reduced,TodayClimateContext.Empty,Day,OutfitOccasion.Daily));
    }
    [Fact] public void ProposalOpensExactIndependentSession()
    {
        var catalog=WebFixtures.EditingWardrobe();
        var session=OutfitEditorSession.FromProposal(catalog,"W001",["W001","W002","W003"],OutfitOccasion.Daily);
        Assert.Equal(["W001","W002","W003"],session.IntendedIds.Order()); Assert.Null(session.Source); Assert.False(session.IsDirty);
        Assert.Equal(OutfitEditMode.Create,session.Mode); Assert.Null(session.Composer!.Selected(OutfitSlot.Outerwear));
        session.Name="Mi idea"; session.Refresh(catalog); Assert.Equal("Mi idea",session.Name); Assert.True(session.IsDirty);
        Assert.Empty(catalog.Outbox); Assert.Empty(catalog.WearHistory);
    }
    [Fact] public void UnavailablePieceRequiresRepair()
    {
        var catalog=WebFixtures.EditingWardrobe(); var garments=catalog.Garments.ToDictionary(); garments["W003"]=garments["W003"] with {Availability=Availability.Laundry};
        var session=OutfitEditorSession.FromProposal(catalog with {Garments=garments},"W001",["W001","W002","W003"],OutfitOccasion.Daily);
        Assert.Contains("W003",session.IntendedIds); Assert.NotEmpty(session.Issues); Assert.False(session.IsDirty);
    }
}
