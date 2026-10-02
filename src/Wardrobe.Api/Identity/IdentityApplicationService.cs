using System.Data;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Wardrobe.Api.Application;
using Wardrobe.Api.Storage;

namespace Wardrobe.Api.Identity;

public sealed class IdentityApplicationService(
    WardrobeDbContext db,
    IPasskeyRelyingParty passkeys,
    IClock clock,
    RecoveryCodeHasher recoveryCodeHasher,
    ITokenGenerator tokenGenerator,
    string bootstrapTokenHash)
{
    private const int PairingLifetimeMinutes = 10;

    public async Task<PasskeyCeremony> BeginBootstrapAsync(
        string bootstrapToken,
        Guid ownerId,
        string deviceName,
        CancellationToken cancellationToken)
    {
        await EnsureBootstrapAllowedAsync(bootstrapToken, cancellationToken);
        return await passkeys.BeginRegistrationAsync(ValidateOwnerId(ownerId), NormalizeDeviceName(deviceName), cancellationToken);
    }

    public async Task<DeviceRegistrationResult> CompleteBootstrapAsync(
        string bootstrapToken,
        PasskeyRegistrationResponse response,
        string deviceName,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        await EnsureBootstrapAllowedAsync(bootstrapToken, cancellationToken);

        var passkey = await passkeys.CompleteRegistrationAsync(response, cancellationToken);
        var ownerId = ValidateOwnerId(passkey.OwnerId);
        var registered = await RegisterDeviceAsync(ownerId, passkey, deviceName, cancellationToken, createOwner: true);
        var recoveryCode = CreateRecoveryCode(ownerId);

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new DeviceRegistrationResult(ownerId, registered.Id, recoveryCode);
    }

    public async Task<PairingTicket> CreatePairingAsync(Guid deviceId, string deviceName, CancellationToken cancellationToken)
    {
        var device = await db.Devices.SingleOrDefaultAsync(candidate => candidate.Id == deviceId, cancellationToken);
        if (device is null || device.RevokedAtUtc is not null)
            throw Unauthorized();

        var token = tokenGenerator.Create();
        if (string.IsNullOrWhiteSpace(token))
            throw new InvalidOperationException("No se pudo generar el token de emparejamiento.");

        var expiresAtUtc = clock.UtcNow.AddMinutes(PairingLifetimeMinutes);
        db.Pairings.Add(new PairingEntity
        {
            Id = Guid.NewGuid(),
            OwnerId = device.OwnerId,
            CreatedByDeviceId = device.Id,
            DeviceName = NormalizeDeviceName(deviceName),
            TokenHash = HashRandomToken(token),
            ExpiresAtUtc = expiresAtUtc
        });
        await db.SaveChangesAsync(cancellationToken);
        return new PairingTicket(token, expiresAtUtc);
    }

    public async Task<PasskeyCeremony> BeginPairingAsync(string pairingToken, CancellationToken cancellationToken)
    {
        var pairing = await FindActivePairingAsync(pairingToken, cancellationToken);
        return await passkeys.BeginRegistrationAsync(pairing.OwnerId, pairing.DeviceName, cancellationToken);
    }

    public async Task<PairedDeviceResult> CompletePairingAsync(
        string pairingToken,
        PasskeyRegistrationResponse response,
        string deviceName,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var pairing = await FindActivePairingAsync(pairingToken, cancellationToken);
        var passkey = await passkeys.CompleteRegistrationAsync(response, cancellationToken);
        EnsurePasskeyBelongsToOwner(passkey, pairing.OwnerId);

        var device = await RegisterDeviceAsync(pairing.OwnerId, passkey, deviceName, cancellationToken, createOwner: false);
        pairing.RedeemedAtUtc = clock.UtcNow;
        pairing.RedeemedByDeviceId = device.Id;

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new PairedDeviceResult(pairing.OwnerId, device.Id);
    }

    public async Task<PairedDeviceResult> CompleteCodePairingAsync(
        string pairingToken, string deviceName, CancellationToken cancellationToken, Guid? existingDeviceId = null)
    {
        var normalizedName = NormalizeDeviceName(deviceName);
        if (string.IsNullOrWhiteSpace(pairingToken) || pairingToken.Length > 256)
            throw Unauthorized();
        // The HTTP endpoint owns the transaction so issuing the session is atomic too.
        // Direct callers still get transactional ticket/device creation.
        await using var transaction = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken) : null;
        var pairing = await FindActivePairingAsync(pairingToken.Trim(), cancellationToken);
        DeviceEntity device;
        if (existingDeviceId is Guid existing)
        {
            device = await db.Devices.SingleOrDefaultAsync(d => d.Id == existing && d.OwnerId == pairing.OwnerId && d.RevokedAtUtc == null, cancellationToken)
                ?? throw Unauthorized();
            device.Name = normalizedName;
        }
        else
        {
            device = new DeviceEntity
            {
                Id = Guid.NewGuid(), OwnerId = pairing.OwnerId,
                Name = normalizedName, CreatedAtUtc = clock.UtcNow
            };
            db.Devices.Add(device);
        }
        // Conditional claim protects against concurrent redemption; the transaction also
        // keeps device creation and ticket consumption all-or-nothing.
        var claimed = await db.Pairings
            .Where(p => p.Id == pairing.Id && p.RedeemedAtUtc == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(p => p.RedeemedAtUtc, (DateTimeOffset?)clock.UtcNow)
                .SetProperty(p => p.RedeemedByDeviceId, (Guid?)device.Id), cancellationToken);
        if (claimed != 1) throw Unauthorized();
        pairing.RedeemedAtUtc = clock.UtcNow;
        pairing.RedeemedByDeviceId = device.Id;
        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        return new PairedDeviceResult(pairing.OwnerId, device.Id);
    }

    public async Task<RecoveryBeginResult> BeginRecoveryAsync(string recoveryCode, CancellationToken cancellationToken)
    {
        var recovery = await FindActiveRecoveryCodeAsync(recoveryCode, null, cancellationToken);
        var ceremony = await passkeys.BeginRegistrationAsync(recovery.OwnerId, "Dispositivo recuperado", cancellationToken);
        return new RecoveryBeginResult(recovery.OwnerId, ceremony);
    }

    public async Task<DeviceRegistrationResult> CompleteRecoveryAsync(
        Guid ownerId,
        string recoveryCode,
        PasskeyRegistrationResponse response,
        string deviceName,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var recovery = await FindActiveRecoveryCodeAsync(recoveryCode, ownerId, cancellationToken);
        var passkey = await passkeys.CompleteRegistrationAsync(response, cancellationToken);
        EnsurePasskeyBelongsToOwner(passkey, ownerId);

        var device = await RegisterDeviceAsync(ownerId, passkey, deviceName, cancellationToken, createOwner: false);
        recovery.UsedAtUtc = clock.UtcNow;
        var nextRecoveryCode = CreateRecoveryCode(ownerId);

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new DeviceRegistrationResult(ownerId, device.Id, nextRecoveryCode);
    }

    public Task<PasskeyCeremony> BeginAuthenticationAsync(CancellationToken cancellationToken) =>
        passkeys.BeginAuthenticationAsync(cancellationToken);

    public async Task<AuthenticatedDeviceResult> CompleteAuthenticationAsync(
        PasskeyAuthenticationResponse response,
        CancellationToken cancellationToken)
    {
        var assertion = await passkeys.CompleteAuthenticationAsync(response, cancellationToken);
        var credential = await db.PasskeyCredentials.SingleOrDefaultAsync(
            candidate => candidate.CredentialId == assertion.CredentialId,
            cancellationToken);

        if (credential is null || credential.OwnerId != assertion.OwnerId || assertion.SignatureCounter < credential.SignatureCounter)
            throw Unauthorized();

        var device = await db.Devices.SingleOrDefaultAsync(candidate => candidate.Id == credential.DeviceId, cancellationToken);
        if (device is null || device.OwnerId != credential.OwnerId || device.RevokedAtUtc is not null)
            throw Unauthorized();

        credential.SignatureCounter = assertion.SignatureCounter;
        credential.LastUsedAtUtc = clock.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return new AuthenticatedDeviceResult(credential.OwnerId, device.Id);
    }

    public async Task<IReadOnlyList<DeviceSummary>> ListDevicesAsync(Guid ownerId, CancellationToken cancellationToken)
    {
        if (ownerId == Guid.Empty || !await db.Owners.AnyAsync(owner => owner.Id == ownerId, cancellationToken))
            throw Unauthorized();

        var query = db.Devices
            .Where(device => device.OwnerId == ownerId)
            .Select(device => new DeviceSummary(device.Id, device.Name, device.CreatedAtUtc, device.RevokedAtUtc));
        // SQLite cannot order DateTimeOffset. Keep production PostgreSQL sorting on the server.
        if (!db.Database.IsSqlite())
            return await query.OrderByDescending(device => device.CreatedAtUtc).ToListAsync(cancellationToken);
        return (await query.ToListAsync(cancellationToken)).OrderByDescending(device => device.CreatedAtUtc).ToArray();
    }

    public async Task<bool> RevokeDeviceAsync(Guid ownerId, Guid deviceId, CancellationToken cancellationToken)
    {
        var device = await db.Devices.SingleOrDefaultAsync(
            candidate => candidate.Id == deviceId && candidate.OwnerId == ownerId && candidate.RevokedAtUtc == null,
            cancellationToken);
        if (device is null)
            return false;

        device.RevokedAtUtc = clock.UtcNow;
        var sessions = await db.Sessions
            .Where(session => session.OwnerId == ownerId && session.DeviceId == deviceId && session.RevokedAtUtc == null)
            .ToListAsync(cancellationToken);
        foreach (var session in sessions)
            session.RevokedAtUtc = clock.UtcNow;

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task EnsureBootstrapAllowedAsync(string bootstrapToken, CancellationToken cancellationToken)
    {
        if (!recoveryCodeHasher.Verify(bootstrapToken, bootstrapTokenHash))
            throw Unauthorized();

        if (await db.Owners.AnyAsync(cancellationToken))
            throw new InvalidOperationException("El propietario inicial ya está registrado.");
    }

    private async Task<PairingEntity> FindActivePairingAsync(string pairingToken, CancellationToken cancellationToken)
    {
        var tokenHash = HashRandomToken(pairingToken);
        var pairing = await db.Pairings.SingleOrDefaultAsync(candidate => candidate.TokenHash == tokenHash, cancellationToken);
        if (pairing is null || pairing.RedeemedAtUtc is not null || pairing.ExpiresAtUtc <= clock.UtcNow)
            throw Unauthorized();

        var creatorIsStillAuthorized = await db.Devices.AnyAsync(
            device => device.Id == pairing.CreatedByDeviceId && device.OwnerId == pairing.OwnerId && device.RevokedAtUtc == null,
            cancellationToken);
        if (!creatorIsStillAuthorized)
            throw Unauthorized();

        return pairing;
    }

    private async Task<RecoveryCodeEntity> FindActiveRecoveryCodeAsync(
        string recoveryCode,
        Guid? expectedOwnerId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(recoveryCode))
            throw Unauthorized();

        var candidates = await db.RecoveryCodes
            .Where(candidate => candidate.UsedAtUtc == null && (!expectedOwnerId.HasValue || candidate.OwnerId == expectedOwnerId.Value))
            .ToListAsync(cancellationToken);
        var recovery = candidates.SingleOrDefault(candidate => recoveryCodeHasher.Verify(recoveryCode, candidate.CodeHash));
        if (recovery is null)
            throw Unauthorized();

        return recovery;
    }

    private async Task<DeviceEntity> RegisterDeviceAsync(
        Guid ownerId,
        VerifiedPasskey passkey,
        string deviceName,
        CancellationToken cancellationToken,
        bool createOwner)
    {
        EnsurePasskeyBelongsToOwner(passkey, ownerId);
        if (await db.PasskeyCredentials.AnyAsync(candidate => candidate.CredentialId == passkey.CredentialId, cancellationToken))
            throw Unauthorized();

        if (createOwner)
        {
            db.Owners.Add(new OwnerEntity
            {
                Id = ownerId,
                CreatedAtUtc = clock.UtcNow
            });
        }
        else if (!await db.Owners.AnyAsync(owner => owner.Id == ownerId, cancellationToken))
        {
            throw Unauthorized();
        }

        var device = new DeviceEntity
        {
            Id = Guid.NewGuid(),
            OwnerId = ownerId,
            Name = NormalizeDeviceName(deviceName),
            CreatedAtUtc = clock.UtcNow
        };
        db.Devices.Add(device);
        db.PasskeyCredentials.Add(new PasskeyCredentialEntity
        {
            CredentialId = passkey.CredentialId,
            OwnerId = ownerId,
            DeviceId = device.Id,
            PublicKey = passkey.PublicKey,
            SignatureCounter = passkey.SignatureCounter,
            CreatedAtUtc = clock.UtcNow
        });
        return device;
    }

    private string CreateRecoveryCode(Guid ownerId)
    {
        var recoveryCode = tokenGenerator.Create();
        if (string.IsNullOrWhiteSpace(recoveryCode))
            throw new InvalidOperationException("No se pudo generar el código de recuperación.");

        db.RecoveryCodes.Add(new RecoveryCodeEntity
        {
            Id = Guid.NewGuid(),
            OwnerId = ownerId,
            CodeHash = recoveryCodeHasher.Hash(recoveryCode),
            CreatedAtUtc = clock.UtcNow
        });
        return recoveryCode;
    }

    private static Guid ValidateOwnerId(Guid ownerId)
    {
        if (ownerId == Guid.Empty)
            throw new ArgumentException("El propietario no es válido.", nameof(ownerId));

        return ownerId;
    }

    private static void EnsurePasskeyBelongsToOwner(VerifiedPasskey passkey, Guid ownerId)
    {
        if (passkey.OwnerId != ownerId || string.IsNullOrWhiteSpace(passkey.CredentialId) || passkey.PublicKey.Length == 0)
            throw Unauthorized();
    }

    private static string NormalizeDeviceName(string deviceName)
    {
        var normalized = deviceName?.Trim();
        if (string.IsNullOrWhiteSpace(normalized) || normalized.Length > 80)
            throw new ArgumentException("El nombre de dispositivo no es válido.", nameof(deviceName));

        return normalized;
    }

    private static string HashRandomToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw Unauthorized();

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static UnauthorizedAccessException Unauthorized() =>
        new("La solicitud de seguridad no es válida.");
}

public sealed record DeviceRegistrationResult(Guid OwnerId, Guid DeviceId, string RecoveryCode);

public sealed record PairingTicket(string Token, DateTimeOffset ExpiresAtUtc);

public sealed record PairedDeviceResult(Guid OwnerId, Guid DeviceId);

public sealed record AuthenticatedDeviceResult(Guid OwnerId, Guid DeviceId);

public sealed record DeviceSummary(Guid DeviceId, string Name, DateTimeOffset CreatedAtUtc, DateTimeOffset? RevokedAtUtc);
