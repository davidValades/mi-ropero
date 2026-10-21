using Wardrobe.Domain;
using Wardrobe.Today;
using Wardrobe.Today.Models;
namespace Wardrobe.App.Today;
public sealed class DesktopTodayController(DesktopTodayCatalog catalog, TodayWeatherCoordinator weather, TimeProvider clock) : IDisposable
{
    private CancellationTokenSource? _pending;
    private long _cycle;
    private bool _disposed;
    private TodayCatalogInput? _snapshot;
    private WeatherDisplay? _weather;
    private DateOnly _day;
    private TodayClimateContext? _climate;
    private OutfitOccasion _occasion;
    private bool _suspended;
    public IReadOnlyList<TodayOutfitProposal> Proposals { get; private set; } = [];
    public GapAnalysisResult? Gaps { get; private set; }
    public string? Status { get; private set; }
    public bool IsBusy { get; private set; }
    internal IReadOnlyList<ClothingItem> Garments => _snapshot?.Garments ?? [];
    public event Action? Changed;
    public Task RefreshAsync(OutfitOccasion occasion, CancellationToken ct) => RefreshAsync(occasion, ct, reuse: false);
    public Task ResumeAsync(OutfitOccasion occasion, CancellationToken ct) => RefreshAsync(occasion, ct, reuse: true);
    private async Task RefreshAsync(OutfitOccasion occasion, CancellationToken ct, bool reuse)
    {
        if (_disposed) return;
        _suspended = false;
        _pending?.Cancel(); _pending?.Dispose(); _pending = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = _pending.Token; var cycle = ++_cycle;
        IsBusy = true;
        try
        {
            var display = weather.Display;
            var requestedProfile = catalog.ReadProfileId();
            var day = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
            var climate = await weather.ReadClimateForOutfitAsync(token);
            if (!Current(cycle, token)) return;
            if (climate != EffectiveClimate(display) || weather.Display != display)
            { ClearIdeas(); Status = "El perfil o el tiempo han cambiado. Actualiza las ideas."; return; }
            if (reuse && _snapshot is { } cached && cached.ProfileId == requestedProfile && _day == day && _occasion == occasion &&
                _climate == climate && _weather?.Selection == display.Selection)
            {
                var latest = await Task.Run(catalog.Read, token);
                if (!Current(cycle, token)) return;
                if (latest.ProfileId == requestedProfile && latest.Fingerprint == cached.Fingerprint && weather.Display == display)
                { _weather = display; return; }
            }
            ClearIdeas(); Status = "Preparando ideas…"; Changed?.Invoke();
            var generated = await Task.Run(async () =>
            {
                // WardrobeStore opens/disposes its own connection for each read. No UI or editor objects enter this worker.
                var input = catalog.Read();
                var ideas = await new TodayOutfitService().GenerateAsync(input, climate, day, occasion, clock.GetUtcNow(), token).ConfigureAwait(false);
                var job = WardrobeGapAnalyzer.Start(input.Garments, occasion);
                do { token.ThrowIfCancellationRequested(); } while (!job.Step(token));
                return (Snapshot: input, Proposals: ideas, Gaps: job.Result);
            }, token);
            if (!Current(cycle, token)) return;
            var snapshot = generated.Snapshot;
            if (snapshot.ProfileId != requestedProfile)
            { Status = "El perfil ha cambiado. Actualiza las ideas."; return; }
            var current = await Task.Run(catalog.Read, token);
            if (!Current(cycle, token)) return;
            if (current.ProfileId != snapshot.ProfileId || current.Fingerprint != snapshot.Fingerprint || weather.Display != display)
            { Status = "Tu armario o el tiempo han cambiado. Actualiza las ideas."; return; }
            _snapshot = snapshot; _weather = display; _day = day; _climate = climate; _occasion = occasion; Proposals = generated.Proposals; Gaps = generated.Gaps;
            Status = Proposals.Count == 0 ? "Añade prendas o completa su color y estilo para descubrir conjuntos." : null;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        { if (Current(cycle, token)) { ClearIdeas(); Status = "No se pudieron preparar las ideas. Tu armario sigue disponible."; } }
        finally
        {
            if (!_disposed && cycle == _cycle)
            { IsBusy = false; if (token.IsCancellationRequested) Status = "Preparación cancelada. Puedes actualizar las ideas."; Changed?.Invoke(); }
        }
    }
    private void ClearIdeas() { Proposals = []; Gaps = null; _snapshot = null; }
    public void Suspend()
    {
        _suspended = true; _cycle++; _pending?.Cancel(); IsBusy = false;
    }
    private bool Current(long cycle, CancellationToken ct) => !_disposed && cycle == _cycle && !ct.IsCancellationRequested;
    private bool Valid()
    {
        if (_disposed || _suspended || IsBusy || _snapshot is null) return false;
        if (!WeatherStillValid() || _day != DateOnly.FromDateTime(clock.GetLocalNow().DateTime))
        { Proposals = []; Gaps = null; _snapshot = null; Status = "El tiempo o el día han cambiado. Actualiza las ideas."; Changed?.Invoke(); return false; }
        try
        {
            var current = catalog.Read();
            if (current.ProfileId == _snapshot.ProfileId && current.Fingerprint == _snapshot.Fingerprint) return true;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException) { }
        Proposals = []; Gaps = null; _snapshot = null; Status = "La selección ha cambiado. Actualiza las ideas."; Changed?.Invoke(); return false;
    }
    private bool WeatherStillValid()
    {
        var display = weather.Display;
        if (_weather == display && _climate == EffectiveClimate(display)) return true;
        // A pending refresh does not revoke a still-valid manual-city forecast. Automatic
        // location is not trusted across visits; only climate-free local ideas may survive it.
        return display.IsBusy && _weather is { } cached && cached.Selection == display.Selection &&
            SameForecast(cached.Forecast, display.Forecast) && _climate == EffectiveClimate(cached) &&
            (cached.Selection.Mode == WeatherLocationMode.Manual || _climate?.Band == ThermalBand.None);
    }
    private static bool SameForecast(ForecastSnapshot? first, ForecastSnapshot? second) => first == second ||
        first is not null && second is not null && first with { Hourly = second.Hourly } == second &&
        (first.Hourly ?? []).SequenceEqual(second.Hourly ?? []);
    public TodayOutfitProposal? TryOpenProposal(string key)
    { if (!Valid()) return null; return Proposals.FirstOrDefault(p => p.Key == key); }
    public GapExample? TryOpenGapExample(string key, int index)
    {
        if (!Valid()) return null;
        var idea = Gaps?.Ideas.FirstOrDefault(i => i.Key == key);
        return idea is not null && index >= 0 && index < idea.Examples.Count ? idea.Examples[index] : null;
    }
    private TodayClimateContext EffectiveClimate(WeatherDisplay display)
    {
        if (display.Climate.Band == ThermalBand.None || display.Forecast is not { } forecast || display.Selection.Area is not { } area) return TodayClimateContext.Empty;
        DateOnly? forecastDay;
        try { forecastDay = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(forecast.TimeZone)).DateTime); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException) { return TodayClimateContext.Empty; }
        return TodayWeatherRules.CanGuideOutfits(forecast, area, forecastDay, clock.GetUtcNow(), true) ? display.Climate : TodayClimateContext.Empty;
    }
    public void Dispose()
    { if (_disposed) return; _disposed = true; _cycle++; _pending?.Cancel(); _pending?.Dispose(); IsBusy = false; Proposals = []; Gaps = null; Changed = null; }
}
