namespace Wardrobe.Web.Security;

public interface ISecurityApiClient
{
    Task<IReadOnlyList<WebDevice>> ListDevicesAsync(CancellationToken cancellationToken);
    Task RevokeDeviceAsync(Guid deviceId, CancellationToken cancellationToken);
    Task<WebPairingTicket> CreatePairingAsync(string deviceName, CancellationToken cancellationToken);
}

public sealed record WebDevice(Guid DeviceId, string Name, DateTimeOffset CreatedAtUtc, DateTimeOffset? RevokedAtUtc);
public sealed record WebPairingTicket(string Token, DateTimeOffset ExpiresAtUtc);

public sealed class SecurityApiException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
