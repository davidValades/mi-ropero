using Microsoft.JSInterop;

namespace Wardrobe.Web.State;

public sealed class PwaUpdateState(IJSRuntime javascript) : IAsyncDisposable
{
    private IJSObjectReference? _module;
    private DotNetObjectReference<PwaUpdateState>? _callback;
    public bool Available { get; private set; }
    public event Action? Changed;

    public async Task InitializeAsync()
    {
        if (_module is not null) return;
        _callback = DotNetObjectReference.Create(this);
        _module = await javascript.InvokeAsync<IJSObjectReference>("import", "./js/app-update.js");
        Available = await _module.InvokeAsync<bool>("initialize", _callback);
        Changed?.Invoke();
    }

    [JSInvokable]
    public void UpdateAvailable()
    {
        Available = true;
        Changed?.Invoke();
    }

    public async Task ReloadAsync()
    {
        if (_module is not null) await _module.InvokeVoidAsync("reload");
    }

    public async ValueTask DisposeAsync()
    {
        if (_module is not null)
        {
            await _module.InvokeVoidAsync("dispose");
            await _module.DisposeAsync();
        }
        _callback?.Dispose();
    }
}
