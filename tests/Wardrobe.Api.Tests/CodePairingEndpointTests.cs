using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wardrobe.Api.Storage;
using Wardrobe.Api.Endpoints;
using Wardrobe.Api.Identity;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class CodePairingEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>, IAsyncLifetime
{
    private readonly Guid _owner = Guid.NewGuid();
    private readonly Guid _phone = Guid.NewGuid();

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        await factory.SeedDeviceSessionAsync(_owner, _phone, "phone-session");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private HttpClient PhoneClient()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "phone-session");
        return client;
    }

    private async Task<string> CreateCodeAsync()
    {
        using var phone = PhoneClient();
        var response = await phone.PostAsJsonAsync("/api/devices/pairings", new { deviceName = "Mi ordenador" });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PairingTicket>())!.Token;
    }

    [Fact]
    public async Task CodeAuthorizesDesktopOnceAndRevocationBlocksItsSession()
    {
        var code = await CreateCodeAsync();
        using var desktop = factory.CreateClient();
        var request = new { pairingToken = code, deviceName = "Mi PC", client = "desktop" };
        var response = await desktop.PostAsJsonAsync("/api/devices/pairings/code/complete", request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var session = (await response.Content.ReadFromJsonAsync<SessionResponse>())!;
        Assert.Equal(_owner, session.OwnerId);
        Assert.NotEqual(_phone, session.DeviceId);
        Assert.False(string.IsNullOrWhiteSpace(session.DeviceToken));
        Assert.False(response.Headers.Contains("Set-Cookie"));

        var replay = await desktop.PostAsJsonAsync("/api/devices/pairings/code/complete", request);
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
        Assert.Equal("pairing_code_invalid", (await replay.Content.ReadFromJsonAsync<ApiError>())!.Code);

        desktop.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.DeviceToken);
        Assert.Equal(HttpStatusCode.OK, (await desktop.GetAsync("/api/sync/pull?after=0")).StatusCode);
        using var phone = PhoneClient();
        Assert.Equal(HttpStatusCode.NoContent, (await phone.DeleteAsync("/api/devices/" + session.DeviceId)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await desktop.GetAsync("/api/sync/pull?after=0")).StatusCode);
    }

    [Fact]
    public async Task BrowserPairingSetsPrivateCookieWithoutExposingSessionToken()
    {
        var code = await CreateCodeAsync();
        using var browser = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        var response = await browser.PostAsJsonAsync("/api/devices/pairings/code/complete", new { pairingToken = code, deviceName = "Navegador" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null((await response.Content.ReadFromJsonAsync<SessionResponse>())!.DeviceToken);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/sync/pull?after=0")).StatusCode);
    }

    [Fact]
    public async Task InvalidClientDoesNotConsumeCode()
    {
        var code = await CreateCodeAsync();
        using var client = factory.CreateClient();
        var invalid = await client.PostAsJsonAsync("/api/devices/pairings/code/complete", new { pairingToken = code, deviceName = "PC", client = "unknown" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var valid = await client.PostAsJsonAsync("/api/devices/pairings/code/complete", new { pairingToken = code, deviceName = "PC", client = "desktop" });
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
    }

    [Fact]
    public async Task FailedSessionIssuanceRollsBackDeviceAndCodeRedemption()
    {
        var code = await CreateCodeAsync();
        using var failingFactory = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Scoped<IDeviceSessionIssuer, FailingSessionIssuer>())));
        using var failingClient = failingFactory.CreateClient();
        var request = new { pairingToken = code, deviceName = "PC", client = "desktop" };
        Assert.Equal(HttpStatusCode.InternalServerError, (await failingClient.PostAsJsonAsync("/api/devices/pairings/code/complete", request)).StatusCode);
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/devices/pairings/code/complete", request)).StatusCode);
    }

    [Fact]
    public async Task BrowserCanRenewItsOwnDeviceButCannotRenewAnotherOwnersDevice()
    {
        var otherDevice = Guid.NewGuid();
        await factory.SeedDeviceSessionAsync(Guid.NewGuid(), otherDevice, "other-session", singletonKey: 2);
        var code = await CreateCodeAsync();
        using var client = factory.CreateClient();
        var wrongOwner = await client.PostAsJsonAsync("/api/devices/pairings/code/complete", new { pairingToken = code, deviceName = "PC", existingDeviceId = otherDevice });
        Assert.Equal(HttpStatusCode.Unauthorized, wrongOwner.StatusCode);
        var valid = await client.PostAsJsonAsync("/api/devices/pairings/code/complete", new { pairingToken = code, deviceName = "PC", existingDeviceId = _phone });
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        Assert.Equal(_phone, (await valid.Content.ReadFromJsonAsync<SessionResponse>())!.DeviceId);
    }

    [Fact]
    public async Task FreshMobileCodeCanReplaceRevokedBrowserWithoutReactivatingRevokedDevice()
    {
        var code = await CreateCodeAsync();
        using var client = factory.CreateClient();
        var first = await client.PostAsJsonAsync("/api/devices/pairings/code/complete", new { pairingToken = code, deviceName = "PC", client = "desktop" });
        var oldDevice = (await first.Content.ReadFromJsonAsync<SessionResponse>())!.DeviceId;
        using var phone = PhoneClient();
        Assert.Equal(HttpStatusCode.NoContent, (await phone.DeleteAsync("/api/devices/" + oldDevice)).StatusCode);
        var fresh = await CreateCodeAsync();
        var renewal = await client.PostAsJsonAsync("/api/devices/pairings/code/complete", new { pairingToken = fresh, deviceName = "PC", existingDeviceId = oldDevice });
        Assert.Equal(HttpStatusCode.Unauthorized, renewal.StatusCode);
        var replacement = await client.PostAsJsonAsync("/api/devices/pairings/code/complete", new { pairingToken = fresh, deviceName = "PC", client = "desktop" });
        Assert.Equal(HttpStatusCode.OK, replacement.StatusCode);
        Assert.NotEqual(oldDevice, (await replacement.Content.ReadFromJsonAsync<SessionResponse>())!.DeviceId);
        using var scope = factory.Services.CreateScope();
        Assert.NotNull((await scope.ServiceProvider.GetRequiredService<WardrobeDbContext>().Devices.SingleAsync(d => d.Id == oldDevice)).RevokedAtUtc);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SerializationConflictRetriesWholeTransactionWithoutLeavingOrphanDevices(bool wrapped)
    {
        var code = await CreateCodeAsync();
        using var retryFactory = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Scoped<IDeviceSessionIssuer>(sp => new SerializationSessionIssuer(sp.GetRequiredService<DeviceSessionService>(), wrapped)))));
        using var client = retryFactory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/devices/pairings/code/complete", new { pairingToken = code, deviceName = "PC", client = "desktop" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var session = (await response.Content.ReadFromJsonAsync<SessionResponse>())!;
        using var scope = retryFactory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WardrobeDbContext>();
        Assert.Equal(2, await db.Devices.CountAsync());
        Assert.Equal(2, await db.Sessions.CountAsync());
        Assert.Equal(session.DeviceId, (await db.Pairings.SingleAsync()).RedeemedByDeviceId);
    }

    private sealed class SerializationSessionIssuer(DeviceSessionService inner, bool wrapped) : IDeviceSessionIssuer
    {
        private bool _failed;
        public Task<IssuedDeviceSession> CreateAsync(Guid ownerId, Guid deviceId, CancellationToken cancellationToken)
        {
            if (!_failed)
            {
                _failed = true;
                var conflict = new PostgresException("Simulated serialization conflict", "ERROR", "ERROR", PostgresErrorCodes.SerializationFailure);
                throw wrapped ? new DbUpdateException("Session write conflict", conflict) : conflict;
            }
            return inner.CreateAsync(ownerId, deviceId, cancellationToken);
        }
    }

    private sealed class FailingSessionIssuer : IDeviceSessionIssuer
    {
        public Task<IssuedDeviceSession> CreateAsync(Guid ownerId, Guid deviceId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Simulated session storage failure.");
    }

    [Fact]
    public async Task RevokedCreatorCannotAuthorizeAnotherDeviceWithPendingCode()
    {
        var code = await CreateCodeAsync();
        using var phone = PhoneClient();
        Assert.Equal(HttpStatusCode.NoContent, (await phone.DeleteAsync("/api/devices/" + _phone)).StatusCode);
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/devices/pairings/code/complete", new { pairingToken = code, deviceName = "PC", client = "desktop" });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
