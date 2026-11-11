using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Wardrobe.Web.Pages;

internal sealed class DiscoverGestureInterop(IJSRuntime javascript) : IAsyncDisposable
{
    private IJSObjectReference? _module;
    private bool _initialized;
    public async Task InitializeAsync(ElementReference root, DotNetObjectReference<Descubrir> reference, CancellationToken lifetime)
    {
        _module = await javascript.InvokeAsync<IJSObjectReference>("import", "./Pages/Descubrir.razor.js");
        if (lifetime.IsCancellationRequested) return;
        await _module.InvokeVoidAsync("initialize", root, reference);
        _initialized = true;
    }
    public async ValueTask DismissAsync(string key, bool liked, bool superLiked = false)
    {
        if (_module is not null) await _module.InvokeVoidAsync("dismiss", key, liked, superLiked);
    }
    public async ValueTask RestoreAsync(string key)
    {
        if (_module is not null) await _module.InvokeVoidAsync("restore", key);
    }
    public async ValueTask DisposeAsync()
    {
        if (_module is null) return;
        try { if (_initialized) await _module.InvokeVoidAsync("dispose"); }
        finally { await _module.DisposeAsync(); }
    }
}
