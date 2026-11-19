using Wardrobe.Web.Today;
using Wardrobe.Web.Offline;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;
public sealed class TodayWeatherStateTests
{
    private static async Task<(TodayWeatherState State, TodayBrowser Browser, TodayClient Client, TodayStore Store, FakeLocalWardrobeStore Local, TodayClock Clock)> Setup()
    {
        var local = new FakeLocalWardrobeStore();
        await local.SaveSnapshotAsync(LocalWardrobeState.Empty with { DeviceId = Guid.NewGuid(), IsOfflineEligible = true }, default);
        var browser = new TodayBrowser(); var client = new TodayClient(); var store = new TodayStore();
        var clock = new TodayClock();
        return (new(local, store, client, browser, clock), browser, client, store, local, clock);
    }
    [Theory]
    [InlineData(0)] [InlineData(24)] [InlineData(-1)]
    public async Task ForegroundRevalidatesDayAgeAndRollbackWithoutGpsHttpOrWrites(int hours)
    {
        var f = await Setup(); await f.State.EnterAsync(default); await f.State.ActivateLocationAsync(default);
        var record = f.Store.Record; var catalog = f.Local.RawJson;
        f.Clock.Now = f.Clock.Now.AddHours(hours);
        if (hours == 0) f.Browser.Day = f.Browser.Day.AddDays(1);
        f.Store.Invalidate();
        Assert.Equal(ThermalBand.None, f.State.Display.Climate.Band);
        Assert.Contains("Previsión antigua", f.State.Display.Status);
        Assert.Equal(1, f.Browser.PositionCalls); Assert.Equal(1, f.Client.Calls);
        Assert.Equal(1, f.Store.Writes); Assert.Equal(record, f.Store.Record); Assert.Equal(catalog, f.Local.RawJson);
    }
    [Fact] public async Task ForegroundKeepsSavedZoneAndCurrentForecastAfterOfflineReentry()
    {
        var f = await Setup(); await f.State.EnterAsync(default); await f.State.ActivateLocationAsync(default);
        f.Store.Invalidate(); Assert.Equal(ThermalBand.Mild, f.State.Display.Climate.Band);
        f.State.Leave(); f.Browser.Online = false; await f.State.EnterAsync(default);
        f.Store.Invalidate();
        Assert.Equal(ThermalBand.Mild, f.State.Display.Climate.Band); Assert.Equal("Última previsión descargada", f.State.Display.Status);
        Assert.Equal(1, f.Browser.PositionCalls); Assert.Equal(1, f.Client.Calls);
    }
    [Fact] public async Task ForegroundReadFinishingAfterLeaveCannotPublishDifferentZone()
    {
        var f = await Setup(); await f.State.EnterAsync(default); await f.State.ActivateLocationAsync(default);
        var before = f.State.Display; f.Store.PendingRead = new(); f.Store.Invalidate(); f.State.Leave();
        f.Store.PendingRead.SetResult(f.Store.Record with { Generation = f.Store.Record.Generation + 1, Selection = WeatherSelection.None });
        await Task.Yield();
        Assert.Equal(before, f.State.Display);
    }
    [Fact] public async Task NewVisitorDoesNotAskGpsOrWeather()
    {
        var f = await Setup(); await f.State.EnterAsync(default);
        Assert.Equal(0, f.Browser.PositionCalls); Assert.Equal(0, f.Client.Calls); Assert.Equal(WeatherLocationMode.None, f.State.Display.Selection.Mode);
    }
    [Fact] public async Task ReopenedWebAppUsesSavedZoneWithoutRequestingLocationAgain()
    {
        var f = await Setup();
        await f.State.EnterAsync(default);
        await f.State.ActivateLocationAsync(default);
        await f.State.DisposeAsync();
        f.Browser.Position = new(null, GeolocationProblem.Denied);
        await using var reopened = new TodayWeatherState(f.Local, f.Store, f.Client, f.Browser, f.Clock);

        await reopened.EnterAsync(default);
        await reopened.RefreshAsync(default);

        Assert.Equal(1, f.Browser.PositionCalls);
        Assert.Equal(2, f.Client.Calls);
        Assert.Equal(new GeoCell(40.4, -3.7), reopened.Display.Selection.Area!.Cell);
        Assert.Equal(ThermalBand.Mild, reopened.Display.Climate.Band);
        Assert.Null(reopened.Display.Error);
    }
    [Fact] public async Task StoredAutomaticZoneCanGuideOutfitsAfterRestartWithoutLocationOrForecastRequest()
    {
        var f = await Setup();
        await f.State.EnterAsync(default);
        await f.State.ActivateLocationAsync(default);
        await f.State.DisposeAsync();
        await using var reopened = new TodayWeatherState(f.Local, f.Store, f.Client, f.Browser, f.Clock);
        var record = f.Store.Record;

        Assert.Equal(ThermalBand.Mild, (await reopened.ReadClimateForOutfitAsync(default)).Band);
        Assert.Equal(1, f.Browser.PositionCalls);
        Assert.Equal(1, f.Client.Calls);
        Assert.Equal(record, f.Store.Record);

        await reopened.ForgetAsync(default);
        Assert.Equal(ThermalBand.None, (await reopened.ReadClimateForOutfitAsync(default)).Band);
        await reopened.EnterAsync(default);
        Assert.Equal(WeatherLocationMode.None, reopened.Display.Selection.Mode);
        Assert.Equal(1, f.Browser.PositionCalls);
        Assert.Equal(1, f.Client.Calls);
    }
    [Fact] public async Task ExplicitLocationUpdateChangesZoneAndDenialKeepsTheSavedChoice()
    {
        var f = await Setup();
        await f.State.EnterAsync(default);
        await f.State.ActivateLocationAsync(default);
        f.Browser.Position = new(new(41, -4), null);
        await f.State.ActivateLocationAsync(default);
        Assert.Equal(new GeoCell(41, -4), f.State.Display.Selection.Area!.Cell);
        var saved = f.Store.Record;
        f.Browser.Position = new(null, GeolocationProblem.Denied);

        await f.State.ActivateLocationAsync(default);

        Assert.Equal(3, f.Browser.PositionCalls);
        Assert.Equal(saved, f.Store.Record);
        Assert.Equal(ThermalBand.Mild, f.State.Display.Climate.Band);
        Assert.NotNull(f.State.Display.Error);
    }
    [Fact] public async Task AutoEnterReuses30MinuteForecastAndRefreshForcesOne()
    {
        var f = await Setup(); await f.State.EnterAsync(default); await f.State.ActivateLocationAsync(default);
        Assert.Equal(WeatherLocationMode.Automatic, f.Store.Record.Selection.Mode);
        f.State.Leave(); await f.State.EnterAsync(default);
        Assert.Equal(1, f.Browser.PositionCalls); Assert.Equal(1, f.Client.Calls);
        await f.State.RefreshAsync(default); Assert.Equal(1, f.Browser.PositionCalls); Assert.Equal(2, f.Client.Calls);
    }
    [Theory]
    [InlineData(GeolocationProblem.Denied)] [InlineData(GeolocationProblem.Timeout)] [InlineData(GeolocationProblem.Unsupported)] [InlineData(GeolocationProblem.Unavailable)]
    public async Task ActivationPersistsOnlyValidLocation(GeolocationProblem problem)
    {
        var f = await Setup(); f.Browser.Position = new(null, problem);
        await f.State.EnterAsync(default); await f.State.ActivateLocationAsync(default);
        Assert.Equal(WeatherLocationMode.None, f.Store.Record.Selection.Mode); Assert.Equal(0, f.Client.Calls);
        await f.State.EnterAsync(default); Assert.Equal(1, f.Browser.PositionCalls); Assert.NotNull(f.State.Display.Error);
    }
    [Fact] public async Task SavedAutomaticAndManualZonesCanUseTheirCurrentOfflineForecast()
    {
        var f = await Setup(); await f.State.EnterAsync(default); await f.State.ActivateLocationAsync(default); f.Browser.Online = false;
        f.State.Leave(); await f.State.EnterAsync(default);
        Assert.Equal(ThermalBand.Mild, f.State.Display.Climate.Band); Assert.True(f.State.Display.Climate.IsSaved);
        f.Store.Record = f.Store.Record with { Selection = f.Store.Record.Selection with { Mode = WeatherLocationMode.Manual } };
        await f.State.EnterAsync(default); Assert.Equal(ThermalBand.Mild, f.State.Display.Climate.Band); Assert.True(f.State.Display.Climate.IsSaved);
    }
    [Fact] public async Task OldCallbackAfterLeaveCannotStartHttp()
    {
        var f = await Setup(); await f.State.EnterAsync(default); f.Browser.Pending = new();
        var activation = f.State.ActivateLocationAsync(default); f.State.Leave(); f.Browser.Pending.SetResult(new(new(40.4, -3.7), null)); await activation;
        Assert.Equal(0, f.Client.Calls); Assert.Equal(0, f.Store.Writes); Assert.Equal(WeatherLocationMode.None, f.Store.Record.Selection.Mode);
    }
    [Fact] public async Task StaleRequestCannotReplaceNewCity()
    {
        var f = await Setup(); await f.State.EnterAsync(default); var first = new TaskCompletionSource<ForecastSnapshot>(); f.Client.Pending = first;
        var old = f.State.ChooseCityAsync(new("1", "A", null, "ES", new(40.4, -3.7)), default);
        f.Client.Pending = null; await f.State.ChooseCityAsync(new("2", "B", null, "ES", new(41, -4)), default);
        first.SetResult(new(new(new(40.4,-3.7),"A"), new(2026,10,5), "Europe/Madrid", new TodayClock().Now, 21,null,null,null,null,null,null)); await old;
        Assert.Contains("B", f.State.Display.Selection.Area!.Label); Assert.Equal(new GeoCell(41,-4), f.Store.Record.Forecast!.Area.Cell);
    }
    [Fact] public async Task StorageFailureDoesNotConfirmSaveOrBlockWardrobe()
    {
        var f=await Setup(); await f.State.EnterAsync(default); f.Store.FailWrites=true; await f.State.ActivateLocationAsync(default);
        Assert.NotNull(f.State.Display.Error); Assert.Equal(WeatherLocationMode.None, f.Store.Record.Selection.Mode); Assert.True((await f.Local.ReadAsync(default)).IsOfflineEligible);
    }
    [Fact] public async Task InvalidProviderZoneCannotReplaceGoodCache()
    {
        var f=await Setup(); await f.State.EnterAsync(default); await f.State.ActivateLocationAsync(default); var good=f.Store.Record.Forecast;
        f.Client.Zone="invalid"; await f.State.RefreshAsync(default);
        Assert.Equal(good, f.Store.Record.Forecast); Assert.NotNull(f.State.Display.Error);
    }
    [Fact] public async Task SignOutClearsMemoryEvenIfForecastFinishesLater()
    {
        var f=await Setup(); await f.State.EnterAsync(default); f.Browser.Pending=new(); var old=f.State.ActivateLocationAsync(default);
        await f.Local.ClearForSignOutAsync(default); f.State.ResetForSignOut(); f.Browser.Pending.SetResult(new(new(40.4,-3.7),null)); await old;
        Assert.Null(f.State.Display.Forecast); Assert.Equal(WeatherLocationMode.None,f.State.Display.Selection.Mode); Assert.Equal(0,f.Client.Calls);
    }
    [Fact] public async Task CitySearchAfterLeaveCannotPublishOldChoices()
    {
        var f=await Setup(); await f.State.EnterAsync(default); f.Client.PendingCities=new();
        var search=f.State.SearchCitiesAsync("Madrid",default); f.State.Leave();
        f.Client.PendingCities.SetResult([new("1","Madrid",null,"ES",new(40.4,-3.7))]);
        Assert.Empty(await search);
    }
}
