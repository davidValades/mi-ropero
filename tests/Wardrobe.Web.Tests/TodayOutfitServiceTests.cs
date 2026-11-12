using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Today;
using Wardrobe.Web.State;
using Xunit;

namespace Wardrobe.Web.Tests;
public sealed class TodayOutfitServiceTests
{
    [Fact] public void TodayReferenceRotationVisitsAllEquivalentTopsAcrossRefresh()
    {
        var catalog=WebFixtures.EditingWardrobe();
        var garments=catalog.Garments.ToDictionary();
        garments["W001"]=garments["W001"] with {PrimaryColor=ColorFamily.Navy};
        garments["W002"]=garments["W002"] with {PrimaryColor=ColorFamily.White};
        garments["W003"]=garments["W003"] with {PrimaryColor=ColorFamily.Cream};
        garments.Remove("W004");
        for(var i=1;i<=4;i++) garments[$"T{i}"]=garments["W001"] with {Id=$"T{i}"};
        catalog=catalog with {Garments=garments};
        var session=OutfitEditorSession.FromProposal(catalog,"W001",["W001","W002","W003"],OutfitOccasion.Daily);
        session.SetChangeSelected(OutfitSlot.Base,true);
        var seen=new HashSet<string>{"W001"};
        for(var i=0;i<4;i++)
        {
            Assert.Equal(1,session.ChangeSelected());
            Assert.True(seen.Add(session.Composer!.Selected(OutfitSlot.Base)!.Id),"Repeated a reference before all alternatives were shown.");
            session.Refresh(catalog);
        }
        Assert.Equal(5,seen.Count);
    }

    [Fact] public void TodayUnavailableSwimsuitCanBeRepairedWithoutChangingOutfitTopology()
    {
        var catalog=WebFixtures.EditingWardrobe();
        var session=OutfitEditorSession.FromProposal(catalog,"W005",["W004","W005","W003"],OutfitOccasion.Daily);
        var garments=catalog.Garments.ToDictionary();
        garments["W005"]=garments["W005"] with {Availability=Availability.Laundry};
        session.Refresh(catalog with {Garments=garments});
        Assert.Equal(OutfitSlot.Swimwear,session.RequiredRepairGroup);
        Assert.True(session.RequiresBaseRepair);
        session.RepairBase("W006");
        Assert.Equal(new[]{"W003","W004","W006"},session.IntendedIds.Order());
        Assert.Contains(OutfitSlot.Swimwear,session.Composer!.ActiveSlots);
        Assert.DoesNotContain(OutfitSlot.Bottoms,session.Composer.ActiveSlots);
        Assert.False(session.Composer.IsLocked(OutfitSlot.Swimwear));
    }

    [Theory]
    [InlineData(PaletteIntent.Related)]
    [InlineData(PaletteIntent.Accent)]
    public void TodayCopiesKeepPreparedModeAndVoluntaryLocks(PaletteIntent mode)
    {
        var session=OutfitEditorSession.FromProposal(WebFixtures.EditingWardrobe(),"W001",["W001","W002","W003"],OutfitOccasion.Daily);
        session.SelectVariationStyle(mode);
        session.SetPieceLocked(OutfitSlot.Footwear,true);
        foreach(var copy in new[]{session.CopyDraft(),session.CaptureForSave()})
        {
            Assert.Equal(mode,copy.VariationStyle);
            Assert.True(copy.Composer!.IsLocked(OutfitSlot.Footwear));
            Assert.False(copy.Composer.IsLocked(OutfitSlot.Base));
        }
    }

