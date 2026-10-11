using Wardrobe.Domain;

namespace Wardrobe.Contracts;

public sealed record WearWithLaundrySnapshot(WearSnapshot Wear, Guid GroupId,
    IReadOnlyList<Guid> GroupOperationIds, long GarmentBaseVersion,
    DateTimeOffset StartedAtUtc, DateTimeOffset AvailableAtUtc)
{
    public WearLookSnapshot? Look { get; init; }
}

public sealed record SetLaundryAvailabilitySnapshot(string ItemId, Guid? ExpectedHoldId, Availability Availability);

public sealed record SyncCapabilities(int WearUndoProtocol, int OutfitLaundryProtocol)
{
    public int WearLookProtocol { get; init; }
}
