using Microsoft.JSInterop;

namespace Wardrobe.Web.Tests.Fakes;

// Only the browser storage boundary is replaced. The real store owns its JSON format.
internal sealed class SerializedLocalStoreJavascript : IJSRuntime, IJSObjectReference
{
    private string _state = "null", _outbox = "[]";

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
        InvokeAsync<TValue>(identifier, CancellationToken.None, args);

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (identifier == "import" && args is ["./js/wardrobe-indexeddb.js"])
            return ValueTask.FromResult((TValue)(object)this);
        if (identifier == "saveSnapshot" && args is [string state, string outbox])
        {
            _state = state; _outbox = outbox;
            return ValueTask.FromResult(default(TValue)!);
        }
        if (identifier == "read")
            return ValueTask.FromResult((TValue)(object)$"{{\"state\":{_state},\"outbox\":{_outbox}}}");
        throw new InvalidOperationException($"Unexpected browser storage call: {identifier}");
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
