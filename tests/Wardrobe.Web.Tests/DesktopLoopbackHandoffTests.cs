using System.Net;
using Microsoft.Playwright;
using Wardrobe.App;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class DesktopLoopbackHandoffTests
{
    [Theory]
    [InlineData("strict-origin-when-cross-origin")]
    [InlineData("no-referrer")]
    [InlineData("")]
    public async Task HttpsBrowserHandsAuthorizationToTheRealDesktopListener(string initialPolicy)
    {
        const string origin = "https://pairing.wardrobe.test";
        const string state = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        using var listener = new LoopbackPairingListener(origin);
        var callbackUrl = listener.CreateLoopbackUri(state);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var callbackTask = listener.WaitForCompletionAsync(timeout.Token);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var page = await browser.NewPageAsync();
        var script = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "src", "Wardrobe.Web", "wwwroot", "js", "passkeys.js"));
        // HTTPS is fulfilled in-process, without a remote server or certificate exceptions.
        await page.RouteAsync(origin + "/**", async route =>
        {
            if (route.Request.Url.EndsWith("/passkeys.js", StringComparison.Ordinal))
                await route.FulfillAsync(new() { ContentType = "text/javascript", Body = script });
            else
                await route.FulfillAsync(new()
                {
                    ContentType = "text/html",
                    Body = $$"""
                        <!doctype html><html><head><meta name="referrer" content="{{initialPolicy}}"></head>
                        <body><button id="connect">Conectar</button><script type="module">
                        import { postDesktopAuthorization } from '/passkeys.js';
                        document.querySelector('#connect').addEventListener('click', () =>
                            postDesktopAuthorization('{{callbackUrl}}', '{{state}}',
                                '22222222-2222-2222-2222-222222222222', 'test-only-device-token',
                                '{{DateTimeOffset.UtcNow.AddDays(30):O}}'));
                        </script></body></html>
                        """
                });
        });
        string? observedOrigin = null;
        string? observedReferrer = null;
        page.Request += (_, request) =>
        {
            if (request.Url == callbackUrl.AbsoluteUri)
            {
                observedOrigin = request.Headers.GetValueOrDefault("origin");
                observedReferrer = request.Headers.GetValueOrDefault("referer");
            }
        };
        await page.GotoAsync(origin + "/desktop-pair?redirect_uri=" + Uri.EscapeDataString(callbackUrl.AbsoluteUri) + "&state=" + state);
        await page.GetByRole(AriaRole.Button, new() { Name = "Conectar" }).ClickAsync();
        LoopbackPairingCallback callback;
        try { callback = await callbackTask; }
        catch (UnauthorizedAccessException)
        {
            throw new Xunit.Sdk.XunitException($"El receptor real rechazó el POST desde HTTPS. Origin recibido: {observedOrigin ?? "ausente"}.");
        }
        Assert.Equal(origin, observedOrigin);
        Assert.Equal(origin + "/", observedReferrer);
        Assert.Equal(state, callback.State);
        Assert.Equal(Guid.Parse("22222222-2222-2222-2222-222222222222"), callback.DeviceId);
        Assert.Equal("test-only-device-token", callback.DeviceToken);
        await page.GetByText("Autorización recibida. Puedes volver a Mi Ropero.").WaitForAsync();
        Assert.Equal(callbackUrl.AbsoluteUri, page.Url);
    }

    [Theory]
    [InlineData("https://untrusted.wardrobe.test", false, false)]
    [InlineData("null", false, false)]
    [InlineData("https://mi-ropero.vercel.app", true, false)]
    [InlineData("https://mi-ropero.vercel.app", false, true)]
    public async Task DesktopStillRejectsUntrustedOrInvalidAuthorization(string origin, bool wrongState, bool expired)
    {
        using var listener = new LoopbackPairingListener();
        var callbackUrl = listener.CreateLoopbackUri(new string('a', 64));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var callbackTask = listener.WaitForCompletionAsync(timeout.Token);
        using var http = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, callbackUrl)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["state"] = new string(wrongState ? 'b' : 'a', 64),
                ["deviceId"] = "22222222-2222-2222-2222-222222222222",
                ["deviceToken"] = "test-only-device-token",
                ["expiresAtUtc"] = DateTimeOffset.UtcNow.AddMinutes(expired ? -10 : 10).ToString("O")
            })
        };
        request.Headers.TryAddWithoutValidation("Origin", origin);
        using var response = await http.SendAsync(request, timeout.Token);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await callbackTask);
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Wardrobe.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("No se encontró Wardrobe.sln.");
    }
}
