using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class AdaptiveOutfitEditorTests
{
    private static readonly DateOnly Day=new(2026,11,9);
    [Fact]
    public async Task LargeWardrobeCompletesInitialCoatOutfitWithinProductionSearchBudget()
    {
        var seed=TodayOutfitRotationTests.Catalog(1);
        var templates=new[]{seed.Garments["T00"],seed.Garments["B"],seed.Garments["F"]};
        var garments=Enumerable.Range(0,1000).ToDictionary(i=>"G"+i.ToString("D4"),
            i=>templates[i%3] with {Id="G"+i.ToString("D4"),Photos=[]});
        garments["COAT"]=templates[0] with {Id="COAT",Category="Chaqueta",PrimaryColor=ColorFamily.Navy,Photos=[]};
        var catalog=seed with {Garments=garments};

        var session=await OutfitEditorSession.CreateAsync(catalog,"COAT",new Clock(),default);

        Assert.True(session.Composer!.Build().IsComplete);
        Assert.Equal("COAT",session.Composer.Selected(OutfitSlot.Outerwear)!.Id);
        Assert.NotNull(session.Composer.Selected(OutfitSlot.Base));
        Assert.NotNull(session.Composer.Selected(OutfitSlot.Bottoms));
        Assert.NotNull(session.Composer.Selected(OutfitSlot.Footwear));
        Assert.Empty(catalog.Outbox);
        Assert.Empty(catalog.WearHistory);
    }

    [Fact]
    public async Task NewWebOutfitUsesConfirmedLookWithoutSavingOrCreatingALike()
    {
        var catalog=Catalog();
        var used=catalog with { WearLooks=[Look()] };
        var session=await OutfitEditorSession.CreateAsync(used,"T00",new Clock(),default);
        Assert.Contains("Z",session.IntendedIds);
        Assert.DoesNotContain("B",session.IntendedIds);
        Assert.Contains("T00",session.IntendedIds);
        Assert.Contains("F",session.IntendedIds);
        Assert.False(session.IsDirty);
        Assert.Empty(used.OutfitPreferences);
        Assert.Empty(used.WearHistory);
        Assert.Empty(used.Outbox);
        Assert.Empty(used.Outfits);
    }
    [Fact]
    public async Task RefreshedActualWearAndItsRemovalReorderOnlyTheChosenSlot()
    {
        var catalog=Catalog();
        var session=OutfitEditorSession.FromProposal(catalog,"T00",["T00","B","F"],OutfitOccasion.Daily,new Clock());
        foreach(var slot in session.ChangeSlots.ToArray())session.SetChangeSelected(slot,false);
        session.SetChangeSelected(OutfitSlot.Bottoms,true);
        session.Refresh(catalog with { WearLooks=[Look()] });
        Assert.Equal(1,await session.ChangeSelectedAsync(default));
        Assert.Contains("Z",session.IntendedIds);
        Assert.Contains("T00",session.IntendedIds);
        Assert.Contains("F",session.IntendedIds);
        session.Refresh(catalog);
        Assert.Equal(1,await session.ChangeSelectedAsync(default));
        Assert.Contains("B",session.IntendedIds);
        Assert.DoesNotContain("Z",session.IntendedIds);
        Assert.Empty(catalog.Outbox);
        Assert.Empty(catalog.WearHistory);
        Assert.Empty(catalog.OutfitPreferences);
    }
    private static LocalWardrobeState Catalog()
    {
        var catalog=TodayOutfitRotationTests.Catalog(1);
        return catalog with { Garments=new Dictionary<string,GarmentSnapshot>(catalog.Garments){["Z"]=catalog.Garments["B"] with {Id="Z"}} };
    }
    private static WearLookSnapshot Look()=>new(Guid.Parse("11111111-2222-4333-8444-555555555555"),Day.AddDays(-5),["T00","Z","F"],null,null,1,false);
    private sealed class Clock:TimeProvider{public override DateTimeOffset GetUtcNow()=>new(2026,11,9,10,0,0,TimeSpan.Zero);}
}
