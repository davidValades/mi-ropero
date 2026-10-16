using Wardrobe.Domain;
using Wardrobe.Today;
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
    public IReadOnlyList<TodayOutfitProposal> Proposals { get; private set; } = [];
    public GapAnalysisResult? Gaps { get; private set; }
    public string? Status { get; private set; }
    public bool IsBusy { get; private set; }
    public event Action? Changed;
    public async Task RefreshAsync(OutfitOccasion occasion, CancellationToken ct)
    {
        if (_disposed) return;
        _pending?.Cancel(); _pending?.Dispose(); _pending = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = _pending.Token; var cycle = ++_cycle;
        Proposals = []; Gaps = null; _snapshot = null; IsBusy = true; Status = "Preparando ideas…"; Changed?.Invoke();
        try
        {
            var snapshot = catalog.Read(); var display = weather.Display;
            var day = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
            var climate = EffectiveClimate(display);
            var proposals = await new TodayOutfitService().GenerateAsync(snapshot, climate, day, occasion, clock.GetUtcNow(), token);
            var job = WardrobeGapAnalyzer.Start(snapshot.Garments, occasion);
            do { await Task.Yield(); token.ThrowIfCancellationRequested(); } while (!job.Step(token));
            if (!Current(cycle, token)) return;
            var current = catalog.Read();
            if (current.ProfileId != snapshot.ProfileId || current.Fingerprint != snapshot.Fingerprint || weather.Display != display)
            { Status = "Tu armario o el tiempo han cambiado. Actualiza las ideas."; return; }
            _snapshot = snapshot; _weather = display; _day = day; _climate = climate; Proposals = proposals; Gaps = job.Result;
            Status = proposals.Count == 0 ? "Añade prendas o completa su color y estilo para descubrir conjuntos." : null;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        { if (Current(cycle, token)) Status = "No se pudieron preparar las ideas. Tu armario sigue disponible."; }
        finally
        {
            if (!_disposed && cycle == _cycle)
            { IsBusy = false; if (token.IsCancellationRequested) Status = "Preparación cancelada. Puedes actualizar las ideas."; Changed?.Invoke(); }
        }
    }
    private bool Current(long cycle, CancellationToken ct) => !_disposed && cycle == _cycle && !ct.IsCancellationRequested;
    private bool Valid()
    {
        if (_disposed || IsBusy || _snapshot is null) return false;
        if (_weather != weather.Display || _day != DateOnly.FromDateTime(clock.GetLocalNow().DateTime) || _climate != EffectiveClimate(weather.Display))
        { Proposals = []; Gaps = null; _snapshot = null; Status = "El tiempo o el día han cambiado. Actualiza las ideas."; Changed?.Invoke(); return false; }
        try
        {
            var current = catalog.Read();
            if (current.ProfileId == _snapshot.ProfileId && current.Fingerprint == _snapshot.Fingerprint) return true;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException) { }
        Proposals = []; Gaps = null; _snapshot = null; Status = "La selección ha cambiado. Actualiza las ideas."; Changed?.Invoke(); return false;
    }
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
