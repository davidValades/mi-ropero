using Wardrobe.Contracts;

namespace Wardrobe.Persistence.Sync;

public sealed record PendingSyncOperation(SyncOperation Operation, IReadOnlyList<string> PhotoRelativePaths);

public sealed record SyncConflict(
    long ServerRevision,
    SyncEntityKind EntityKind,
    string EntityId,
    string ReplacedPayloadJson,
    DateTimeOffset RecordedAtUtc);

public sealed record LocalSyncState(
    Guid DeviceId,
    long Cursor,
    DateTimeOffset? MigrationCompletedAt,
    IReadOnlyDictionary<(SyncEntityKind Kind, string Id), long> EntityVersions)
{
    public bool MigrationCompleted => MigrationCompletedAt is not null;

    public long VersionFor(SyncEntityKind kind, string id) => EntityVersions.GetValueOrDefault((kind, id));
}
