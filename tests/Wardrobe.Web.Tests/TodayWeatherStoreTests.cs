using Microsoft.JSInterop;
using Wardrobe.Web.Today;
using Xunit;

namespace Wardrobe.Web.Tests;
public sealed class TodayWeatherStoreTests
{
    [Fact]
    public async Task UnknownRecordCannotReactivateAutomaticLocation()
    {
        await using var store = new BrowserTodayWeatherStore(new RecordJavascript());
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ReadAsync(Guid.NewGuid(), default));
    }
    private sealed class RecordJavascript : IJSRuntime, IJSObjectReference
    {
        public ValueTask<T> InvokeAsync<T>(string name, object?[]? args) => InvokeAsync<T>(name, default, args);
        public ValueTask<T> InvokeAsync<T>(string name, CancellationToken ct, object?[]? args)
        {
            if (name == "releaseTodayInvalidation") return ValueTask.FromResult(default(T)!);
            object? value = name == "import" ? this : name == "watchTodayInvalidation" ? 1 :
                "{\"schemaVersion\":99,\"generation\":0,\"selection\":{\"mode\":1,\"area\":null}}";
            return ValueTask.FromResult((T)value!);
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
