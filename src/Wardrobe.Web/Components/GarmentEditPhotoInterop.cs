using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Wardrobe.Web.Components;

internal sealed class GarmentEditPhotoInterop(IJSRuntime js) : IAsyncDisposable
{
    private const string ModulePath = "./Components/GarmentEditPhoto.razor.js";
    private const string InitializeMethod = "initialize";
    private const string DisposeMethod = "dispose";
    private IJSObjectReference? _module;
    private ElementReference _element;
    private bool _disposed;
    public async ValueTask InitializeAsync(ElementReference element)
    {
        _element = element;
        var module = await js.InvokeAsync<IJSObjectReference>("import", ModulePath);
        // Information may have been replaced by the editor while the module loaded.
        if (_disposed) { await module.DisposeAsync(); return; }
        _module = module;
        await _module.InvokeVoidAsync(InitializeMethod, element);
    }
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        if (_module is null) return;
        try { await _module.InvokeVoidAsync(DisposeMethod, _element); await _module.DisposeAsync(); }
        catch (JSDisconnectedException) { }
    }
}
