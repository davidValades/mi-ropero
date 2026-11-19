using Wardrobe.Web.Offline;
namespace Wardrobe.Web.Today;

public sealed class TodayWeatherState : IAsyncDisposable
{
    private readonly Wardrobe.Today.TodayWeatherCoordinator _shared;
    private readonly ITodayWeatherStore _store;
    public TodayWeatherState(ILocalWardrobeStore local, ITodayWeatherStore store, IWeatherClient client, IWeatherBrowser browser, TimeProvider clock)
    {
        _store=store;
        _shared = new(new WebWeatherIdentity(local), store, client, browser, clock, reuseSavedLocation: true);
        _store.Invalidated+=InvalidateOutfitContext;
    }
    public WeatherDisplay Display => _shared.Display;
    public event Action? Changed { add => _shared.Changed += value; remove => _shared.Changed -= value; }
    public event Action? OutfitContextInvalidated;
    private void InvalidateOutfitContext() => OutfitContextInvalidated?.Invoke();
    public Task<TodayClimateContext> ReadClimateForOutfitAsync(CancellationToken ct) => _shared.ReadClimateForOutfitAsync(ct);
    public Task EnterAsync(CancellationToken ct) => _shared.EnterAsync(ct);
    public Task ActivateLocationAsync(CancellationToken ct) => _shared.ActivateLocationAsync(ct);
    public Task ChooseCityAsync(CityChoice city, CancellationToken ct) => _shared.ChooseCityAsync(city, ct);
    public Task RefreshAsync(CancellationToken ct) => _shared.RefreshAsync(ct);
    public Task ForgetAsync(CancellationToken ct) => _shared.ForgetAsync(ct);
    public Task<IReadOnlyList<CityChoice>> SearchCitiesAsync(string query, CancellationToken ct) => _shared.SearchCitiesAsync(query, ct);
    public void Leave() => _shared.Leave();
    public void ResetForSignOut() => _shared.ResetForSignOut();
    public ValueTask DisposeAsync() { _store.Invalidated-=InvalidateOutfitContext;return _shared.DisposeAsync(); }
}
