using Wardrobe.Contracts;

namespace Wardrobe.Contracts.Tests;

internal static class SyncFixtures
{
    public static SyncOperation GarmentOperation(Guid? operationId = null) => new(
        operationId ?? Guid.Parse("11111111-1111-1111-1111-111111111111"),
        Guid.Parse("22222222-2222-2222-2222-222222222222"),
        SyncEntityKind.Garment,
        "W001",
        SyncOperationKind.Upsert,
        4,
        new DateTimeOffset(2026, 9, 21, 10, 0, 0, TimeSpan.Zero),
        "{\"id\":\"W001\"}");
}