    [Theory]
    [InlineData(PaletteIntent.Balanced,ColorFamily.White)]
    [InlineData(PaletteIntent.Related,ColorFamily.LightBlue)]
    [InlineData(PaletteIntent.Accent,ColorFamily.Mustard)]
    public void TodayReferenceCanVaryInEveryModeWithoutChangingUnmarkedPieces(PaletteIntent mode, ColorFamily bottoms)
    {
        var catalog=WebFixtures.EditingWardrobe();
        var garments=catalog.Garments.ToDictionary();
        garments["W001"]=garments["W001"] with {PrimaryColor=ColorFamily.Navy};
        garments["W004"]=garments["W001"] with {Id="W004"};
        garments["W002"]=garments["W002"] with {PrimaryColor=bottoms};
        garments["W003"]=garments["W003"] with {PrimaryColor=ColorFamily.Cream};
        catalog=catalog with {Garments=garments};
        var session=OutfitEditorSession.FromProposal(catalog,"W001",["W001","W002","W003"],OutfitOccasion.Daily);
        session.SelectVariationStyle(mode);
        session.SetChangeSelected(OutfitSlot.Base,true);
        Assert.Equal(1,session.ChangeSelected());
        Assert.Equal(new[] {"W002","W003","W004"},session.IntendedIds.Order());
        Assert.Equal(mode,session.ActiveStyle);
        Assert.Null(session.Composer!.Selected(OutfitSlot.Outerwear));
    }

    [Fact] public void TodayStyleIdeasUseTheNewReferenceAfterManualReplacement()
    {
        var catalog=WebFixtures.EditingWardrobe();
        var session=OutfitEditorSession.FromProposal(catalog,"W001",["W001","W002","W003"],OutfitOccasion.Daily);
        _ = session.Proposals;
        session.Choose(OutfitSlot.Base,"W004");
        Assert.All(session.Proposals,p=>Assert.Contains("W004",p.Outfit.Items.Select(i=>i.Id)));
    }

    [Fact] public void TodayVoluntaryLockSurvivesRefreshAndCanBeReleasedWithoutEditingTheOutfit()
    {
        var catalog = WebFixtures.EditingWardrobe();
        var session = OutfitEditorSession.FromProposal(catalog,"W001",["W001","W002","W003"],OutfitOccasion.Daily);
        session.SetPieceLocked(OutfitSlot.Base,true);
        session.Refresh(catalog);
        Assert.True(session.Composer!.IsLocked(OutfitSlot.Base));
        Assert.False(session.IsDirty);
        session.SetPieceLocked(OutfitSlot.Base,false);
        session.RefreshAvailability();
        Assert.False(session.Composer!.IsLocked(OutfitSlot.Base));
        session.SetChangeSelected(OutfitSlot.Base,true);
        Assert.Contains(OutfitSlot.Base,session.ChangeSlots);
        Assert.False(session.IsDirty);
    }

    [Fact] public void TodayProposalAllowsReplacingItsReferenceAndKeepsReplacementAfterRefreshAndCopy()
    {
        var catalog = WebFixtures.EditingWardrobe();
        var session = OutfitEditorSession.FromProposal(catalog,"W001",["W001","W002","W003"],OutfitOccasion.Daily);
        Assert.False(session.Composer!.IsLocked(OutfitSlot.Base));
        session.Choose(OutfitSlot.Base,"W004");
        session.Refresh(catalog);
        session.RefreshAvailability();
        Assert.Equal("W004",session.Composer!.Selected(OutfitSlot.Base)!.Id);
        Assert.DoesNotContain("W001",session.IntendedIds);
        Assert.False(session.Composer.IsLocked(OutfitSlot.Base));
        Assert.Equal("W004",session.CaptureForSave().Composer!.Selected(OutfitSlot.Base)!.Id);
        Assert.False(session.CopyDraft().Composer!.IsLocked(OutfitSlot.Base));
        Assert.True(session.IsDirty);
        Assert.Empty(catalog.Outbox);
    }

