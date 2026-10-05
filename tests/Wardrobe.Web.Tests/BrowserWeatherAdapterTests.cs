using Microsoft.JSInterop;
using Wardrobe.Web.Today;
using Xunit;

namespace Wardrobe.Web.Tests;
public sealed class BrowserWeatherAdapterTests
{
    [Fact]
    public async Task EmptyOrInvalidPositionResponseIsNotASuccess()
    {
        await using var adapter = new BrowserWeatherAdapter(new WeatherJavascript());
        var result = await adapter.GetPositionAsync(default);
        Assert.Equal(GeolocationProblem.Unavailable, result.Problem); Assert.Null(result.Cell);
    }
    private sealed class WeatherJavascript : IJSRuntime, IJSObjectReference
    {
        public ValueTask<T> InvokeAsync<T>(string name, object?[]? args) => InvokeAsync<T>(name, default, args);
        public ValueTask<T> InvokeAsync<T>(string name, CancellationToken ct, object?[]? args) =>
            ValueTask.FromResult((T)(name == "import" ? (object)this : new GeoLocationResult(null, null)));
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
