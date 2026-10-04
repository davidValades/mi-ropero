using Wardrobe.Web.Auth;
using Wardrobe.Web.Offline;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class WebAuthenticationStateTests
{
    [Fact]
    public async Task SignOutClearsPrivateCoverSession()
    {
        var covers = new Wardrobe.Web.State.CatalogCoverSession { Loaded = true };
        covers.Rotation.Select(Wardrobe.Web.State.WardrobeFamily.Tops, ["A", "B"], new DateOnly(2026, 10, 4), false);
        var state = new WebAuthenticationState(new FakeWardrobeApiClient(), new FakePasskeyBrowser(), new FakeLocalWardrobeStore(), covers);
        await state.SignOutAsync(CancellationToken.None);
        Assert.False(covers.Loaded);
        Assert.Empty(covers.Rotation.Entries);
    }

    [Fact]
    public async Task SuccessfulPasskeySignInStoresOfflineEligibilityButNotCeremonyJson()
    {
        var store = new FakeLocalWardrobeStore();
        var state = new WebAuthenticationState(
            new FakeWardrobeApiClient().WithSuccessfulSignIn(),
            new FakePasskeyBrowser(),
            store);

        await state.SignInAsync(CancellationToken.None);

        var local = await store.ReadAsync(CancellationToken.None);
        Assert.True(local.IsOfflineEligible);
        Assert.DoesNotContain("challenge", store.RawJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PairingCodeConnectsBrowserWithoutInvokingPasskeysAndRemembersDevice()
    {
        var store = new FakeLocalWardrobeStore();
        var api = new HttpIdentityApiClient(new HttpClient(new CodeOnlyHandler()) { BaseAddress = new Uri("https://localhost") });
        var state = new WebAuthenticationState(api, new NoPasskeysBrowser(), store);
        var session = await state.PairDeviceAsync("temporary-code", "Mi PC", CancellationToken.None);
        var local = await store.ReadAsync(CancellationToken.None);
        Assert.True(local.IsOfflineEligible);
        Assert.Equal(session.DeviceId, local.DeviceId);
        Assert.DoesNotContain("temporary-code", store.RawJson);
        Assert.DoesNotContain("deviceToken", store.RawJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ReconnectingBrowserPreservesDeviceIdentityAndPendingOutfits()
    {
        var operation = WebFixtures.SavedOutfitOperation();
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(LocalWardrobeState.Empty with { DeviceId = operation.DeviceId, Outbox = [operation] }, CancellationToken.None);
        var api = new HttpIdentityApiClient(new HttpClient(new RenewingCodeHandler(operation.DeviceId)) { BaseAddress = new Uri("https://localhost") });
        var state = new WebAuthenticationState(api, new NoPasskeysBrowser(), store);
        await state.PairDeviceAsync("temporary-code", "PC", CancellationToken.None);
        var local = await store.ReadAsync(CancellationToken.None);
        Assert.Equal(operation.DeviceId, local.DeviceId);
        Assert.Equal(operation, Assert.Single(local.Outbox));
    }

    [Fact]
    public async Task NewDeviceSignInKeepsPendingOutfitsAndTheirIdempotencyKeys()
    {
        var operation = WebFixtures.SavedOutfitOperation();
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(LocalWardrobeState.Empty with { DeviceId = operation.DeviceId, Outbox = [operation] }, CancellationToken.None);
        var state = new WebAuthenticationState(new FakeWardrobeApiClient().WithSuccessfulSignIn(), new FakePasskeyBrowser(), store);
        var session = await state.SignInAsync(CancellationToken.None);
        var pending = Assert.Single((await store.ReadAsync(CancellationToken.None)).Outbox);
        Assert.Equal(session.DeviceId, pending.DeviceId);
        Assert.Equal(operation.OperationId, pending.OperationId);
        Assert.Equal(operation.PayloadJson, pending.PayloadJson);
    }

    [Fact]
    public async Task ExplicitNewPairingDoesNotAttemptToRenewRevokedIdentity()
    {
        var operation = WebFixtures.SavedOutfitOperation();
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(LocalWardrobeState.Empty with { DeviceId = operation.DeviceId, Outbox = [operation] }, CancellationToken.None);
        var api = new HttpIdentityApiClient(new HttpClient(new CodeOnlyHandler()) { BaseAddress = new Uri("https://localhost") });
        var state = new WebAuthenticationState(api, new NoPasskeysBrowser(), store);
        var session = await state.PairDeviceAsync("temporary-code", "Mi PC", CancellationToken.None, registerNewDevice: true);
        Assert.NotEqual(operation.DeviceId, session.DeviceId);
        var pending = Assert.Single((await store.ReadAsync(CancellationToken.None)).Outbox);
        Assert.Equal(session.DeviceId, pending.DeviceId);
        Assert.Equal(operation.OperationId, pending.OperationId);
        Assert.Equal(operation.PayloadJson, pending.PayloadJson);
    }

    private sealed class RenewingCodeHandler(Guid deviceId) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var body = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            Assert.Equal(deviceId, body.RootElement.GetProperty("existingDeviceId").GetGuid());
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = System.Net.Http.Json.JsonContent.Create(new BrowserSession(Guid.NewGuid(), deviceId, DateTimeOffset.UtcNow.AddDays(30), null))
            };
        }
    }

    private sealed class NoPasskeysBrowser : IPasskeyBrowser
    {
        public Task<PasskeyBrowserResponse> CreateAsync(string options, CancellationToken cancellationToken) => throw new InvalidOperationException("Code pairing must not register a passkey.");
        public Task<PasskeyBrowserResponse> GetAsync(string options, CancellationToken cancellationToken) => throw new InvalidOperationException("Code pairing must not request a passkey.");
    }

    private sealed class CodeOnlyHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("/api/devices/pairings/code/complete", request.RequestUri!.AbsolutePath);
            using var body = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            Assert.Equal("temporary-code", body.RootElement.GetProperty("pairingToken").GetString());
            Assert.Equal("Mi PC", body.RootElement.GetProperty("deviceName").GetString());
            Assert.Equal(System.Text.Json.JsonValueKind.Null, body.RootElement.GetProperty("client").ValueKind);
            return new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = System.Net.Http.Json.JsonContent.Create(new BrowserSession(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow.AddDays(30), null))
            };
        }
    }

    [Fact]
    public async Task OfflineFirstRunCannotClaimAuthenticatedCatalogAccess()
    {
        var store = new FakeLocalWardrobeStore();
        var state = new WebAuthenticationState(
            new FakeWardrobeApiClient().Offline(),
            new FakePasskeyBrowser(),
            store);

        Assert.Equal(AuthenticationAvailability.ConnectionRequired, await state.GetAvailabilityAsync(CancellationToken.None));
    }

    [Fact]
    public async Task DesktopPairingSignInDoesNotCreateAnOfflineWardrobeCopyInTheBrowser()
    {
        var store = new FakeLocalWardrobeStore();
        var state = new WebAuthenticationState(
            new FakeWardrobeApiClient().WithSuccessfulSignIn(),
            new FakePasskeyBrowser(),
            store);

        await state.SignInForDesktopPairingAsync(CancellationToken.None);

        var local = await store.ReadAsync(CancellationToken.None);
        Assert.False(local.IsOfflineEligible);
        Assert.Null(local.DeviceId);
    }

}