    [Fact] public void TodayVariationCanChangeAllThreeOccupiedPiecesIncludingReference()
    {
        var catalog = WebFixtures.EditingWardrobe();
        var garments = catalog.Garments.ToDictionary();
        foreach (var id in new[] {"W002","W003","W004"}) garments[id] = garments[id] with {PrimaryColor=ColorFamily.White};
        // The replacement reference keeps an actually Balanced palette; an all-white
        // look belongs to the Related mode in the shared color table.
        garments["W004"] = garments["W004"] with { PrimaryColor = ColorFamily.Green };
        garments["P2"] = garments["W002"] with {Id="P2"};
        garments["S2"] = garments["W003"] with {Id="S2"};
        catalog = catalog with {Garments=garments};
        var session = OutfitEditorSession.FromProposal(catalog,"W001",["W001","W002","W003"],OutfitOccasion.Daily);
        session.SelectAllChanges();
        Assert.Equal(3,session.ChangeSlots.Count);
        Assert.Equal(3,session.ChangeSelected());
        Assert.Equal(new[] {"P2","S2","W004"},session.IntendedIds.Order());
        Assert.Null(session.Composer!.Selected(OutfitSlot.Outerwear));
        Assert.Equal(PaletteIntent.Balanced,session.ActiveStyle);
        session.Refresh(catalog);
        Assert.Equal(new[] {"P2","S2","W004"},session.Composer!.Build().Items.Select(i=>i.Id).Order());
        Assert.True(session.UndoVariation());
        Assert.Equal(new[] {"W001","W002","W003"},session.IntendedIds.Order());
        Assert.False(session.Composer!.IsLocked(OutfitSlot.Base));
    }

    [Fact] public void GarmentBasedCreationStillProtectsItsBase()
    {
        var session = OutfitEditorSession.Create(WebFixtures.EditingWardrobe(),"W001");
        Assert.True(session.Composer!.IsLocked(OutfitSlot.Base));
        session.SelectAllChanges();
        Assert.DoesNotContain(OutfitSlot.Base,session.ChangeSlots);
        Assert.Throws<InvalidOperationException>(()=>session.Choose(OutfitSlot.Base,"W004"));
    }

    private static readonly DateOnly Day=new(2026,10,5);
    private static TodayClimateContext Climate(ThermalBand band) => new(band,false,false,false,false);

    [Fact]
    public async Task FixedBottomsAndShoesUseAnAvailableLayerWhenCold()
    {
        var catalog = WebFixtures.EditingWardrobe();
        var garments = catalog.Garments.ToDictionary();
        garments["J001"] = garments["W001"] with { Id = "J001", Category = "Jersey", PrimaryColor = ColorFamily.Gray };
        catalog = catalog with { Garments = garments };
        var service = new TodayOutfitService();
        var batch = await service.GenerateBatchAsync(catalog, Climate(ThermalBand.Cold), Day, OutfitOccasion.Daily, default, ["W002", "W003"]);
        Assert.NotEmpty(batch.Proposals);
        Assert.All(batch.Proposals, proposal =>
        {
            Assert.Contains("W002", proposal.ItemIds);
            Assert.Contains("W003", proposal.ItemIds);
            Assert.True(proposal.WeatherAdjusted);
            Assert.Contains(proposal.ItemIds, id => id is "J001" or "W007");
        });
        Assert.Equal(service.InputKey(catalog, TodayClimateContext.Empty, Day, OutfitOccasion.Daily, ["W002", "W003"]),
            service.InputKey(catalog, TodayClimateContext.Empty, Day, OutfitOccasion.Daily, ["W003", "W002"]));
        Assert.NotEqual(service.InputKey(catalog, TodayClimateContext.Empty, Day, OutfitOccasion.Daily, ["W002", "W003"]),
            service.InputKey(catalog, TodayClimateContext.Empty, Day, OutfitOccasion.Daily));
    }

    [Fact]
    public async Task UnavailableFixedGarmentDoesNotFallBackToAnotherGarment()
    {
        var catalog = WebFixtures.EditingWardrobe();
        var garments = catalog.Garments.ToDictionary();
        garments["W004"] = garments["W004"] with { Availability = Availability.Laundry };
        var service = new TodayOutfitService();
        var batch = await service.GenerateBatchAsync(catalog with { Garments = garments }, TodayClimateContext.Empty, Day,
            OutfitOccasion.Daily, default, ["W004"]);
        Assert.Empty(batch.Proposals);
        Assert.False(batch.IsPartial);
        Assert.NotEmpty(service.Generate(catalog with { Garments = garments }, TodayClimateContext.Empty, Day, OutfitOccasion.Daily));
    }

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
