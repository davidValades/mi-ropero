using Wardrobe.Web.Auth;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class WebAuthenticationStateTests
{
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
