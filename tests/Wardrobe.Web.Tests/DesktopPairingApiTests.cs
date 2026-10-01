using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Wardrobe.Web.Auth;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class DesktopPairingApiTests
{
    [Fact]
    public async Task DesktopPairingRequestsADeviceTokenForTheLoopbackHandoff()
    {
        string? requestJson = null;
        var handler = new RecordingHandler(async request =>
        {
            requestJson = await request.Content!.ReadAsStringAsync();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    ownerId = "11111111-1111-1111-1111-111111111111",
                    deviceId = "22222222-2222-2222-2222-222222222222",
                    expiresAtUtc = "2026-10-01T12:00:00Z",
                    deviceToken = "one-time-desktop-session"
                })
            };
        });
        var client = new HttpIdentityApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://mi-ropero.vercel.app/") });

        var result = await client.CompleteDesktopPairingAsync(
            "pairing-code", "ceremony-id", new PasskeyBrowserResponse("{\"credential\":true}"), "Wardrobe Desktop", CancellationToken.None);

        using var json = JsonDocument.Parse(requestJson!);
        Assert.Equal("desktop", json.RootElement.GetProperty("client").GetString());
        Assert.Equal("one-time-desktop-session", result.DeviceToken);
    }

    [Fact]
    public async Task DesktopCodePairingSendsCodeOnlyInPostBodyAndRequestsDesktopToken()
    {
        var handler = new RecordingHandler(async request =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://mi-ropero.vercel.app/api/devices/pairings/code/complete", request.RequestUri!.AbsoluteUri);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Equal("temporary-code", json.RootElement.GetProperty("pairingToken").GetString());
            Assert.Equal("desktop", json.RootElement.GetProperty("client").GetString());
            Assert.False(json.RootElement.TryGetProperty("responseJson", out _));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new BrowserSession(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow.AddDays(30), null, "desktop-session"))
            };
        });
        var client = new HttpIdentityApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://mi-ropero.vercel.app") });
        var result = await client.CompleteCodePairingAsync(" temporary-code ", "Mi PC", desktop: true, CancellationToken.None);
        Assert.Equal("desktop-session", result.DeviceToken);
    }

    [Fact]
    public async Task UnavailableServerIsNotMisreportedAsUsedPairingCode()
    {
        var handler = new RecordingHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
        {
            Content = new StringContent("<html>Service unavailable</html>")
        }));
        var client = new HttpIdentityApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://localhost") });
        var error = await Assert.ThrowsAsync<IdentityApiException>(() => client.CompleteCodePairingAsync("code", "PC", true, CancellationToken.None));
        Assert.Equal("identity_server_unavailable", error.Code);
    }

    private sealed class RecordingHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => respond(request);
    }
}
