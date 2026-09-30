using Wardrobe.Web.Security;

namespace Wardrobe.Web.State;

public sealed record PairingQr(string Token, DateTimeOffset ExpiresAtUtc, TimeSpan ValidFor);

public sealed class PwaSecurityState(ISecurityApiClient api, TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public IReadOnlyList<WebDevice> Devices { get; private set; } = [];
    public PairingQr? PairingQr { get; private set; }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        Devices = await api.ListDevicesAsync(cancellationToken);
    }

    public async Task RevokeAsync(Guid deviceId, CancellationToken cancellationToken)
    {
        if (!Devices.Any(device => device.DeviceId == deviceId && device.RevokedAtUtc is null))
            throw new ArgumentException("El dispositivo seleccionado ya no está disponible.", nameof(deviceId));

        await api.RevokeDeviceAsync(deviceId, cancellationToken);
        await LoadAsync(cancellationToken);
    }

    public async Task CreatePairingQrAsync(string deviceName, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(deviceName))
            throw new ArgumentException("El nombre del nuevo dispositivo es obligatorio.", nameof(deviceName));

        var ticket = await api.CreatePairingAsync(deviceName.Trim(), cancellationToken);
        var validFor = ticket.ExpiresAtUtc - _timeProvider.GetUtcNow();
        if (validFor <= TimeSpan.Zero)
            throw new SecurityApiException("pairing_expired", "El código de emparejamiento ha caducado.");

        PairingQr = new PairingQr(ticket.Token, ticket.ExpiresAtUtc, validFor);
    }

    public void ClearPairingQr() => PairingQr = null;
}
