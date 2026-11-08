using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Wardrobe.Web.Pages;

internal sealed class DiscoverGestureInterop(IJSRuntime javascript) : IAsyncDisposable
{
    private IJSObjectReference? _module;
    public async Task InitializeAsync(ElementReference root, DotNetObjectReference<Descubrir> reference)
    {
        _module = await javascript.InvokeAsync<IJSObjectReference>("import", "./Pages/Descubrir.razor.js");
        await _module.InvokeVoidAsync("initialize", root, reference);
    }
    public async ValueTask DismissAsync(string key, bool liked, bool superLiked = false)
    {
        if (_module is not null) await _module.InvokeVoidAsync("dismiss", key, liked, superLiked);
    }
    public async ValueTask RestoreAsync(string key)
    {
        if (_module is not null) await _module.InvokeVoidAsync("restore", key);
    }
    public async ValueTask DisposeAsync() { if (_module is not null) { await _module.InvokeVoidAsync("dispose"); await _module.DisposeAsync(); } }
}
