using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Wardrobe.Web.Components;

internal sealed class NavigationGestureInterop(IJSRuntime js) : IAsyncDisposable
{
    private const string ModulePath = "./Components/AppNavigation.razor.js";
    private const string InitializeMethod = "initialize";
    private const string DisposeMethod = "dispose";
    private IJSObjectReference? _module;
    private ElementReference _element;

    public async ValueTask InitializeAsync(ElementReference element, DotNetObjectReference<AppNavigation> callback)
    {
        _element = element;
        _module = await js.InvokeAsync<IJSObjectReference>("import", ModulePath);
        await _module.InvokeVoidAsync(InitializeMethod, element, callback);
    }

    public async ValueTask DisposeAsync()
    {
        if (_module is null) return;
        try
        {
            await _module.InvokeVoidAsync(DisposeMethod, _element);
            await _module.DisposeAsync();
        }
        catch (JSDisconnectedException) { }
    }
}
