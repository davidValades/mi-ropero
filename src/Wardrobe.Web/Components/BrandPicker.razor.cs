using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using Wardrobe.Contracts;
using Wardrobe.Domain.Brands;
using Wardrobe.Web.State;

namespace Wardrobe.Web.Components;

public partial class BrandPicker
{
    [Parameter, EditorRequired] public BrandSelectionSession Session { get; set; } = default!;
    [Parameter] public IReadOnlyDictionary<Guid, int> Usage { get; set; } = new Dictionary<Guid, int>();
    [Parameter] public EventCallback OnChanged { get; set; }
    private readonly string _inputId = "brand-" + Guid.NewGuid().ToString("N");
    private string _listId => _inputId + "-results";
    private ElementReference _root;
    private BrandPickerInterop? _interop;
    private DotNetObjectReference<BrandPicker>? _reference;
    private bool _open, _confirmNew, _reveal;
    private int _active = -1;
    private IReadOnlyList<BrandSnapshot> Results => Session.Find(Usage);
    private string OptionId(int index) => _inputId + "-option-" + index;
    private string? ActiveId => _open && _active >= 0 && _active < Results.Count ? OptionId(_active) : null;
    private bool CanCreate => BrandCatalog.NormalizeKey(Session.SearchText).Length > 0 && Session.SearchText.Trim().Length <= 128 &&
        !Results.Any(b => BrandCatalog.NormalizeKey(b.DisplayName) == BrandCatalog.NormalizeKey(Session.SearchText) ||
                         b.Aliases.Any(a => BrandCatalog.NormalizeKey(a) == BrandCatalog.NormalizeKey(Session.SearchText)));

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            _reference = DotNetObjectReference.Create(this);
            _interop = new(Javascript);
            await _interop.InitializeAsync(_root, _reference);
        }
        if (_reveal && _interop is not null) { _reveal = false; await _interop.RevealAsync(_root); }
    }
    private void Open() { _open = _reveal = true; _active = -1; }
    private async Task SearchAsync(ChangeEventArgs e)
    {
        Session.Search(e.Value?.ToString() ?? ""); _open = _reveal = true; _active = -1; _confirmNew = false;
        await OnChanged.InvokeAsync();
    }
    private async Task SelectAsync(BrandSnapshot brand)
    { Session.Select(brand); Dismiss(); await OnChanged.InvokeAsync(); }
    private async Task ClearAsync() { Session.Clear(); Dismiss(); await OnChanged.InvokeAsync(); }
    private async Task CreateAsync() { Session.ConfirmNew(Session.SearchText); Dismiss(); await OnChanged.InvokeAsync(); }
    private void Dismiss() { _open = _confirmNew = _reveal = false; _active = -1; }
    [JSInvokable] public async Task DismissBrandPicker() => await InvokeAsync(() => { Dismiss(); StateHasChanged(); });
    private async Task KeyAsync(KeyboardEventArgs e)
    {
        if (e.IsComposing) return;
        if (e.Key == "Escape") { Dismiss(); return; }
        if (e.Key is "ArrowDown" or "ArrowUp")
        {
            _open = _reveal = true; var count = Results.Count;
            if (count > 0) _active = e.Key == "ArrowDown" ? (_active + 1) % count : (_active <= 0 ? count - 1 : _active - 1);
        }
        if (e.Key == "Enter" && _open && Results.Count > 0 && !_confirmNew)
            await SelectAsync(Results[_active < 0 || _active >= Results.Count ? 0 : _active]);
    }
    public async ValueTask DisposeAsync()
    {
        if (_interop is not null) await _interop.DisposeAsync();
        _reference?.Dispose();
    }
}

internal sealed class BrandPickerInterop(IJSRuntime javascript) : IAsyncDisposable
{
    private const string ModulePath = "./Components/BrandPicker.razor.js";
    private IJSObjectReference? _module, _binding;
    public async ValueTask RevealAsync(ElementReference root)
    {
        if (_module is not null) await _module.InvokeVoidAsync("reveal", root);
    }
    public async ValueTask InitializeAsync(ElementReference root, DotNetObjectReference<BrandPicker> reference)
    {
        _module = await javascript.InvokeAsync<IJSObjectReference>("import", ModulePath);
        _binding = await _module.InvokeAsync<IJSObjectReference>("initialize", root, reference);
    }
    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_binding is not null) { await _binding.InvokeVoidAsync("dispose"); await _binding.DisposeAsync(); }
            if (_module is not null) await _module.DisposeAsync();
        }
        catch (JSDisconnectedException) { }
    }
}
