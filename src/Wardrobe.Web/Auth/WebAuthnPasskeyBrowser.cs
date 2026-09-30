using Microsoft.JSInterop;

namespace Wardrobe.Web.Auth;

public sealed class WebAuthnPasskeyBrowser : IPasskeyBrowser, IAsyncDisposable
{
    private readonly IJSRuntime _javascript;
    private Task<IJSObjectReference>? _module;

    public WebAuthnPasskeyBrowser(IJSRuntime javascript)
    {
        _javascript = javascript;
    }

    public Task<PasskeyBrowserResponse> CreateAsync(string publicKeyOptionsJson, CancellationToken cancellationToken) =>
        InvokeAsync("createPasskey", publicKeyOptionsJson, cancellationToken);

    public Task<PasskeyBrowserResponse> GetAsync(string publicKeyOptionsJson, CancellationToken cancellationToken) =>
        InvokeAsync("getPasskey", publicKeyOptionsJson, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        if (_module is not null)
            await (await _module).DisposeAsync();
    }

    private async Task<PasskeyBrowserResponse> InvokeAsync(string identifier, string publicKeyOptionsJson, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(publicKeyOptionsJson))
            throw new ArgumentException("La solicitud de passkey no es válida.", nameof(publicKeyOptionsJson));

        var json = await (await ModuleAsync()).InvokeAsync<string>(identifier, cancellationToken, publicKeyOptionsJson);
        return string.IsNullOrWhiteSpace(json)
            ? throw new InvalidDataException("El navegador no devolvió una respuesta de passkey válida.")
            : new PasskeyBrowserResponse(json);
    }

    private Task<IJSObjectReference> ModuleAsync() =>
        _module ??= _javascript.InvokeAsync<IJSObjectReference>("import", "./js/passkeys.js").AsTask();
}
