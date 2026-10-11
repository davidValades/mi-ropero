using System.Net.Http;
using Wardrobe.Contracts;
using Wardrobe.Web.Auth;
using Wardrobe.Web.Security;
using Wardrobe.Web.Sync;

namespace Wardrobe.Web.Tests.Fakes;

internal sealed class FakeWardrobeApiClient : IIdentityApiClient, IWardrobeApiClient, ISecurityApiClient
{
    private bool _online = true;
    private bool _acceptSignIn;
    private bool _acceptOperations;
    private bool _authenticationRequired;
    private readonly List<WebDevice> _devices = [];

    public List<string> RevokedDeviceNames { get; } = [];

    public FakeWardrobeApiClient WithSuccessfulSignIn()
    {
        _acceptSignIn = true;
        return this;
    }

    public FakeWardrobeApiClient Offline()
    {
        _online = false;
        return this;
    }

    public FakeWardrobeApiClient AcceptingOperations()
    {
        _online = true;
        _authenticationRequired = false;
        _acceptOperations = true;
        return this;
    }

    public FakeWardrobeApiClient RequireAuthentication()
    {
        _authenticationRequired = true;
        return this;
    }

    public FakeWardrobeApiClient WithDevices(params string[] names)
    {
        _devices.Clear();
        for (var index = 0; index < names.Length; index++)
        {
            _devices.Add(new WebDevice(
                Guid.Parse($"00000000-0000-0000-0000-{index + 1:000000000000}"),
                names[index],
                new DateTimeOffset(2026, 9, 21, 9, 0, 0, TimeSpan.Zero),
                null));
        }
        return this;
    }

    public Task<bool> IsReachableAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_online);
    }

    public Task<WebPasskeyCeremony> BeginAuthenticationAsync(CancellationToken cancellationToken)
    {
        EnsureOnline();
        return Task.FromResult(Ceremony("authentication"));
    }

    public Task<BrowserSession> CompleteAuthenticationAsync(string ceremonyId, PasskeyBrowserResponse response, CancellationToken cancellationToken)
    {
        EnsureOnline();
        if (!_acceptSignIn) throw new IdentityApiException("sign_in_rejected", "La passkey no está autorizada.");
        return Task.FromResult(Session());
    }

    public Task<WebPasskeyCeremony> BeginBootstrapAsync(string bootstrapToken, Guid ownerId, string deviceName, CancellationToken cancellationToken)
    {
        EnsureOnline();
        return Task.FromResult(Ceremony("bootstrap"));
    }

    public Task<BrowserSession> CompleteBootstrapAsync(string bootstrapToken, string ceremonyId, PasskeyBrowserResponse response, string deviceName, CancellationToken cancellationToken)
    {
        EnsureOnline();
        return Task.FromResult(Session(recoveryCode: "new-recovery-code"));
    }

    public Task<WebPasskeyCeremony> BeginPairingAsync(string pairingToken, CancellationToken cancellationToken)
    {
        EnsureOnline();
        return Task.FromResult(Ceremony("pairing"));
    }

    public Task<BrowserSession> CompletePairingAsync(string pairingToken, string ceremonyId, PasskeyBrowserResponse response, string deviceName, CancellationToken cancellationToken)
    {
        EnsureOnline();
        return Task.FromResult(Session());
    }

    public Task<BrowserSession> CompleteDesktopPairingAsync(string pairingToken, string ceremonyId, PasskeyBrowserResponse response, string deviceName, CancellationToken cancellationToken)
    {
        EnsureOnline();
        return Task.FromResult(Session(deviceToken: "one-time-desktop-session"));
    }

    public Task<BrowserSession> CompleteCodePairingAsync(string pairingToken, string deviceName, bool desktop, CancellationToken cancellationToken, Guid? existingDeviceId = null)
    {
        EnsureOnline();
        return Task.FromResult(Session(deviceToken: desktop ? "one-time-desktop-session" : null) with { DeviceId = existingDeviceId ?? DeviceId });
    }

    public Task<RecoveryBeginResponse> BeginRecoveryAsync(string recoveryCode, CancellationToken cancellationToken)
    {
        EnsureOnline();
        return Task.FromResult(new RecoveryBeginResponse(OwnerId, Ceremony("recovery")));
    }

    public Task<BrowserSession> CompleteRecoveryAsync(Guid ownerId, string recoveryCode, string ceremonyId, PasskeyBrowserResponse response, string deviceName, CancellationToken cancellationToken)
    {
        EnsureOnline();
        return Task.FromResult(Session(recoveryCode: "rotated-recovery-code"));
    }

    public Task<IReadOnlyList<SyncOperationReceipt>> PushAsync(SyncPushRequest request, CancellationToken cancellationToken)
    {
        EnsureSyncAvailable();
        if (!_acceptOperations)
            throw new SyncApiException("sync_rejected", "La cola no ha sido aceptada.");

        IReadOnlyList<SyncOperationReceipt> receipts = request.Operations
            .Select((operation, index) => new SyncOperationReceipt(operation.OperationId, SyncApplyStatus.Applied, index + 1, null))
            .ToArray();
        return Task.FromResult(receipts);
    }

    public Task<SyncCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken)
    {
        EnsureSyncAvailable();
        return Task.FromResult(new SyncCapabilities(1, 1) { WearLookProtocol = 1 });
    }

    public Task<SyncPullResponse> PullAsync(long afterRevision, CancellationToken cancellationToken)
    {
        EnsureSyncAvailable();
        return Task.FromResult(new SyncPullResponse(Math.Max(afterRevision, 1), []));
    }

    public Task<IReadOnlyList<WebDevice>> ListDevicesAsync(CancellationToken cancellationToken)
    {
        EnsureSyncAvailable();
        return Task.FromResult<IReadOnlyList<WebDevice>>(_devices.ToArray());
    }

    public Task RevokeDeviceAsync(Guid deviceId, CancellationToken cancellationToken)
    {
        EnsureSyncAvailable();
        var index = _devices.FindIndex(device => device.DeviceId == deviceId);
        if (index < 0)
            throw new SecurityApiException("device_not_found", "El dispositivo no está registrado.");

        var device = _devices[index];
        RevokedDeviceNames.Add(device.Name);
        _devices[index] = device with { RevokedAtUtc = new DateTimeOffset(2026, 9, 21, 10, 0, 0, TimeSpan.Zero) };
        return Task.CompletedTask;
    }

    public Task<WebPairingTicket> CreatePairingAsync(string deviceName, CancellationToken cancellationToken)
    {
        EnsureSyncAvailable();
        return Task.FromResult(new WebPairingTicket(
            "opaque-pairing-token-for-new-device",
            new DateTimeOffset(2026, 9, 21, 10, 10, 0, TimeSpan.Zero)));
    }

    private static readonly Guid OwnerId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid DeviceId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

    private static WebPasskeyCeremony Ceremony(string name) => new($"{name}-ceremony", "{\"challenge\":\"temporary-challenge\"}");

    private static BrowserSession Session(string? recoveryCode = null, string? deviceToken = null) => new(OwnerId, DeviceId, new DateTimeOffset(2026, 10, 21, 10, 0, 0, TimeSpan.Zero), recoveryCode, deviceToken);

    private void EnsureOnline()
    {
        if (!_online) throw new HttpRequestException("Sin conexión.");
    }

    private void EnsureSyncAvailable()
    {
        EnsureOnline();
        if (_authenticationRequired)
            throw new SyncApiException("device_session_required", "Debes iniciar sesión en un dispositivo autorizado.");
    }
}
