using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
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
    [Inject] private Microsoft.Extensions.Logging.ILogger<TodayDashboard> Logger { get; set; } = default!;
    [Parameter] public EventCallback OnAccessLost { get; set; }
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _ideaSearch;
    private long _ideaGeneration;
    private bool _preparingIdeas = true;
    private bool _ideasPartial;
    private bool _loaded, _loadError, _hasAccess, _started, _disposed;
    private Guid? _device;
    private DateOnly _day;
    private OutfitOccasion _occasion = OutfitOccasion.Daily;
    private RecommendationWeatherSnapshot? _lastWeather;
    private string? _ideaKey;
    private IReadOnlyList<TodayOutfitProposal> _proposals = [];
    private IReadOnlyList<DataQualityEntry> _quality = [];
    private bool _editGarment;
    private OutfitEditorSession? _session;
    private GarmentSnapshot? _garment;
    private string? _returnFocusId, _notice;
    private string _garmentReturnFocusId = "gap-heading";
    private string _garmentFallbackFocusId = "today-title";
    private OutfitWearAction? _cardWear;
    private bool _cardWearBusy, _refreshAfterWear;
    private string[] _fixedItemIds = [];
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
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch { if (!_disposed) _loadError = true; }
        finally { if (!_disposed) _loaded = true; }
    }
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (_loaded && _hasAccess && !_loadError && !_started && !_disposed)
        {
            _started = true;
            // The local shortcuts and weather shell render before any search or network work.
            await Task.WhenAll(PrepareInitialIdeasAsync(), EnterWeatherAsync(), SyncAsync());
        }
        if (_refreshAfterWear && !_disposed && _hasAccess)
        {
            _refreshAfterWear = false;
            await PrepareInitialIdeasAsync();
        }
    }
    private void CardWearChanged() => _refreshAfterWear = true;
    private Task RecordCardWearAsync(TodayOutfitProposal proposal, string cardId) =>
        _cardWear?.RecordFromCardAsync(proposal.ItemIds, cardId + "-wear") ?? Task.CompletedTask;
    private async Task PrepareInitialIdeasAsync()
    {
        try
        {
            // In single-threaded WASM, Task.Yield can continue in the same browser turn.
            // A timer boundary lets the already-rendered local dashboard reach the browser first.
            await Task.Delay(1, _lifetime.Token);
            if (!_disposed && _hasAccess) await Recompute();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            Logger.LogWarning(error, "Unable to prepare the initial outfit ideas.");
            if (!_disposed) _notice = "No se pudieron preparar las ideas ahora. Puedes crear un outfit con tus prendas.";
        }
        finally { if (!_disposed) StateHasChanged(); }
    }
    private async Task EnterWeatherAsync()
    {
        try { await Weather.EnterAsync(_lifetime.Token); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) { Logger.LogWarning(error, "Unable to refresh the daily weather."); }
    }
    private async Task SyncAsync()
    {
        try
        {
            var status = await Wardrobe.SynchronizeAsync(_lifetime.Token);
            if (_disposed) return;
            if (status == SyncStatus.AuthenticationRequired)
            {
                await InvokeAsync(LoseAccessAsync);
                return;
            }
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
            await LoseAccessAsync();
        return _hasAccess;
    }
    private async Task LoseAccessAsync()
    {
        _hasAccess = false;
        _ideaSearch?.Cancel(); ++_ideaGeneration;
        _ideaKey = null; Ideas.ResetForSignOut();
        ClosePieceSwap();
        _proposals = []; _quality = []; _session = null; _garment = null; _fixedItemIds = [];
        Weather.ResetForSignOut(); Gaps.Reset();
        await OnAccessLost.InvokeAsync();
    }
    private async Task RefreshCatalog() { await Recompute(); _session?.Refresh(Wardrobe.Local); if (_garment is not null) _garment = Wardrobe.FindGarmentSnapshot(_garment.Id); }
    private async Task Recompute()
    {
        var catalog = Wardrobe.Local;
        var weather = RecommendationWeatherSnapshot.Capture(Weather.Display, _day, Clock.GetUtcNow());
        var climate = weather.Climate; var occasion = _occasion; var day = weather.Day;
        var fixedItems = _fixedItemIds;
        var inputKey = Ideas.InputKey(catalog, climate, day, occasion, fixedItems);
        var key = inputKey + System.Text.Json.JsonSerializer.Serialize(weather.Selection);
        _lastWeather = weather;
        // Reloading the same catalog must neither cancel useful work nor erase its cards.
        if (_ideaKey == key) return;
        _ideaKey = key;
        _ideaSearch?.Cancel(); _ideaSearch?.Dispose();
        _ideaSearch = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var token = _ideaSearch.Token; var generation = ++_ideaGeneration;
        if (_pieceSwap is not null)
        {
            ClosePieceSwap();
            _notice = "Las ideas de hoy se han actualizado. Puedes volver a elegir una alternativa.";
        }
        _proposals = []; _preparingIdeas = true; _ideasPartial = false;
        var published = false;
        try
        {
            var batch = await Ideas.GenerateBatchAsync(catalog, climate, day, occasion, token, fixedItems);
            if (_disposed || token.IsCancellationRequested || generation != _ideaGeneration || occasion != _occasion ||
                !fixedItems.SequenceEqual(_fixedItemIds)) return;
            if (!await CheckAccessAsync()) return;
            if (Ideas.InputKey(Wardrobe.Local, climate, day, occasion, fixedItems) != inputKey ||
                weather != RecommendationWeatherSnapshot.Capture(Weather.Display, _day, Clock.GetUtcNow()))
            {
                // Availability can expire while searching, without any catalog event.
                // Replace the stale search instead of leaving an empty dashboard.
                _ideaKey = null;
                await Recompute();
                return;
            }
            _proposals = batch.Proposals;
            _ideasPartial = batch.IsPartial;
            _quality = WardrobeUsageInsights.GetDataQualityQueue(WebCatalogMapper.ToDomain(catalog.Garments.Values).ToArray());
            published = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { if (generation == _ideaGeneration) { _preparingIdeas = false; if (!published) _ideaKey = null; } }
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
            if (await RefreshDayAsync() || _lastWeather != RecommendationWeatherSnapshot.Capture(Weather.Display, _day, Clock.GetUtcNow())) await Recompute();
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
    private Task SetFixedItemsAsync(IReadOnlyList<string> ids)
    {
        if (_disposed || !_hasAccess) return Task.CompletedTask;
        _fixedItemIds = ids.Order(StringComparer.Ordinal).ToArray();
        return Recompute();
    }

    private string FixedSelectionNotice()
    {
        var now = Clock.GetUtcNow();
        var pieces = _fixedItemIds.Select(Wardrobe.FindGarmentSnapshot).ToArray();
        if (pieces.Any(item => item is null || LaundryPolicy.EffectiveAvailability(item.Availability, item.Laundry, now) != Availability.Available))
            return "Una de las prendas elegidas ya no está disponible. Quítala o elige otra.";
        if (pieces.Any(item => item?.StyleProfile == GarmentStyleProfile.Unknown))
            return "Falta el estilo de alguna prenda elegida. Completa su ficha o elige otra.";
        return _ideasPartial
            ? "No encontramos un conjunto para estas prendas en la búsqueda actual. Prueba otra ocasión o cambia una."
            : "No encontramos un conjunto para estas prendas. Prueba otra ocasión o cambia una.";
    }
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
        if (_session is { CanEdit: true, AllowsPieceLocks: true, Composer: { } composer })
        {
            foreach (var id in _fixedItemIds.Where(proposal.ItemIds.Contains))
            {
                var slot = OutfitSlots.Resolve(Wardrobe.FindGarmentSnapshot(id)?.Category);
                if (composer.ActiveSlots.Contains(slot) && composer.Selected(slot)?.Id == id)
                    _session.SetPieceLocked(slot, true);
            }
        }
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
