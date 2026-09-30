using Wardrobe.Web.Auth;

namespace Wardrobe.Web.Tests.Fakes;

internal sealed class FakePasskeyBrowser : IPasskeyBrowser
{
    public int CreateCalls { get; private set; }
    public int GetCalls { get; private set; }

    public Task<PasskeyBrowserResponse> CreateAsync(string publicKeyOptionsJson, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CreateCalls++;
        return Task.FromResult(new PasskeyBrowserResponse("{\"id\":\"fake-registration\"}"));
    }

    public Task<PasskeyBrowserResponse> GetAsync(string publicKeyOptionsJson, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        GetCalls++;
        return Task.FromResult(new PasskeyBrowserResponse("{\"id\":\"fake-authentication\"}"));
    }
}
