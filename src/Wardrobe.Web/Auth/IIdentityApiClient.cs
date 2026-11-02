namespace Wardrobe.Web.Auth;

public interface IIdentityApiClient
{
    Task<bool> IsReachableAsync(CancellationToken cancellationToken);
    Task<BrowserSession> SignInWithPasswordAsync(string password, string deviceName, Guid? existingDeviceId, CancellationToken cancellationToken) =>
        throw new NotSupportedException("La entrada con contraseña no está disponible.");
    Task<WebPasskeyCeremony> BeginAuthenticationAsync(CancellationToken cancellationToken);
    Task<BrowserSession> CompleteAuthenticationAsync(string ceremonyId, PasskeyBrowserResponse response, CancellationToken cancellationToken);
    Task<WebPasskeyCeremony> BeginBootstrapAsync(string bootstrapToken, Guid ownerId, string deviceName, CancellationToken cancellationToken);
    Task<BrowserSession> CompleteBootstrapAsync(string bootstrapToken, string ceremonyId, PasskeyBrowserResponse response, string deviceName, CancellationToken cancellationToken);
    Task<WebPasskeyCeremony> BeginPairingAsync(string pairingToken, CancellationToken cancellationToken);
    Task<BrowserSession> CompletePairingAsync(string pairingToken, string ceremonyId, PasskeyBrowserResponse response, string deviceName, CancellationToken cancellationToken);
    Task<BrowserSession> CompleteDesktopPairingAsync(string pairingToken, string ceremonyId, PasskeyBrowserResponse response, string deviceName, CancellationToken cancellationToken);
    Task<BrowserSession> CompleteCodePairingAsync(string pairingToken, string deviceName, bool desktop, CancellationToken cancellationToken, Guid? existingDeviceId = null);
    Task<RecoveryBeginResponse> BeginRecoveryAsync(string recoveryCode, CancellationToken cancellationToken);
    Task<BrowserSession> CompleteRecoveryAsync(Guid ownerId, string recoveryCode, string ceremonyId, PasskeyBrowserResponse response, string deviceName, CancellationToken cancellationToken);
}

public sealed record WebPasskeyCeremony(string CeremonyId, string PublicKeyOptionsJson);

public sealed record RecoveryBeginResponse(Guid OwnerId, WebPasskeyCeremony Ceremony);

public sealed record BrowserSession(Guid OwnerId, Guid DeviceId, DateTimeOffset ExpiresAtUtc, string? RecoveryCode, string? DeviceToken = null);

public sealed class IdentityApiException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
