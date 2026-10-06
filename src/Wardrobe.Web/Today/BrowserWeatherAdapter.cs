using System.Globalization;
using Microsoft.JSInterop;

namespace Wardrobe.Web.Today;

public sealed class BrowserWeatherAdapter(IJSRuntime javascript) : IWeatherBrowser, IAsyncDisposable
{
    private Task<IJSObjectReference>? _module;
    private Task<IJSObjectReference> Module() => _module ??= javascript.InvokeAsync<IJSObjectReference>("import", "/js/today-browser.js").AsTask();
    public async Task<GeoLocationResult> GetPositionAsync(CancellationToken cancellationToken)
    {
        var result = await (await Module()).InvokeAsync<GeoLocationResult>("getPosition", cancellationToken);
        if (result.Cell is { IsValid: false } || result.Problem is { } problem && !Enum.IsDefined(problem)) return new(null, GeolocationProblem.Invalid);
        return result.Cell is null && result.Problem is null ? new(null, GeolocationProblem.Unavailable) : result;
    }
    public async Task<DateOnly?> GetDateAsync(string? timeZone, DateTimeOffset instantUtc, CancellationToken cancellationToken)
    {
        var value = await (await Module()).InvokeAsync<string?>("localDateInZone", cancellationToken, timeZone, instantUtc.ToString("O", CultureInfo.InvariantCulture));
        return DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
    }
    public async Task<bool> IsOnlineAsync(CancellationToken cancellationToken) => await (await Module()).InvokeAsync<bool>("isOnline", cancellationToken);
    public async ValueTask DisposeAsync() { if (_module is not null) await (await _module).DisposeAsync(); }
}
