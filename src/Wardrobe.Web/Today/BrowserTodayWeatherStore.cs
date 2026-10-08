using System.Text.Json;
using Microsoft.JSInterop;

namespace Wardrobe.Web.Today;
public sealed class BrowserTodayWeatherStore(IJSRuntime javascript) : ITodayWeatherStore, IAsyncDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private Task<IJSObjectReference>? _module;
    private DotNetObjectReference<BrowserTodayWeatherStore>? _reference;
    private int _handle;
    public event Action? Invalidated;
    private async Task<IJSObjectReference> Module()
    {
        _module ??= javascript.InvokeAsync<IJSObjectReference>("import", "/js/wardrobe-indexeddb.js").AsTask();
        var module = await _module;
        if (_reference is null) { _reference = DotNetObjectReference.Create(this); _handle = await module.InvokeAsync<int>("watchTodayInvalidation", _reference); }
        return module;
    }
    [JSInvokable] public void TodayInvalidated() => Invalidated?.Invoke();
    private static TodayWeatherRecord? Decode(string? value)
    {
        if (value is null) return null;
        var record = Wardrobe.Today.WeatherForecastValidation.DecodeRecord(value, Json);
        if (record is null || record.SchemaVersion != 1 || record.Generation < 0 || record.Selection is null || !Enum.IsDefined(record.Selection.Mode) ||
            record.Selection.Mode != WeatherLocationMode.None && record.Selection.Area?.Cell.IsValid != true)
            throw new InvalidDataException("La configuración de Hoy no es válida.");
        return record;
    }
    public async Task<TodayWeatherRecord> ReadAsync(Guid deviceId, CancellationToken ct) =>
        Decode(await (await Module()).InvokeAsync<string>("readToday", ct, deviceId.ToString())) ?? throw new InvalidDataException("Hoy no disponible.");
    public async Task<TodayWeatherRecord?> ChangeSelectionAsync(Guid deviceId, long expectedGeneration, WeatherSelection next, CancellationToken ct) =>
        Decode(await (await Module()).InvokeAsync<string?>("changeTodaySelection", ct, deviceId.ToString(), expectedGeneration, JsonSerializer.Serialize(next, Json)));
    public async Task<bool> TrySaveForecastAsync(Guid deviceId, long generation, WeatherSelection expected, ForecastSnapshot forecast, CancellationToken ct) =>
        await (await Module()).InvokeAsync<bool>("saveTodayForecast", ct, deviceId.ToString(), generation, JsonSerializer.Serialize(expected, Json), JsonSerializer.Serialize(forecast, Json));
    public async Task<TodayWeatherRecord?> ForgetAsync(Guid deviceId, long expectedGeneration, CancellationToken ct) =>
        Decode(await (await Module()).InvokeAsync<string?>("forgetToday", ct, deviceId.ToString(), expectedGeneration));
    public async ValueTask DisposeAsync()
    {
        if (_module is not null) { var module = await _module; await module.InvokeVoidAsync("releaseTodayInvalidation", _handle); await module.DisposeAsync(); }
        _reference?.Dispose();
    }
}
