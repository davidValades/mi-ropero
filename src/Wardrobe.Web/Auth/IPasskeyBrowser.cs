namespace Wardrobe.Web.Auth;

public interface IPasskeyBrowser
{
    Task<PasskeyBrowserResponse> CreateAsync(string publicKeyOptionsJson, CancellationToken cancellationToken);
    Task<PasskeyBrowserResponse> GetAsync(string publicKeyOptionsJson, CancellationToken cancellationToken);
}

public sealed record PasskeyBrowserResponse(string Json);
