using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.Auth;
using Wardrobe.Web.Tests.Fakes;
using Wardrobe.Web.Today;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class TodayIdeaReuseTests
{
    private static readonly DateOnly Day=new(2026,10,5);
    [Fact]
    public async Task IdenticalInputsReuseTheCompletedBatchAcrossCatalogReloads()
    {
        var clock=new TodayClock();var service=new TodayOutfitService(clock);var catalog=Catalog();
        var first=await service.GenerateBatchAsync(catalog,TodayClimateContext.Empty,Day,OutfitOccasion.Daily,default);
        var reloaded=catalog with {Garments=catalog.Garments.ToDictionary(p=>p.Key,p=>p.Value with {})};

        var again=await service.GenerateBatchAsync(reloaded,TodayClimateContext.Empty,Day,OutfitOccasion.Daily,default);

        Assert.NotEmpty(first.Proposals);
        Assert.Same(first,again);
    }
    [Theory]
    [InlineData("day")]
    [InlineData("occasion")]
    [InlineData("weather")]
    [InlineData("color")]
    [InlineData("availability")]
    [InlineData("preference")]
    [InlineData("actual-wear")]
    public async Task RelevantChangesCannotReuseThePreviousBatch(string change)
    {
        var clock=new TodayClock();var service=new TodayOutfitService(clock);var catalog=Catalog();
        var first=await service.GenerateBatchAsync(catalog,TodayClimateContext.Empty,Day,OutfitOccasion.Daily,default);
        var changed=catalog;var day=Day;var occasion=OutfitOccasion.Daily;var climate=TodayClimateContext.Empty;
        if(change=="day")day=day.AddDays(1);
        if(change=="occasion")occasion=OutfitOccasion.Smart;
        if(change=="weather")climate=new(ThermalBand.Cold,false,false,false,false);
        if(change is "color" or "availability")
            changed=catalog with {Garments=new Dictionary<string,GarmentSnapshot>(catalog.Garments){["B"]=catalog.Garments["B"] with {
                PrimaryColor=change=="color"?ColorFamily.Gray:catalog.Garments["B"].PrimaryColor,
                Availability=change=="availability"?Availability.Retired:Availability.Available}}};
        if(change=="preference"){
            string[] ids=["T00","Z","F"];var key=OutfitPreferenceKey.Create(ids);
            changed=catalog with {OutfitPreferences=new Dictionary<string,OutfitPreferenceSnapshot>{[key]=new(key,ids,OutfitPreferenceValue.Like,false,1)}};
        }
        if(change=="actual-wear")changed=catalog with {WearLooks=[new(Guid.NewGuid(),Day.AddDays(-1),["T00","Z","F"],null,null,1,false)]};

        var again=await service.GenerateBatchAsync(changed,climate,day,occasion,default);

        Assert.NotSame(first,again);
        if(change=="availability")Assert.DoesNotContain(again.Proposals,p=>p.ItemIds.Contains("B"));
        if(change is "preference" or "actual-wear")Assert.Contains("Z",again.Proposals[0].ItemIds);
    }
    [Fact]
    public async Task LaundryExpiryInvalidatesReuseWithoutChangingTheCatalogSnapshot()
    {
        var clock=new TodayClock();var service=new TodayOutfitService(clock);var catalog=Catalog();
        var until=clock.Now.AddHours(1);
        var holdId=Guid.NewGuid();
        catalog=catalog with {Garments=new Dictionary<string,GarmentSnapshot>(catalog.Garments){["B"]=catalog.Garments["B"] with {
            Availability=Availability.Laundry,Laundry=new(holdId,holdId,until.AddHours(-96),until)}}};
        var first=await service.GenerateBatchAsync(catalog,TodayClimateContext.Empty,Day,OutfitOccasion.Daily,default);
        Assert.DoesNotContain(first.Proposals,p=>p.ItemIds.Contains("B"));
        clock.Now=until;

        var after=await service.GenerateBatchAsync(catalog,TodayClimateContext.Empty,Day,OutfitOccasion.Daily,default);

        Assert.NotSame(first,after);
        Assert.Contains(after.Proposals,p=>p.ItemIds.Contains("B"));
    }
    [Fact]
    public async Task SwitchingOwnerDiscardsThePreviousOwnersReusableBatch()
    {
        var service=new TodayOutfitService(new TodayClock());var catalog=Catalog();
        var first=await service.GenerateBatchAsync(catalog,TodayClimateContext.Empty,Day,OutfitOccasion.Daily,default);
        await service.GenerateBatchAsync(catalog with {DeviceId=Guid.NewGuid()},TodayClimateContext.Empty,Day,OutfitOccasion.Daily,default);

        var returned=await service.GenerateBatchAsync(catalog,TodayClimateContext.Empty,Day,OutfitOccasion.Daily,default);

        Assert.NotSame(first,returned);
    }
    [Fact]
    public async Task CancelledCallerCannotReceiveOrPoisonAReusableBatch()
    {
        var service=new TodayOutfitService(new TodayClock());var catalog=Catalog();
        var first=await service.GenerateBatchAsync(catalog,TodayClimateContext.Empty,Day,OutfitOccasion.Daily,default);
        using var cancellation=new CancellationTokenSource();cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>service.GenerateBatchAsync(catalog,TodayClimateContext.Empty,Day,OutfitOccasion.Daily,cancellation.Token));

        var again=await service.GenerateBatchAsync(catalog,TodayClimateContext.Empty,Day,OutfitOccasion.Daily,default);

        Assert.Same(first,again);
    }
    [Fact]
    public async Task SignOutClearsReusableIdeasEvenIfTheSameDeviceIsLaterRestored()
    {
        var service=new TodayOutfitService(new TodayClock());var catalog=Catalog();
        var store=new FakeLocalWardrobeStore();await store.SaveSnapshotAsync(catalog,default);
        var authentication=new WebAuthenticationState(new FakeWardrobeApiClient(),new FakePasskeyBrowser(),store,ideas:service);
        var first=await service.GenerateBatchAsync(catalog,TodayClimateContext.Empty,Day,OutfitOccasion.Daily,default);

        await authentication.SignOutAsync(default);
        var restored=await service.GenerateBatchAsync(catalog,TodayClimateContext.Empty,Day,OutfitOccasion.Daily,default);

        Assert.NotSame(first,restored);
    }
    [Fact]
    public async Task ReusableResultsStayBoundedAcrossManyDays()
    {
        var service=new TodayOutfitService(new TodayClock());var catalog=Catalog();
        var first=await service.GenerateBatchAsync(catalog,TodayClimateContext.Empty,Day,OutfitOccasion.Daily,default);
        for(var index=1;index<=8;index++)await service.GenerateBatchAsync(catalog,TodayClimateContext.Empty,Day.AddDays(index),OutfitOccasion.Daily,default);

        var older=await service.GenerateBatchAsync(catalog,TodayClimateContext.Empty,Day,OutfitOccasion.Daily,default);

        Assert.NotSame(first,older);
    }
    private static LocalWardrobeState Catalog()
    {
        var seed=TodayOutfitRotationTests.Catalog(1);
        return seed with {Garments=new Dictionary<string,GarmentSnapshot>(seed.Garments){["Z"]=seed.Garments["B"] with {Id="Z"}}};
    }
}
