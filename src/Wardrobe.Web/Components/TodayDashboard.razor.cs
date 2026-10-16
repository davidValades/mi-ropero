using System.Globalization;
using Microsoft.AspNetCore.Components;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Wardrobe.Web.Today;

namespace Wardrobe.Web.Components;
public partial class TodayDashboard
{
    [Inject] private PwaWardrobeState Wardrobe { get; set; } = default!;
    [Inject] private TodayWeatherState Weather { get; set; } = default!;
    [Inject] private ITodayWeatherStore WeatherStore { get; set; } = default!;
    [Inject] private IWeatherBrowser Browser { get; set; } = default!;
    [Inject] private TodayOutfitService Ideas { get; set; } = default!;
    [Inject] private WardrobeGapState Gaps { get; set; } = default!;
    [Inject] private TimeProvider Clock { get; set; } = default!;
    [Parameter] public EventCallback OnAccessLost { get; set; }
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _ideaSearch;
    private long _ideaGeneration;
    private bool _preparingIdeas;
    private bool _ideasPartial;
    private bool _loaded, _loadError, _hasAccess, _started, _disposed;
    private Guid? _device;
    private DateOnly _day;
    private OutfitOccasion _occasion = OutfitOccasion.Daily;
    private TodayClimateContext _lastClimate = TodayClimateContext.Empty;
    private IReadOnlyList<TodayOutfitProposal> _proposals = [];
    private IReadOnlyList<DataQualityEntry> _quality = [];
    private bool _editGarment;
    private OutfitEditorSession? _session;
    private GarmentSnapshot? _garment;
    private string? _returnFocusId, _notice;
    private string _garmentReturnFocusId = "gap-heading";
    private string _garmentFallbackFocusId = "today-title";
    private string DayLabel => _day == default ? "Hoy" : _day.ToString("dddd, d MMMM", CultureInfo.GetCultureInfo("es-ES"));
    protected override async Task OnInitializedAsync()
    {
        Weather.Changed += WeatherChanged; WeatherStore.Invalidated += Invalidated;
        try
        {
            await Wardrobe.LoadAsync(_lifetime.Token);
            _device = Wardrobe.Local.DeviceId;
            if (!await CheckAccessAsync()) return;
            _day = await Browser.GetDateAsync(null, Clock.GetUtcNow(), _lifetime.Token) ?? default;
            if (_disposed) return;
            await Recompute();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch { if (!_disposed) _loadError = true; }
        finally { if (!_disposed) _loaded = true; }
    }
    protected override Task OnAfterRenderAsync(bool firstRender)
    {
        if (_loaded && _hasAccess && !_loadError && !_started && !_disposed)
        {
            _started = true;
            // Both operations start after the local dashboard's first render. Neither gates it.
            _ = Weather.EnterAsync(_lifetime.Token);
            _ = SyncAsync();
        }
        return Task.CompletedTask;
    }
    private async Task SyncAsync()
    {
        try
        {
            await Wardrobe.SynchronizeAsync(_lifetime.Token);
            if (_disposed) return;
            await InvokeAsync(async () => { if (!await CheckAccessAsync()) return; await RefreshCatalog(); StateHasChanged(); });
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch { if (!_disposed) await InvokeAsync(() => { _notice = "No se pudo sincronizar ahora. Puedes seguir con tu armario guardado."; StateHasChanged(); }); }
    }
    private async Task<bool> CheckAccessAsync()
    {
        if (_disposed) return false;
        _hasAccess = Wardrobe.Local.IsOfflineEligible && Wardrobe.Local.DeviceId is { } id && id == _device;
        if (!_hasAccess)
        {
            _ideaSearch?.Cancel(); ++_ideaGeneration;
            _proposals = []; _quality = []; _session = null; _garment = null; Weather.ResetForSignOut(); Gaps.Reset();
            await OnAccessLost.InvokeAsync();
        }
        return _hasAccess;
    }
    private async Task RefreshCatalog() { await Recompute(); _session?.Refresh(Wardrobe.Local); if (_garment is not null) _garment = Wardrobe.FindGarmentSnapshot(_garment.Id); }
    private async Task Recompute()
    {
        _ideaSearch?.Cancel(); _ideaSearch?.Dispose();
        _ideaSearch = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var token = _ideaSearch.Token; var generation = ++_ideaGeneration;
        var catalog = Wardrobe.Local;
        var weather = RecommendationWeatherSnapshot.Capture(Weather.Display, _day, Clock.GetUtcNow());
        _lastClimate = weather.Climate;
        var climate = _lastClimate; var occasion = _occasion;
        var day = weather.Day;
        _proposals = []; _preparingIdeas = true; _ideasPartial = false;
        try
        {
            var batch = await Ideas.GenerateBatchAsync(catalog, climate, day, occasion, token);
            if (_disposed || token.IsCancellationRequested || generation != _ideaGeneration || !ReferenceEquals(catalog, Wardrobe.Local) ||
                !_hasAccess || occasion != _occasion || weather != RecommendationWeatherSnapshot.Capture(Weather.Display, _day, Clock.GetUtcNow())) return;
            _proposals = batch.Proposals;
            _ideasPartial = batch.IsPartial;
            _quality = WardrobeUsageInsights.GetDataQualityQueue(WebCatalogMapper.ToDomain(catalog.Garments.Values).ToArray());
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { if (generation == _ideaGeneration) _preparingIdeas = false; }
    }
    private async Task<bool> RefreshDayAsync()
    {
        var day = await Browser.GetDateAsync(null, Clock.GetUtcNow(), _lifetime.Token) ?? default;
        if (_disposed || day == _day) return false;
        _day = day; return true;
    }
    private async void WeatherChanged()
    {
        try { await InvokeAsync(async () => {
            if (_disposed || !_hasAccess) return;
            if (await RefreshDayAsync() || _lastClimate != Weather.Display.Climate) await Recompute();
            if (!_disposed) StateHasChanged();
        }); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception exception) { await DispatchExceptionAsync(exception); }
    }
    private async void Invalidated()
    {
        try { await InvokeAsync(async () => { if (_disposed) return; await Wardrobe.LoadAsync(_lifetime.Token); if (await CheckAccessAsync()) { await RefreshDayAsync(); await RefreshCatalog(); StateHasChanged(); } }); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch { if (!_disposed) await InvokeAsync(async () => { _hasAccess = false; _session = null; _garment = null; Gaps.Reset(); await OnAccessLost.InvokeAsync(); }); }
    }
    private async Task SetOccasion(OutfitOccasion occasion) { _occasion = occasion; await RefreshDayAsync(); await Recompute(); }
    private static string GarmentLabel(GarmentSnapshot garment) => string.IsNullOrWhiteSpace(garment.Model)
        ? garment.Category : $"{garment.Category} · {garment.Model}";
    private string LaundryAvailabilityLabel(LaundryBasketEntry entry)
    {
        if (entry.AvailableAtUtc is not { } availableAt) return "Lavado manual · márcala limpia cuando termine.";
        var today = DateOnly.FromDateTime(Clock.GetLocalNow().DateTime);
        var availableDay = DateOnly.FromDateTime(availableAt.LocalDateTime);
        var days = availableDay.DayNumber - today.DayNumber;
        var date = availableAt.LocalDateTime.ToString("d MMM", CultureInfo.GetCultureInfo("es-ES"));
        return days switch
        {
            <= 0 => "Lista hoy",
            1 => $"Lista el {date} · queda 1 día",
            _ => $"Lista el {date} · quedan {days} días"
        };
    }
    private async Task ReleaseLaundryAsync(LaundryBasketEntry entry)
    {
        try
        {
            if (entry.Garment.Laundry is { Id: var holdId })
                await Wardrobe.ReleaseLaundryAsync(entry.Garment.Id, holdId, _lifetime.Token);
            else
            {
                var editor = GarmentEditorSession.Open(entry.Garment);
                editor.Update(editor.Values with { Availability = Availability.Available });
                await Wardrobe.SaveGarmentAsync(editor, _lifetime.Token);
            }
            await RefreshCatalog();
            _notice = $"{GarmentLabel(entry.Garment)} vuelve a estar disponible.";
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception exception) when (exception is InvalidOperationException or GarmentChangedException)
        { _notice = "No se pudo devolver esta prenda al armario. Actualiza la pantalla e inténtalo de nuevo."; }
    }
    private async Task OpenOutfitAsync(TodayOutfitProposal proposal, string returnId)
    {
        await Wardrobe.LoadAsync(_lifetime.Token);
        if (!await CheckAccessAsync()) return;
        _returnFocusId = returnId;
        _session = OutfitEditorSession.FromProposal(Wardrobe.Local, proposal.BaseId, proposal.ItemIds, proposal.Occasion);
    }
    private void CloseOutfit() => _session = null;
    private async Task Saved(OutfitSnapshot _) { await Recompute(); _notice = "Outfit guardado en este dispositivo."; }
    public async Task OpenGarmentAsync(string garmentId)
    {
        _editGarment = false;
        await Wardrobe.LoadAsync(_lifetime.Token);
        if (!await CheckAccessAsync() || _session is not null) return;
        _garment = Wardrobe.FindGarmentSnapshot(garmentId);
    }
    private Task OpenGapGarmentAsync(GapGarmentNavigation request)
    { _garmentReturnFocusId = request.ReturnFocusId; _garmentFallbackFocusId = "gap-heading"; return OpenGarmentAsync(request.GarmentId); }
    private async Task OpenQualityGarmentAsync(string id)
    { _garmentReturnFocusId = "quality-next"; _garmentFallbackFocusId = "today-title"; await OpenGarmentAsync(id); _editGarment = _garment is not null; }
    private async Task CloseGarment() { _garment = null; _editGarment = false; _garmentFallbackFocusId = "today-title"; await Recompute(); }
    private async Task GarmentSaved(GarmentSnapshot garment) { _garment = garment; await Recompute(); }
    public void Dispose()
    {
        _disposed = true; Weather.Changed -= WeatherChanged; WeatherStore.Invalidated -= Invalidated;
        _ideaSearch?.Cancel(); _ideaSearch?.Dispose();
        Weather.Leave(); Gaps.Reset(); _lifetime.Cancel(); _lifetime.Dispose();
    }
}
