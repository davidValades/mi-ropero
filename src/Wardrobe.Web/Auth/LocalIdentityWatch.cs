using Microsoft.JSInterop;

namespace Wardrobe.Web.Auth;

// Reuse the local-store invalidation channel without loading weather or contacting the API.
internal sealed class LocalIdentityWatch(IJSRuntime javascript, Func<Task> changed) : IAsyncDisposable
{
    private Task? _start;
    private IJSObjectReference? _module;
    private DotNetObjectReference<LocalIdentityWatch>? _reference;
    private int? _handle;
    private bool _disposed;

    public bool IsActive => !_disposed && _handle.HasValue;
    public Task StartAsync() => _start ??= StartCoreAsync();

    private async Task StartCoreAsync()
    {
        _module = await javascript.InvokeAsync<IJSObjectReference>("import", "/js/wardrobe-indexeddb.js");
        if (_disposed) return;
        _reference = DotNetObjectReference.Create(this);
        // Always observe registration so disposal can release even a late handle.
        _handle = await _module.InvokeAsync<int>("watchTodayInvalidation", _reference);
    }

    [JSInvokable] public Task TodayInvalidated() => _disposed ? Task.CompletedTask : changed();

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        try { if (_start is not null) await _start; }
        catch (JSException) { }
        finally
        {
            try
            {
                if (_module is not null)
                {
                    try { if (_handle is { } handle) await _module.InvokeVoidAsync("releaseTodayInvalidation", handle); }
                    finally { await _module.DisposeAsync(); }
                }
            }
            catch (JSException) { }
            finally { _reference?.Dispose(); }
        }
    }
}
