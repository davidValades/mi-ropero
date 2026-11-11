using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Wardrobe.Web.Today;

namespace Wardrobe.Web.Components;

public partial class FourDayOutfitSuggestions
{
    [Inject] private PwaWardrobeState Wardrobe { get; set; } = default!;
    [Inject] private FourDayOutfitService Suggestions { get; set; } = default!;
    [Inject] private ITodayWeatherStore WeatherStore { get; set; } = default!;
    [Inject] private TodayWeatherState Weather { get; set; } = default!;
    [Inject] private ILogger<FourDayOutfitSuggestions> Logger { get; set; } = default!;
    [Inject] private TimeProvider Clock { get; set; } = default!;
    [Parameter] public DateOnly Today { get; set; }
    [Parameter] public DateOnly? SelectedDay { get; set; }
    [Parameter] public bool CompactOnly { get; set; }
    [Parameter] public bool DeferGeneration { get; set; }
    [Parameter] public OutfitOccasion Occasion { get; set; } = OutfitOccasion.Daily;
    [Parameter] public EventCallback OnWearChanged { get; set; }
    [Parameter] public EventCallback<DateOnly> OnTodayChanged { get; set; }
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _pending;
    private readonly Dictionary<DateOnly, int> _rotations = [];
    private IReadOnlyList<ForecastOutfitDay> _days = [];
    private LocalWardrobeState? _observed;
    private TodayWeatherRecord? _location;
    private ForecastWindowResult? _window;
    private Guid? _owner;
    private DateOnly _today, _sessionDay;
    private OutfitOccasion _occasion;
    private OutfitEditorSession? _session;
    private string? _returnId, _error, _notice;
    private bool _started, _busy = true, _wearBusy, _disposed, _refreshAfterWear, _readingInvalidation, _waitingForPrimary;
    private long _generation;
    private ForecastOutfitDay? Featured => _days.FirstOrDefault(d => d.Day == (SelectedDay ?? _today));
    private IReadOnlyList<ForecastOutfitDay> SmallDays => _days.Where(d => CompactOnly ? d.Day > _today : d.Day != Featured?.Day).ToArray();

