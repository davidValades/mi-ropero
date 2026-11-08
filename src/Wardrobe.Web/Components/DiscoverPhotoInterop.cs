using Microsoft.JSInterop;

namespace Wardrobe.Web.Components;

internal sealed class DiscoverPhotoInterop(IJSRuntime javascript) : IAsyncDisposable
{
    private IJSObjectReference? _module;
    public async Task<bool[]> DecodeAsync(string?[] urls)
    {
        _module ??= await javascript.InvokeAsync<IJSObjectReference>("import", "./Components/DiscoverCardView.razor.js");
        return await _module.InvokeAsync<bool[]>("decode", (object)urls);
    }
    public async ValueTask DisposeAsync() { if (_module is not null) await _module.DisposeAsync(); }
}
