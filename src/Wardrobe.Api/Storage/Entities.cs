using Wardrobe.Contracts;

namespace Wardrobe.Api.Storage;

public sealed class OwnerEntity
{
    public Guid Id { get; set; }
    public int SingletonKey { get; set; } = 1;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public ICollection<DeviceEntity> Devices { get; } = new List<DeviceEntity>();
}

public sealed class DeviceEntity
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
    public OwnerEntity? Owner { get; set; }
}

public sealed class PasskeyCredentialEntity
{
    public string CredentialId { get; set; } = string.Empty;
    public Guid OwnerId { get; set; }
    public Guid DeviceId { get; set; }
    public byte[] PublicKey { get; set; } = [];
    public uint SignatureCounter { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? LastUsedAtUtc { get; set; }
}

public sealed class SessionEntity
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public Guid? DeviceId { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
}

public sealed class PairingEntity
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public Guid CreatedByDeviceId { get; set; }
    public string DeviceName { get; set; } = string.Empty;
    public string TokenHash { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset? RedeemedAtUtc { get; set; }
    public Guid? RedeemedByDeviceId { get; set; }
}

public enum PasskeyCeremonyKind
{
    Registration,
    Authentication
}

public sealed class PasskeyCeremonyEntity
{
    public Guid Id { get; set; }
    public PasskeyCeremonyKind Kind { get; set; }
    public Guid? OwnerId { get; set; }
    public string OptionsJson { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAtUtc { get; set; }
}

public sealed class RecoveryCodeEntity
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public string CodeHash { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? UsedAtUtc { get; set; }
}

public sealed class SyncOperationEntity
{
    public Guid OperationId { get; set; }
    public Guid OwnerId { get; set; }
    public Guid DeviceId { get; set; }
    public SyncEntityKind EntityKind { get; set; }
    public string EntityId { get; set; } = string.Empty;
    public SyncOperationKind Kind { get; set; }
    public long BaseVersion { get; set; }
    public DateTimeOffset ClientChangedAtUtc { get; set; }
    public string PayloadJson { get; set; } = string.Empty;
    public long ServerRevision { get; set; }
    public DateTimeOffset AcceptedAtUtc { get; set; }
    public SyncApplyStatus Status { get; set; }
    public string? Detail { get; set; }
    public string? BrandResolutionJson { get; set; }
}

public sealed class EntityStateEntity
{
    public Guid OwnerId { get; set; }
    public SyncEntityKind EntityKind { get; set; }
    public string EntityId { get; set; } = string.Empty;
    public long Version { get; set; }
    public bool IsDeleted { get; set; }
    public DateTimeOffset? DeletedAtUtc { get; set; }
    public string PayloadJson { get; set; } = string.Empty;
    public long LastServerRevision { get; set; }
    public DateTimeOffset ClientChangedAtUtc { get; set; }
}

public sealed class EntityHistoryEntity
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public SyncEntityKind EntityKind { get; set; }
    public string EntityId { get; set; } = string.Empty;
    public long ReplacedVersion { get; set; }
    public long ServerRevision { get; set; }
    public string PayloadJson { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

public sealed class SyncRevisionEntity
{
    public long Revision { get; set; }
    public Guid OwnerId { get; set; }
    public Guid OperationId { get; set; }
    public SyncEntityKind EntityKind { get; set; }
    public string EntityId { get; set; } = string.Empty;
    public SyncOperationKind Kind { get; set; }
    public long EntityVersion { get; set; }
    public DateTimeOffset AcceptedAtUtc { get; set; }
    public string PayloadJson { get; set; } = string.Empty;
}

public sealed class MediaObjectEntity
{
    public string Sha256 { get; set; } = string.Empty;
    public Guid OwnerId { get; set; }
    public string ContentType { get; set; } = string.Empty;
    public long Bytes { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}