    protected override void OnInitialized()
    {
        _owner = Wardrobe.Local.DeviceId; _observed = Wardrobe.Local; _occasion = Occasion; _today = Today;
        Wardrobe.Changed += CatalogChanged; Weather.Changed += WeatherChanged; WeatherStore.Invalidated += Invalidated;
    }
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if ((!_started || _waitingForPrimary) && !DeferGeneration)
        { _started = true; _waitingForPrimary = false; await RefreshAsync(); }
    }
    protected override async Task OnParametersSetAsync()
    {
        var changed = CompactOnly && Occasion != _occasion;
        if (changed) { _occasion = Occasion; _rotations.Clear(); }
        if (DeferGeneration)
        {
            if (!_waitingForPrimary) { _pending?.Cancel(); ++_generation; _busy = true; }
            _waitingForPrimary = true;
            return;
        }
        if (_started && !_waitingForPrimary && changed) await RefreshAsync();
    }
    private bool SameOwner => !_disposed && _owner is not null && Wardrobe.Local.DeviceId == _owner && Wardrobe.Local.IsOfflineEligible;
    private async Task RefreshAsync()
    {
        if (_disposed || DeferGeneration) return;
        if (!SameOwner) { _pending?.Cancel(); _days = []; _session = null; _busy = false; StateHasChanged(); return; }
        if (_wearBusy) { _refreshAfterWear = true; return; }
        _pending?.Cancel(); _pending?.Dispose(); _pending = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var ct = _pending.Token; var generation = ++_generation;
        if (!SameOwner) { _days = []; _session = null; _busy = false; StateHasChanged(); return; }
        _busy = true; _error = null;
        StateHasChanged();
        try
        {
            await Task.Delay(60, ct);
            var catalog = Wardrobe.Local; _observed = catalog;
            var today = await Wardrobe.GetTodayAsync(ct);
            var location = await WeatherStore.ReadAsync(_owner!.Value, ct);
            if (!SameOwner || location.DeviceId != _owner) { _days = []; _session = null; _window = null; return; }
            if (_today != today) { _rotations.Clear(); _session = null; }
            _today = today; _location = location;
            if (Today != today) await OnTodayChanged.InvokeAsync(today);
            var window = await Suggestions.LoadForecastAsync(location, today, ct);
            var latestLocation = await WeatherStore.ReadAsync(_owner.Value, ct);
            if (latestLocation.Generation != location.Generation || latestLocation.Selection != location.Selection) return;
            var days = await Suggestions.GenerateAsync(catalog, today, window, _occasion, _rotations, ct);
            if (ct.IsCancellationRequested || generation != _generation || !SameOwner || !ReferenceEquals(catalog, Wardrobe.Local)) return;
            _window = window; _days = days;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception error) { Logger.LogWarning(error, "Unable to prepare four-day outfit suggestions."); if (SameOwner && generation == _generation) _error = "No se pudieron preparar las propuestas. Tu historial sigue disponible."; }
        finally { if (!_disposed && generation == _generation) { _busy = false; StateHasChanged(); } }
    }
    private async Task RotateAsync(DateOnly day)
    { _rotations[day] = unchecked(_rotations.GetValueOrDefault(day) + 1); await RefreshAsync(); }
    private async Task ChangeOccasionAsync(OutfitOccasion occasion)
    { _occasion = occasion; _rotations.Clear(); await RefreshAsync(); }
    private async Task OpenAsync(ForecastOutfitDay day)
    {
        if (!SameOwner || _busy || _wearBusy || day.Proposal is not { } proposal) return;
        var actualToday = await Wardrobe.GetTodayAsync(_lifetime.Token);
        if (!SameOwner) return;
        if (actualToday != _today) { await RefreshAsync(); return; }
        _sessionDay = day.Day; _returnId = OpenId(day.Day);
        _session = OutfitEditorSession.FromProposal(Wardrobe.Local, proposal.BaseId, proposal.ItemIds, proposal.Occasion,
            day.Day == _today ? Clock : new ForecastPreviewClock(day.Day, day.Forecast?.TimeZone));
    }
    private Task CloseAsync() { _session = null; return Task.CompletedTask; }
    private async Task SavedAsync(OutfitSnapshot _) { _notice = "Outfit guardado por ti."; await RefreshAsync(); }
    private async Task ChangedAsync() { await OnWearChanged.InvokeAsync(); await RefreshAsync(); }
    private async Task WearBusyAsync(bool busy)
    {
        _wearBusy = busy;
        if (!busy && _refreshAfterWear) { _refreshAfterWear = false; await RefreshAsync(); }
    }
    private string OpenId(DateOnly day) => $"{(CompactOnly ? "home" : "calendar")}-forecast-{day:yyyy-MM-dd}";
    private async void CatalogChanged()
    {
        try { await InvokeAsync(async () => { if (!_disposed && !_readingInvalidation && !ReferenceEquals(_observed, Wardrobe.Local)) await RefreshAsync(); }); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) { if (!_disposed) await DispatchExceptionAsync(error); }
    }
    private async void WeatherChanged()
    {
        try { await InvokeAsync(async () => { if (!_disposed && _location?.Selection != Weather.Display.Selection) { _days = []; await RefreshAsync(); } }); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) { if (!_disposed) await DispatchExceptionAsync(error); }
    }
    private async void Invalidated()
    {
        try { await InvokeAsync(async () =>
        {
            if (_disposed || _readingInvalidation) return;
            _readingInvalidation = true;
            try { await Wardrobe.LoadAsync(_lifetime.Token); _observed = Wardrobe.Local; }
            finally { _readingInvalidation = false; }
            await RefreshAsync();
        }); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) { if (!_disposed) await DispatchExceptionAsync(error); }
    }
    public ValueTask DisposeAsync()
    {
        _disposed = true; Wardrobe.Changed -= CatalogChanged; Weather.Changed -= WeatherChanged; WeatherStore.Invalidated -= Invalidated;
        _lifetime.Cancel(); _pending?.Cancel(); _pending?.Dispose(); _lifetime.Dispose();
        return ValueTask.CompletedTask;
    }
}
