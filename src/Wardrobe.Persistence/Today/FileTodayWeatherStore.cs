using Wardrobe.Today;
using Wardrobe.Today.Models;
using Wardrobe.Persistence.Photos;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace Wardrobe.Persistence.Today;
public sealed class FileTodayWeatherStore : ITodayWeatherStore, IDisposable
{
    private static readonly ConcurrentDictionary<string, List<WeakReference<FileTodayWeatherStore>>> Watchers = new();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { RespectRequiredConstructorParameters = true };
    private readonly string _path, _key, _mutexName;
    private readonly List<WeakReference<FileTodayWeatherStore>> _watchers;
    private bool _disposed;
    public FileTodayWeatherStore(string dataRoot)
    {
        _path = Path.Combine(Path.GetFullPath(dataRoot), "today-weather.json");
        _key = OperatingSystem.IsWindows() ? _path.ToUpperInvariant() : _path;
        _mutexName = "WardrobeWeather-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(_key)));
        _watchers = Watchers.GetOrAdd(_key, _ => []);
        lock (_watchers) { _watchers.RemoveAll(w => !w.TryGetTarget(out _)); _watchers.Add(new(this)); }
    }
    public event Action? Invalidated;
    public string? ReadNotice { get; private set; }
    public Task<TodayWeatherRecord> ReadAsync(Guid id, CancellationToken ct) => Task.FromResult(Exclusive(id, ct, () => ReadFor(id)));
    public Task<TodayWeatherRecord?> ChangeSelectionAsync(Guid id, long generation, WeatherSelection next, CancellationToken ct)
    {
        ValidateSelection(next);
        var changed = Exclusive(id, ct, () =>
        {
            var prior = ReadFor(id);
            if (prior.Generation != generation) return null;
            var value = prior with { Generation = checked(generation + 1), Selection = next,
                Forecast = prior.Selection.Area?.Cell == next.Area?.Cell && next.Mode != WeatherLocationMode.None ? prior.Forecast : null };
            Write(value); return value;
        });
        if (changed is not null) NotifyOtherReaders();
        return Task.FromResult(changed);
    }
    public Task<bool> TrySaveForecastAsync(Guid id, long generation, WeatherSelection expected, ForecastSnapshot forecast, CancellationToken ct)
    {
        ValidateSelection(expected); ValidateForecast(forecast);
        var saved = Exclusive(id, ct, () =>
        {
            var current = ReadRaw();
            if (current.DeviceId != id || current.Generation != generation || current.Selection != expected ||
                expected.Mode == WeatherLocationMode.None || expected.Area?.Cell != forecast.Area.Cell) return false;
            Write(current with { Forecast = forecast }); return true;
        });
        if (saved) NotifyOtherReaders();
        return Task.FromResult(saved);
    }
    public Task<TodayWeatherRecord?> ForgetAsync(Guid id, long generation, CancellationToken ct)
        => ChangeSelectionAsync(id, generation, WeatherSelection.None, ct);

    private T Exclusive<T>(Guid id, CancellationToken ct, Func<T> action)
    {
        ObjectDisposedException.ThrowIf(_disposed, this); ct.ThrowIfCancellationRequested();
        if (id == Guid.Empty) throw new ArgumentException("Perfil local no válido.", nameof(id));
        using var mutex = new Mutex(false, _mutexName); var held = false;
        try
        {
            try { held = mutex.WaitOne(TimeSpan.FromSeconds(2)); } catch (AbandonedMutexException) { held = true; }
            if (!held) throw new IOException("El tiempo se está guardando. Vuelve a intentarlo.");
            ct.ThrowIfCancellationRequested(); PrimaryPhotoPreferencesStore.RejectLinks(_path); return action();
        }
        finally { if (held) mutex.ReleaseMutex(); }
    }
    private TodayWeatherRecord ReadFor(Guid id)
    {
        var raw = ReadRaw();
        return raw.DeviceId == id ? raw : new(1, id, raw.DeviceId is null ? raw.Generation : checked(raw.Generation + 1), WeatherSelection.None, null);
    }
    private TodayWeatherRecord ReadRaw()
    {
        ReadNotice = null;
        if (!File.Exists(_path)) return new(1, null, 0, WeatherSelection.None, null);
        try
        {
            var record = Wardrobe.Today.WeatherForecastValidation.DecodeRecord(File.ReadAllText(_path), Json);
            if (record is null || record.SchemaVersion != 1 || record.Generation < 0 || record.DeviceId == Guid.Empty)
                throw new InvalidDataException();
            ValidateSelection(record.Selection);
            if (record.Forecast is not null)
            {
                ValidateForecast(record.Forecast);
                if (record.Selection.Mode == WeatherLocationMode.None || record.Selection.Area?.Cell != record.Forecast.Area.Cell) throw new InvalidDataException();
            }
            return record;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or ArgumentException or OverflowException)
        { ReadNotice = "La previsión guardada no es válida. Puedes elegir una ciudad."; return new(1, null, 0, WeatherSelection.None, null); }
    }
    private static void ValidateSelection(WeatherSelection next)
    {
        if (next is null || !Enum.IsDefined(next.Mode) || next.Mode == WeatherLocationMode.None && next.Area is not null ||
            next.Mode != WeatherLocationMode.None && (next.Area?.Cell?.IsValid != true || string.IsNullOrWhiteSpace(next.Area.Label)))
            throw new InvalidDataException("Zona meteorológica no válida.");
    }
    private static void ValidateForecast(ForecastSnapshot forecast)
    {
        if (forecast is null || forecast.Area?.Cell?.IsValid != true || string.IsNullOrWhiteSpace(forecast.Area.Label) || string.IsNullOrWhiteSpace(forecast.TimeZone) ||
            new[] { forecast.TemperatureC, forecast.ApparentC, forecast.MinC, forecast.MaxC }.Any(v => v is { } n && (!double.IsFinite(n) || n is < -100 or > 70)) ||
            forecast.RainProbability is { } rain && (!double.IsFinite(rain) || rain is < 0 or > 100) ||
            forecast.WindKmh is { } wind && (!double.IsFinite(wind) || wind is < 0 or > 400) || forecast.MinC > forecast.MaxC)
            throw new InvalidDataException("Previsión no válida.");
    }
    private void Write(TodayWeatherRecord value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!); var temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { JsonSerializer.Serialize(stream, value, Json); stream.Flush(true); }
            PrimaryPhotoPreferencesStore.RejectLinks(_path); File.Move(temp, _path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    private void NotifyOtherReaders()
    {
        FileTodayWeatherStore[] readers;
        lock (_watchers)
        {
            _watchers.RemoveAll(w => !w.TryGetTarget(out var target) || target._disposed);
            readers = _watchers.Select(w => w.TryGetTarget(out var target) ? target : null).OfType<FileTodayWeatherStore>().Where(s => s != this).ToArray();
        }
        foreach (var reader in readers) reader.Invalidated?.Invoke();
    }
    public void Revalidate() { if (!_disposed) Invalidated?.Invoke(); }
    public void Dispose() { _disposed = true; lock (_watchers) _watchers.RemoveAll(w => !w.TryGetTarget(out var target) || target == this); }
}
