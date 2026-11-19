using Wardrobe.Today.Models;

namespace Wardrobe.Today;

/// <summary>Consent, cache and request lifetime. No weather data enters the wardrobe outbox.</summary>
public sealed class TodayWeatherCoordinator : IAsyncDisposable
{
    private readonly IWeatherIdentity _identity;
    private readonly ITodayWeatherStore _store;
    private readonly IWeatherClient _client;
    private readonly IWeatherEnvironment _browser;
    private readonly TimeProvider _clock;
    private readonly bool _reuseSavedLocation;
    private CancellationTokenSource? _pending;
    private long _cycle;
    private TodayWeatherRecord? _record;
    private Guid? _deviceId;
    private bool _active;
    private GeoCell? _confirmedCell;
    private bool _savedForecast;
    private string? _locationError;
    public WeatherDisplay Display { get; private set; } = WeatherDisplay.Empty;
    public event Action? Changed;
    public async Task<TodayClimateContext> ReadClimateForOutfitAsync(CancellationToken ct)
    {
        // An outfit is not a weather visit. Re-read current identity/consent,
        // without activating the coordinator, locating, fetching or publishing.
        var cycle=_cycle;
        try
        {
            var profile=await _identity.ReadProfileIdAsync(ct);
            if (profile is not { } id || id==Guid.Empty || _deviceId is { } previous && previous!=id) return TodayClimateContext.Empty;
            var record=await _store.ReadAsync(id,ct);
            if (record.DeviceId!=id || record.Forecast is not { } forecast || record.Selection.Area is not { } area ||
                record.Selection.Mode==WeatherLocationMode.None) return TodayClimateContext.Empty;
            var confirmed=LocationConfirmed(record.Selection);
            var day=await _browser.GetDateAsync(forecast.TimeZone,_clock.GetUtcNow(),ct);
            if (cycle!=_cycle || await _identity.ReadProfileIdAsync(ct)!=id) return TodayClimateContext.Empty;
            var latest=await _store.ReadAsync(id,ct);
            if (latest.DeviceId!=id || latest.Generation!=record.Generation || latest.Selection!=record.Selection ||
                !TodayWeatherRules.CanGuideOutfits(forecast,area,day,_clock.GetUtcNow(),confirmed)) return TodayClimateContext.Empty;
            if (cycle!=_cycle || await _identity.ReadProfileIdAsync(ct)!=id || cycle!=_cycle) return TodayClimateContext.Empty;
            return TodayWeatherRules.BuildContext(forecast,_savedForecast,_clock.GetUtcNow());
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { return TodayClimateContext.Empty; }
    }
    public TodayWeatherCoordinator(IWeatherIdentity identity, ITodayWeatherStore store, IWeatherClient client, IWeatherEnvironment environment, TimeProvider clock,
        bool reuseSavedLocation = false)
    { _identity=identity; _store=store; _client=client; _browser=environment; _clock=clock; _reuseSavedLocation=reuseSavedLocation; _store.Invalidated+=OnInvalidated; }

    private bool LocationConfirmed(WeatherSelection selection) =>
        selection.Mode==WeatherLocationMode.Manual ||
        selection.Mode==WeatherLocationMode.Automatic && selection.Area is { Cell.IsValid: true } area &&
        (_reuseSavedLocation || _active && _confirmedCell==area.Cell);

    private void Set(WeatherDisplay next) { Display=next; Changed?.Invoke(); }
    private async Task Run(Func<long,CancellationToken,Task> operation, CancellationToken ct)
    {
        _pending?.Cancel(); _pending?.Dispose(); _pending=CancellationTokenSource.CreateLinkedTokenSource(ct);
        var cycle=++_cycle; var token=_pending.Token; _active=true;
        Set(Display with {IsBusy=true, Error=null});
        try
        {
            var profile=await _identity.ReadProfileIdAsync(token);
            if (!Current(cycle,token)) return;
            if (profile is not { } device || device == Guid.Empty) { ResetForSignOut(); return; }
            var record=await _store.ReadAsync(device,token);
            if (!Current(cycle,token)) return;
            if (record.DeviceId!=device) { ResetForSignOut(); return; }
            _deviceId=device; _record=record;
            await operation(cycle,token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception) { if (Current(cycle,token)) Set(WeatherDisplay.Empty with {Error="No se pudo actualizar el tiempo. Tu armario sigue disponible; puedes reintentar o elegir una ciudad."}); }
        finally
        {
            // Cancellation prevents data publication, not finalization by the current
            // owner. A superseding cycle or destroyed view must never be finalized here.
            if (Owns(cycle))
            {
                try
                {
                    var latest = await _identity.ReadProfileIdAsync(CancellationToken.None);
                    if (Owns(cycle))
                    {
                        if (_deviceId is { } owner && latest != owner) ResetForSignOut();
                        else Set(Display with {IsBusy=false});
                    }
                }
                catch { if (Owns(cycle)) ResetForSignOut(); }
            }
        }
    }
    private bool Owns(long cycle) => _active && cycle==_cycle;
    private bool Current(long cycle,CancellationToken ct) => Owns(cycle) && !ct.IsCancellationRequested;
    private async Task<bool> LeaseValid(long cycle,CancellationToken ct)
    {
        if (!Current(cycle,ct) || _deviceId is not { } id || _record is null) return false;
        var profile=await _identity.ReadProfileIdAsync(ct);
        if (!Current(cycle,ct)) return false;
        if (profile!=id) { ResetForSignOut(); return false; }
        var latest=await _store.ReadAsync(id,ct);
        return Current(cycle,ct) && latest.DeviceId==id && latest.Generation==_record.Generation && latest.Selection==_record.Selection;
    }
    public Task EnterAsync(CancellationToken ct) => Run(async (cycle,token) =>
    {
        _confirmedCell=null;
        Set(Display with {Selection=_record!.Selection, Forecast=_record.Forecast, Climate=TodayClimateContext.Empty,Error=_record.Selection.Mode==WeatherLocationMode.None?_locationError:null});
        if (!_reuseSavedLocation && _record.Selection.Mode==WeatherLocationMode.Automatic && await _browser.IsOnlineAsync(token)) await Locate(cycle,token,false);
        else await Forecast(cycle,token,false,LocationConfirmed(_record.Selection));
    },ct);
    public Task ActivateLocationAsync(CancellationToken ct) => Run((cycle,token)=>Locate(cycle,token,true),ct);
    public Task ChooseCityAsync(CityChoice city,CancellationToken ct) => Run(async (cycle,token) =>
    {
        if (!city.Cell.IsValid) throw new ArgumentException("Zona no válida.");
        if (!await LeaseValid(cycle,token)) return;
        var selection=new WeatherSelection(WeatherLocationMode.Manual,new(city.Cell,string.Join(" · ",new[]{city.Name,city.Region,city.Country}.Where(s=>!string.IsNullOrWhiteSpace(s)))));
        _confirmedCell=null;
        _locationError=null;
        _record=await _store.ChangeSelectionAsync(_deviceId!.Value,_record!.Generation,selection,token) ?? throw new IOException();
        Set(Display with {Selection=selection,Forecast=_record.Forecast,Climate=TodayClimateContext.Empty});
        await Forecast(cycle,token,true,true);
    },ct);
    public Task RefreshAsync(CancellationToken ct) => Run(async (cycle,token) =>
    {
        if (!_reuseSavedLocation && _record!.Selection.Mode==WeatherLocationMode.Automatic) await Locate(cycle,token,true);
        else await Forecast(cycle,token,true,LocationConfirmed(_record!.Selection));
    },ct);
    // Read-only lifetime boundary for native catalog/foreground updates. It cancels a
    // pending query but neither asks for a position nor downloads another forecast.
    public Task RefreshPresentationAsync(CancellationToken ct) => Run((cycle,token) =>
    {
        var confirmed = LocationConfirmed(_record!.Selection);
        return Present(_record.Forecast, _savedForecast, confirmed, cycle, token);
    },ct);
    private async Task Locate(long cycle,CancellationToken ct,bool force)
    {
        var position=await _browser.GetPositionAsync(ct);
        if (!await LeaseValid(cycle,ct)) return;
        if (position.Cell is not {IsValid:true} cell)
        {
            if (_reuseSavedLocation && _record!.Selection.Mode!=WeatherLocationMode.None &&
                _record.Selection.Area is { Cell.IsValid: true })
            {
                await Present(_record.Forecast,_savedForecast,true,cycle,ct);
                if (await LeaseValid(cycle,ct))
                    Set(Display with {Error="No se pudo actualizar tu ubicación. Conservamos la zona guardada. Puedes reintentar o elegir una ciudad."});
                return;
            }
            _confirmedCell=null;
            if (position.Problem==GeolocationProblem.Denied && _record!.Selection.Mode==WeatherLocationMode.Automatic)
                _record=await _store.ChangeSelectionAsync(_deviceId!.Value,_record.Generation,WeatherSelection.None,ct) ?? throw new IOException();
            _locationError="No se pudo obtener tu ubicación. Puedes elegir una ciudad.";
            Set(Display with {Selection=_record!.Selection,Forecast=_record.Forecast,Climate=TodayClimateContext.Empty,Error=_locationError,Status=_record.Forecast is null?"Elige tu zona":"Última zona consultada"});
            return;
        }
        var selection=new WeatherSelection(WeatherLocationMode.Automatic,new(cell,"Mi zona · ubicación aproximada"));
        _locationError=null;
        if (_record!.Selection!=selection)
            _record=await _store.ChangeSelectionAsync(_deviceId!.Value,_record.Generation,selection,ct) ?? throw new IOException();
        _confirmedCell=cell;
        Set(Display with {Selection=selection,Forecast=_record.Forecast,Climate=TodayClimateContext.Empty});
        await Forecast(cycle,ct,force,true);
    }
    private async Task Forecast(long cycle,CancellationToken ct,bool force,bool locationConfirmed)
    {
        var selection=_record!.Selection;
        if (selection.Area is not { } area || selection.Mode==WeatherLocationMode.None)
        { Set(Display with {Selection=selection,Forecast=null,Climate=TodayClimateContext.Empty,Status="Elige tu zona"}); return; }
        var online=await _browser.IsOnlineAsync(ct); var previous=_record.Forecast;
        var day=previous is null ? null : await _browser.GetDateAsync(previous.TimeZone,_clock.GetUtcNow(),ct);
        if (!force && online && previous is not null && locationConfirmed && TodayWeatherRules.CanReuseOnline(previous,area,day,_clock.GetUtcNow()))
        { await Present(previous,false,locationConfirmed,cycle,ct); return; }
        if (!online) { await Present(previous,true,locationConfirmed,cycle,ct); return; }
        if (!await LeaseValid(cycle,ct)) return;
        try
        {
            var forecast=await _client.GetForecastAsync(area,ct);
            if (!await LeaseValid(cycle,ct)) return;
            var forecastDay=await _browser.GetDateAsync(forecast.TimeZone,_clock.GetUtcNow(),ct);
            if (forecastDay!=forecast.Day || forecast.Area.Cell!=area.Cell) throw new InvalidDataException();
            if (!await _store.TrySaveForecastAsync(_deviceId!.Value,_record!.Generation,selection,forecast,ct)) return;
            if (!Current(cycle,ct)) return;
            _record=_record with {Forecast=forecast}; await Present(forecast,false,locationConfirmed,cycle,ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            if (await LeaseValid(cycle,ct))
            {
                await Present(previous,true,locationConfirmed,cycle,ct);
                if (await LeaseValid(cycle,ct)) Set(Display with {Error="No se pudo descargar la previsión. Puedes reintentar."});
            }
        }
    }
    private async Task Present(ForecastSnapshot? forecast,bool saved,bool confirmed,long cycle,CancellationToken ct)
    {
        var day=forecast is null ? null : await _browser.GetDateAsync(forecast.TimeZone,_clock.GetUtcNow(),ct);
        if (!await LeaseValid(cycle,ct)) return;
        _savedForecast=saved;
        var usable=forecast is not null && _record?.Selection.Area is { } area && TodayWeatherRules.CanGuideOutfits(forecast,area,day,_clock.GetUtcNow(),confirmed);
        var status=forecast is null ? "Tiempo no disponible sin conexión" : !confirmed ? "Última zona consultada" : usable ? saved ? "Última previsión descargada" : "Previsión de hoy" : "Previsión antigua · no usada para el clima actual";
        Set(Display with {Selection=_record!.Selection,Forecast=forecast,Climate=usable?TodayWeatherRules.BuildContext(forecast!,saved,_clock.GetUtcNow()):TodayClimateContext.Empty,Status=status});
    }
    public async Task<IReadOnlyList<CityChoice>> SearchCitiesAsync(string query,CancellationToken ct)
    {
        var cycle=_cycle;
        var profile=await _identity.ReadProfileIdAsync(ct);
        if (!Current(cycle,ct) || profile is null) return [];
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(ct,_pending?.Token??default);
        try
        {
            var choices=await _client.SearchCitiesAsync(query,linked.Token);
            var latest=await _identity.ReadProfileIdAsync(ct);
            return Current(cycle,ct) && latest==profile ? choices : [];
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested) { return []; }
    }
    public Task ForgetAsync(CancellationToken ct) => Run(async (cycle,token) =>
    {
        if (!await LeaseValid(cycle,token)) return;
        _record=await _store.ForgetAsync(_deviceId!.Value,_record!.Generation,token) ?? throw new IOException();
        if (Current(cycle,token)) Set(WeatherDisplay.Empty);
    },ct);
    private async void OnInvalidated()
    {
        var cycle=_cycle;
        var token=_pending?.Token??default;
        try
        {
            if (!Current(cycle,token) || _deviceId is not { } id) return;
            var profile=await _identity.ReadProfileIdAsync(token); var next=await _store.ReadAsync(id,token);
            if (!Current(cycle,token)) return;
            if (profile!=id) { ResetForSignOut(); return; }
            if (next.Generation!=_record?.Generation)
            {
                _cycle++; _pending?.Cancel(); _record=next; _confirmedCell=null;
                Set(new(next.Selection,next.Forecast,TodayClimateContext.Empty,"Zona actualizada en otra pestaña",null,false));
                return;
            }
            _record=next;
            var confirmed=LocationConfirmed(next.Selection);
            // Revalidate the selected area's forecast without requesting GPS, HTTP or writes.
            await Present(next.Forecast,_savedForecast,confirmed,cycle,token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch { if (Current(cycle,token)) ResetForSignOut(); }
    }
    public void Leave() { _active=false; _cycle++; _pending?.Cancel(); _confirmedCell=null; Display=Display with {IsBusy=false}; }
    public void ResetForSignOut() { Leave(); _record=null; _deviceId=null; _locationError=null; Set(WeatherDisplay.Empty); }
    public ValueTask DisposeAsync() { Leave(); _store.Invalidated-=OnInvalidated; _pending?.Dispose(); return ValueTask.CompletedTask; }
}
