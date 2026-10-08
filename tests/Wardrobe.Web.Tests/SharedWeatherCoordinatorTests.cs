using Wardrobe.Today;
using Wardrobe.Persistence.Today;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class SharedWeatherCoordinatorTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("wardrobe-weather-core-").FullName;
    private readonly MutableWeatherIdentity _identity = new();
    private readonly TodayBrowser _environment = new();
    private readonly TodayClient _client = new();
    private readonly TodayClock _clock = new();
    private FileTodayWeatherStore Store => new(_root);
    private TodayWeatherCoordinator State(FileTodayWeatherStore store) => new(_identity, store, _client, _environment, _clock);
    private static CityChoice City(double latitude, double longitude, string name) => new(name, name, null, "ES", new(latitude, longitude));
    private ForecastSnapshot Forecast(WeatherArea area) => new(area, new(2026, 10, 5), "Europe/Madrid", _clock.Now, 21, 20, 13, 25, 0, 10, 20);

    [Fact]
    public async Task UnpairedLocalProfileCanEnterToday()
    {
        _identity.Id = new LocalWeatherProfileStore(_root).Read();
        using var store = Store; await using var state = State(store); var changes = 0; state.Changed += () => changes++;
        await state.EnterAsync(default);
        Assert.Equal(WeatherLocationMode.None, state.Display.Selection.Mode);
        Assert.False(state.Display.IsBusy); Assert.Equal(0, _environment.PositionCalls); Assert.Equal(0, _client.Calls);
        await state.ChooseCityAsync(City(40.4, -3.7, "Madrid"), default);
        Assert.Equal(ThermalBand.Mild, state.Display.Climate.Band); Assert.Equal(21, state.Display.Forecast!.TemperatureC);
        Assert.True(changes > 0); Assert.False(File.Exists(Path.Combine(_root, "wardrobe.db")));
    }

    [Fact]
    public async Task ChangedIdentityDoesNotReuseClimate()
    {
        using var store = Store; await using var state = State(store); await state.EnterAsync(default);
        var pending = new TaskCompletionSource<ForecastSnapshot>(); _client.Pending = pending;
        var old = state.ChooseCityAsync(City(40.4, -3.7, "Old"), default);
        _identity.Id = Guid.NewGuid(); _client.Pending = null;
        await state.EnterAsync(default); var afterReplacement = state.Display; var changes = 0; state.Changed += () => changes++;
        pending.SetResult(Forecast(new(new(40.4, -3.7), "Old"))); await old;
        Assert.Equal(afterReplacement, state.Display); Assert.Null(state.Display.Forecast);
        Assert.Equal(TodayClimateContext.Empty,state.Display.Climate);
        Assert.Null((await store.ReadAsync(_identity.Id!.Value, default)).Forecast); Assert.Equal(0, changes);
    }

    [Fact]
    public async Task FailedForecastAfterProfileSwitchCannotPresentPreviousCache()
    {
        using var store = Store; await using var state = State(store);
        await state.ChooseCityAsync(City(40.4, -3.7, "Madrid"), default); Assert.Equal(21, state.Display.Forecast!.TemperatureC);
        var pending = new TaskCompletionSource<ForecastSnapshot>(); _client.Pending = pending;
        var refresh = state.RefreshAsync(default); _identity.Id = Guid.NewGuid();
        var publications = new List<WeatherDisplay>(); state.Changed += () => publications.Add(state.Display);
        pending.SetException(new System.Net.Http.HttpRequestException("Synthetic delayed network failure")); await refresh;
        Assert.Equal(WeatherDisplay.Empty, state.Display);
        Assert.All(publications, display => { Assert.Null(display.Forecast); Assert.Null(display.Selection.Area); });
        Assert.Null((await store.ReadAsync(_identity.Id.Value, default)).Forecast);
    }

    [Fact]
    public async Task CancelWithoutLeaveClearsBusyAndAllowsRetry()
    {
        using var store = Store; await using var state = State(store); await state.EnterAsync(default);
        var pending = new TaskCompletionSource<ForecastSnapshot>(); _client.Pending = pending;
        using var cancellation = new CancellationTokenSource();
        var operation = state.ChooseCityAsync(City(40.4, -3.7, "Madrid"), cancellation.Token); Assert.True(state.Display.IsBusy);
        cancellation.Cancel(); pending.SetResult(Forecast(new(new(40.4, -3.7), "Madrid · ES"))); await operation;
        Assert.False(state.Display.IsBusy); Assert.Null(state.Display.Forecast);
        _client.Pending = null; await state.RefreshAsync(default); Assert.Equal(21, state.Display.Forecast!.TemperatureC);
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task WrongDayAreaAndBackwardsClockDisableClimate(int invalidation)
    {
        using var store = Store; await using var state = State(store);
        await state.ChooseCityAsync(City(40.4, -3.7, "Madrid"), default);
        if (invalidation == 0) _environment.Day = _environment.Day.AddDays(1);
        if (invalidation == 1) _clock.Now = _clock.Now.AddMinutes(-1);
        if (invalidation == 2)
        {
            using var other = Store; var record = await other.ReadAsync(_identity.Id!.Value, default);
            await other.ChangeSelectionAsync(_identity.Id.Value, record.Generation, new(WeatherLocationMode.Manual, new(new(41, -4), "Other")), default);
        }
        _environment.Online = false; await state.EnterAsync(default);
        Assert.Equal(ThermalBand.None, state.Display.Climate.Band);
    }

    [Fact]
    public async Task LateCityReplyCannotReplaceNewChoice()
    {
        using var store = Store; await using var state = State(store); await state.EnterAsync(default);
        var pending = new TaskCompletionSource<ForecastSnapshot>(); _client.Pending = pending;
        var old = state.ChooseCityAsync(City(40.4, -3.7, "A"), default); _client.Pending = null;
        await state.ChooseCityAsync(City(41, -4, "B"), default);
        pending.SetResult(Forecast(new(new(40.4, -3.7), "A"))); await old;
        Assert.Equal(new GeoCell(41, -4), state.Display.Forecast!.Area.Cell);
        Assert.Equal(new GeoCell(41, -4), (await store.ReadAsync(_identity.Id!.Value, default)).Selection.Area!.Cell);
    }

    [Fact]
    public async Task CloseCancelsBusyState()
    {
        using var store = Store; await using var state = State(store); await state.EnterAsync(default);
        var pending = new TaskCompletionSource<ForecastSnapshot>(); _client.Pending = pending;
        var old = state.ChooseCityAsync(City(40.4, -3.7, "A"), default); Assert.True(state.Display.IsBusy);
        state.Leave(); var afterClose = state.Display; var changes = 0; state.Changed += () => changes++;
        Assert.False(afterClose.IsBusy);
        pending.SetResult(Forecast(new(new(40.4, -3.7), "A"))); await old;
        Assert.Equal(afterClose, state.Display); Assert.Equal(0, changes);
    }

    [Fact]
    public async Task OutfitClimateReadChecksLiveConsentAfterLeavingWithoutGpsHttpOrWrites()
    {
        using var store=Store;await using var state=State(store);
        await state.ChooseCityAsync(City(40.4,-3.7,"Madrid"),default);state.Leave();
        var previous=state.Display;var record=await store.ReadAsync(_identity.Id!.Value,default);
        var gps=_environment.PositionCalls;var http=_client.Calls;
        Assert.Equal(ThermalBand.Mild,(await state.ReadClimateForOutfitAsync(default)).Band);
        Assert.Equal(record,await store.ReadAsync(_identity.Id.Value,default));
        using var other=Store;await other.ForgetAsync(_identity.Id.Value,record.Generation,default);
        Assert.Equal(ThermalBand.None,(await state.ReadClimateForOutfitAsync(default)).Band);
        Assert.Equal(gps,_environment.PositionCalls);Assert.Equal(http,_client.Calls);
        Assert.Equal(previous,state.Display);
    }

    [Fact]
    public async Task OutfitClimateReadRechecksMidnightAndOwnerAfterLeaving()
    {
        using var store=Store;await using var state=State(store);
        await state.ChooseCityAsync(City(40.4,-3.7,"Madrid"),default);state.Leave();
        Assert.Equal(ThermalBand.Mild,(await state.ReadClimateForOutfitAsync(default)).Band);
        _clock.Now=_clock.Now.AddDays(1);_environment.Day=_environment.Day.AddDays(1);
        Assert.Equal(ThermalBand.None,(await state.ReadClimateForOutfitAsync(default)).Band);
        _identity.Id=Guid.NewGuid();
        Assert.Equal(ThermalBand.None,(await state.ReadClimateForOutfitAsync(default)).Band);
        Assert.Equal(0,_environment.PositionCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OutfitClimateReadDoesNotPublishOldOwnerOrCycleAfterLastAwait(bool leave)
    {
        var area=new WeatherArea(new(40.4,-3.7),"Madrid");
        var store=new TodayStore {Record=new(1,_identity.Id,0,new(WeatherLocationMode.Manual,area),Forecast(area))};
        await using var state=new TodayWeatherCoordinator(_identity,store,_client,_environment,_clock);
        store.AfterRead=()=>{if(store.Reads==2){if(leave)state.Leave();else _identity.Id=Guid.NewGuid();}};
        Assert.Equal(ThermalBand.None,(await state.ReadClimateForOutfitAsync(default)).Band);
        Assert.Equal(0,_client.Calls);Assert.Equal(0,_environment.PositionCalls);Assert.Equal(0,store.Writes);
    }

    public void Dispose() => Directory.Delete(_root, true);
}

internal sealed class MutableWeatherIdentity : IWeatherIdentity
{
    public Guid? Id { get; set; } = Guid.NewGuid();
    public Task<Guid?> ReadProfileIdAsync(CancellationToken cancellationToken) => Task.FromResult(Id);
}
