using Wardrobe.Domain;
using System.Text.Json.Serialization;

namespace Wardrobe.Contracts;

public sealed record WearWithLaundrySnapshot(WearSnapshot Wear, Guid GroupId,
    IReadOnlyList<Guid> GroupOperationIds, long GarmentBaseVersion,
    DateTimeOffset StartedAtUtc, DateTimeOffset AvailableAtUtc)
{
    public WearLookSnapshot? Look { get; init; }
    public bool? AppliesTimedLaundryHold { get; init; }

    [JsonIgnore]
    public bool HasTimedLaundryHold => AppliesTimedLaundryHold ?? true;
}

public sealed record SetLaundryAvailabilitySnapshot(string ItemId, Guid? ExpectedHoldId, Availability Availability);

public sealed record SyncCapabilities(int WearUndoProtocol, int OutfitLaundryProtocol)
{
    public int WearLookProtocol { get; init; }
    public int BrandCatalogProtocol { get; init; }
    public int RecommendationProtocol { get; init; }
    public int SuperLikeProtocol { get; init; }
}
