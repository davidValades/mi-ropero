using Wardrobe.Domain;
using Wardrobe.Web.State;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class RemainingDayWeatherTests
{
    private static readonly DateTimeOffset Now=DateTimeOffset.Parse("2026-10-05T12:00:00Z");
    private static ForecastSnapshot Forecast(double night=22)=>new(new(new(40.4,-3.7),"Madrid"),new(2026,10,5),"Europe/Madrid",Now,
        8,8,8,25,0,5,10) {DailyWindMaxKmh=40,Hourly=[
            new(Now.AddHours(-11),8,8,0,0,5),new(Now,24,24,0,0,5),new(Now.AddHours(2),24,24,0,0,5),
            new(Now.AddHours(5),24,24,0,0,5),new(Now.AddHours(8),night,night,0,0,5)]};
    private static TodayClimateContext Context(ForecastSnapshot forecast,DateTimeOffset? now=null)
    {
        return Wardrobe.Today.TodayWeatherRules.BuildContext(forecast,false,now??Now);
    }
    [Fact] public void PastDawnMinimumDoesNotForceColdAfternoon()
    {
        var context=Context(Forecast()); Assert.Equal(ThermalBand.Mild,context.Band); Assert.False(context.CoolLater);
        Assert.True(context.WindWarning);
    }
    [Fact] public void FutureCoolingOffersOptionalLayer()
    {
        var context=Context(Forecast(12)); Assert.Equal(ThermalBand.Mild,context.Band); Assert.True(context.CoolLater);
    }
    [Fact] public void PreviousDayCannotGuide()
    { Assert.Equal(TodayClimateContext.Empty,Context(Forecast() with {Day=new(2026,10,4)})); }
    [Fact] public void NoHourlyDoesNotInventLaterCooling()
    {
        var context=Context(Forecast() with {Hourly=null,TemperatureC=24,ApparentC=24});
        Assert.Equal(ThermalBand.Mild,context.Band); Assert.False(context.CoolLater);
    }
    [Fact] public void MissingCurrentUsesDailyApproximationRatherThanZero()
    {
        var context=Context(Forecast() with {Hourly=null,TemperatureC=null,ApparentC=null});
        Assert.Equal(ThermalBand.Cool,context.Band);
        var approximate=context.GetType().GetProperty("IsApproximate"); Assert.NotNull(approximate); Assert.True((bool)approximate.GetValue(context)!);
    }
    [Fact] public void AfterTwentyHoursOnlyRemainingNightHoursGuide()
    {
        var context=Context(Forecast(12),Now.AddHours(7)); Assert.Equal(ThermalBand.Cool,context.Band); Assert.False(context.CoolLater);
    }
    [Fact] public void ForecastTimezoneNotComputerTimezoneControlsDay()
    {
        Assert.Equal(ThermalBand.Mild,Context(Forecast() with {DownloadedAtUtc=Now.AddDays(-1)},Now.AddHours(-13)).Band);
        Assert.Equal(TodayClimateContext.Empty,Context(Forecast(),Now.AddHours(11)));
    }
    [Fact] public void FutureCoolingCanOfferALightOptionalCoat()
    {
        var catalog=WebFixtures.EditingWardrobe() with {Outfits=new Dictionary<string,Wardrobe.Contracts.OutfitSnapshot>()};
        var garments=catalog.Garments.ToDictionary();
        garments["W003"]=garments["W003"] with {PrimaryColor=ColorFamily.Cream};
        garments["W007"]=garments["W007"] with {PrimaryColor=ColorFamily.Beige};
        catalog=catalog with {Garments=garments};
        var result=new Wardrobe.Web.Today.TodayOutfitService().Generate(catalog,new(ThermalBand.Mild,false,false,false,true),new(2026,10,5),OutfitOccasion.Daily);
        Assert.NotEmpty(result); Assert.Contains(result,p=>p.ItemIds.Contains("W007"));
        Assert.Empty(catalog.Outbox);
    }
}
