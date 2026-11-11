using Wardrobe.Web.Offline;

namespace Wardrobe.Web.Auth;

public enum AuthenticationAvailability
{
    Authenticated,
    ConnectionRequired,
    SignInRequired
}

public sealed class WebAuthenticationState(
    IIdentityApiClient api,
    IPasskeyBrowser passkeys,
    ILocalWardrobeStore local,
    Wardrobe.Web.State.CatalogCoverSession? covers = null,
    Wardrobe.Web.Today.TodayWeatherState? today = null,
    Wardrobe.Web.Today.WardrobeGapState? gaps = null,
    Wardrobe.Web.Today.TodayOutfitService? ideas = null,
    Wardrobe.Web.Discover.DiscoverDeckCache? discover = null)
{
    public async Task<AuthenticationAvailability> GetAvailabilityAsync(CancellationToken cancellationToken)
    {
        return await GetAvailabilityAsync(await local.ReadAsync(cancellationToken), cancellationToken);
    }

    internal async Task<AuthenticationAvailability> GetAvailabilityAsync(LocalWardrobeState state, CancellationToken cancellationToken)
    {
        if (state.IsOfflineEligible)
            return AuthenticationAvailability.Authenticated;

        return await api.IsReachableAsync(cancellationToken)
            ? AuthenticationAvailability.SignInRequired
            : AuthenticationAvailability.ConnectionRequired;
    }

    public async Task<BrowserSession> SignInWithPasswordAsync(string password, CancellationToken cancellationToken)
    {
        var current = await local.ReadAsync(cancellationToken);
        var session = await api.SignInWithPasswordAsync(password, "Este navegador", current.DeviceId, cancellationToken);
        await RememberTrustedDeviceAsync(session, cancellationToken);
        return session;
    }

    public async Task<BrowserSession> SignInAsync(CancellationToken cancellationToken)
    {
        var ceremony = await api.BeginAuthenticationAsync(cancellationToken);
        var response = await passkeys.GetAsync(ceremony.PublicKeyOptionsJson, cancellationToken);
        var session = await api.CompleteAuthenticationAsync(ceremony.CeremonyId, response, cancellationToken);
        await RememberTrustedDeviceAsync(session, cancellationToken);
        return session;
    }

    public async Task<BrowserSession> SignInForDesktopPairingAsync(CancellationToken cancellationToken)
    {
        var ceremony = await api.BeginAuthenticationAsync(cancellationToken);
        var response = await passkeys.GetAsync(ceremony.PublicKeyOptionsJson, cancellationToken);
        return await api.CompleteAuthenticationAsync(ceremony.CeremonyId, response, cancellationToken);
    }

    public async Task<BrowserSession> BootstrapAsync(string bootstrapToken, string deviceName, CancellationToken cancellationToken)
    {
        var ownerId = Guid.NewGuid();
        var ceremony = await api.BeginBootstrapAsync(bootstrapToken, ownerId, deviceName, cancellationToken);
        var response = await passkeys.CreateAsync(ceremony.PublicKeyOptionsJson, cancellationToken);
        var session = await api.CompleteBootstrapAsync(bootstrapToken, ceremony.CeremonyId, response, deviceName, cancellationToken);
        await RememberTrustedDeviceAsync(session, cancellationToken);
        return session;
    }

    public async Task<BrowserSession> PairDeviceAsync(string pairingToken, string deviceName, CancellationToken cancellationToken, bool registerNewDevice = false)
    {
        var current = await local.ReadAsync(cancellationToken);
        var session = await api.CompleteCodePairingAsync(pairingToken, deviceName, desktop: false, cancellationToken, registerNewDevice ? null : current.DeviceId);
        await RememberTrustedDeviceAsync(session, cancellationToken);
        return session;
    }

    public async Task<BrowserSession> RecoverAsync(string recoveryCode, string deviceName, CancellationToken cancellationToken)
    {
        var recovery = await api.BeginRecoveryAsync(recoveryCode, cancellationToken);
        var response = await passkeys.CreateAsync(recovery.Ceremony.PublicKeyOptionsJson, cancellationToken);
        var session = await api.CompleteRecoveryAsync(recovery.OwnerId, recoveryCode, recovery.Ceremony.CeremonyId, response, deviceName, cancellationToken);
        await RememberTrustedDeviceAsync(session, cancellationToken);
        return session;
    }

    public async Task SignOutAsync(CancellationToken cancellationToken)
    {
        try { await local.ClearForSignOutAsync(cancellationToken); covers?.Clear(); }
        finally { today?.ResetForSignOut(); gaps?.Reset(); ideas?.ResetForSignOut(); discover?.Clear(); }
    }

    private async Task RememberTrustedDeviceAsync(BrowserSession session, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var current = await local.ReadAsync(cancellationToken);
            var next = current with
            {
                DeviceId = session.DeviceId,
                IsOfflineEligible = true,
                // Preserve concurrent outfits and idempotency keys when renewing a device.
                Outbox = current.Outbox.Select(operation => operation with { DeviceId = session.DeviceId }).ToArray()
            };
            if (await local.TrySaveSnapshotAsync(current, next, cancellationToken)) return;
        }
        throw new LocalStoreContentionException();
    }
}
