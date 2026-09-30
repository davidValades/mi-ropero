using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;

namespace Wardrobe.Api.Tests;

internal static class SyncFixtures
{
    public static SyncOperation GarmentOperation(
        Guid deviceId,
        Guid? operationId = null,
        long baseVersion = 0,
        DateTimeOffset? changedAt = null,
        string brand = "Prueba",
        string garmentId = "W001",
        IReadOnlyList<PhotoSnapshot>? photos = null) => new(
        operationId ?? Guid.Parse("11111111-1111-1111-1111-111111111111"),
        deviceId,
        SyncEntityKind.Garment,
        garmentId,
        SyncOperationKind.Upsert,
        baseVersion,
        changedAt ?? new DateTimeOffset(2026, 9, 21, 10, 0, 0, TimeSpan.Zero),
        JsonSerializer.Serialize(new GarmentSnapshot(
            garmentId, "Camisa", null, brand, null, "L", "Algodón", null, "Verde",
            ColorFamily.Green, null, "Todo el año", "Oficina", 49.95m, 2026,
            Condition.New, Availability.Available, SleeveLength.Long, null, false, null, 0,
            photos ?? [])));

    public static PhotoSnapshot FrontPhoto(string sha256) => new(
        "W001/front.jpg", PhotoRole.Front, "front.jpg", "W001/front.jpg", sha256, 12, "image/jpeg");
}
