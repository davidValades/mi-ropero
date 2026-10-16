namespace Wardrobe.Contracts;

public enum SyncEntityKind
{
    Garment = 0,
    Favorite = 1,
    Outfit = 2,
    Wear = 3,
    WearLook = 4,
    Brand = 5,
    OutfitPreference = 6
}

public enum SyncOperationKind
{
    Upsert = 0,
    Delete = 1,
    Restore = 2,
    UndoWear = 3,
    WearWithLaundry = 4,
    SetLaundryAvailability = 5
}

public sealed record SyncOperation(
    Guid OperationId,
    Guid DeviceId,
    SyncEntityKind EntityKind,
    string EntityId,
    SyncOperationKind Kind,
    long BaseVersion,
    DateTimeOffset ClientChangedAtUtc,
    string PayloadJson);

public sealed record SyncPushRequest
{
    public SyncPushRequest(IReadOnlyList<SyncOperation> operations)
    {
        ArgumentNullException.ThrowIfNull(operations);

        var copy = operations.ToArray();
        if (copy.Length == 0)
            throw new ArgumentException("Cada solicitud necesita al menos una operación.", nameof(operations));
        if (copy.Select(operation => operation.OperationId).Distinct().Count() != copy.Length)
            throw new ArgumentException("Cada solicitud necesita operaciones únicas.", nameof(operations));

        Operations = Array.AsReadOnly(copy);
    }

    public IReadOnlyList<SyncOperation> Operations { get; }
    public int BrandCatalogProtocol { get; init; }
    public int RecommendationProtocol { get; init; }
}

public enum SyncApplyStatus
{
    Applied,
    AlreadyApplied,
    Rejected
}

public sealed record SyncOperationReceipt(
    Guid OperationId,
    SyncApplyStatus Status,
    long ServerRevision,
    string? Detail,
    BrandSelectionSnapshot? BrandResolution = null);

public sealed record SyncChange(
    long ServerRevision,
    SyncEntityKind EntityKind,
    string EntityId,
    SyncOperationKind Kind,
    long EntityVersion,
    DateTimeOffset AcceptedAtUtc,
    string PayloadJson);

public sealed record SyncPullResponse(long Cursor, IReadOnlyList<SyncChange> Changes);
