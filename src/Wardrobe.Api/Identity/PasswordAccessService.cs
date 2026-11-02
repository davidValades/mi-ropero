using System.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wardrobe.Api.Application;
using Wardrobe.Api.Endpoints;
using Wardrobe.Api.Storage;

namespace Wardrobe.Api.Identity;

public sealed record PasswordAccessResult(int StatusCode, string? Code = null, string? Message = null,
    int? RetryAfterSeconds = null, Guid? OwnerId = null, Guid? DeviceId = null, IssuedDeviceSession? Session = null);

public sealed class PasswordAccessService(WardrobeDbContext db, RecoveryCodeHasher hasher,
    IClock clock, IDeviceSessionIssuer sessions)
{
    public async Task<PasswordAccessResult> SignInAsync(string? password, string? deviceName,
        Guid? existingDeviceId, CancellationToken ct)
    {
        if (password is null || password.Length is < 1 or > 128 ||
            string.IsNullOrWhiteSpace(deviceName) || deviceName.Trim().Length > 80)
            return new(400, "invalid_request", "Introduce la contraseña para entrar.");

        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                var access = await db.PasswordAccess.SingleOrDefaultAsync(value => value.Id == 1, ct);
                var owners = await db.Owners.Take(2).ToListAsync(ct);
                if (access is null || string.IsNullOrWhiteSpace(access.PasswordHash) || owners.Count != 1)
                    return new(503, "password_unavailable", "La entrada con contraseña aún no está activada.");

                var now = clock.UtcNow;
                if (access.LockedUntilUtc is { } until && until > now)
                    return Locked(until - now);

                if (access.LockedUntilUtc is not null)
                {
                    access.FailedAttempts = 0;
                    access.LockedUntilUtc = null;
                }

                access.Version = checked(access.Version + 1);
                if (!hasher.Verify(password, access.PasswordHash))
                {
                    access.FailedAttempts++;
                    if (access.FailedAttempts >= 5)
                        access.LockedUntilUtc = now.AddMinutes(15);
                    await db.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);
                    return access.LockedUntilUtc is not null
                        ? Locked(TimeSpan.FromMinutes(15))
                        : new(401, "password_incorrect", "La contraseña no es correcta.");
                }

                var ownerId = owners[0].Id;
                var device = existingDeviceId is { } id
                    ? await db.Devices.SingleOrDefaultAsync(value => value.Id == id && value.OwnerId == ownerId && value.RevokedAtUtc == null, ct)
                    : null;
                if (device is null)
                {
                    device = new DeviceEntity
                    {
                        Id = Guid.NewGuid(), OwnerId = ownerId,
                        Name = deviceName.Trim(), CreatedAtUtc = now
                    };
                    db.Devices.Add(device);
                }

                access.FailedAttempts = 0;
                access.LockedUntilUtc = null;
                await db.SaveChangesAsync(ct);
                var session = await sessions.CreateAsync(ownerId, device.Id, ct);
                await transaction.CommitAsync(ct);
                return new(200, OwnerId: ownerId, DeviceId: device.Id, Session: session);
            }
            catch (Exception error) when (IsContention(error))
            {
                db.ChangeTracker.Clear();
                if (attempt == 2)
                    return new(503, "password_busy", "No se pudo completar la entrada. Vuelve a intentarlo en unos segundos.", 1);
            }
        }
        throw new InvalidOperationException("No se pudo completar la entrada.");
    }

    private static PasswordAccessResult Locked(TimeSpan remaining) => new(429, "password_locked",
        "Demasiados intentos. Espera quince minutos antes de volver a entrar.",
        Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds)));

    private static bool IsContention(Exception error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            if (current is DbUpdateConcurrencyException ||
                current is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected } ||
                current is SqliteException { SqliteErrorCode: 5 or 6 })
                return true;
        }
        return false;
    }
}
