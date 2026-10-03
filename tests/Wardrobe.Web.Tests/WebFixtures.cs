using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;

namespace Wardrobe.Web.Tests;

internal static class WebFixtures
{
    public static SyncOperation SavedOutfitOperation() => new(
        Guid.Parse("11111111-1111-1111-1111-111111111111"),
        Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
        SyncEntityKind.Outfit,
        "O001",
        SyncOperationKind.Upsert,
        0,
        new DateTimeOffset(2026, 9, 21, 10, 0, 0, TimeSpan.Zero),
        JsonSerializer.Serialize(new OutfitSnapshot("O001", "Oficina verde", ["W001", "W002"], false, 0)));

    public static PhotoSnapshot FrontStudioPhoto() => Photo(
        "W001/front.jpg", PhotoRole.Front, new string('a', 64), 1000);

    public static PhotoSnapshot DetailPhoto() => Photo(
        "W001/detail.jpg", PhotoRole.Detail, new string('b', 64), 2000);

    public static PhotoSnapshot FirstDetailPhoto() => Photo(
        "W001/detail-one.jpg", PhotoRole.Detail, new string('c', 64), 3000);

    public static PhotoSnapshot SecondDetailPhoto() => Photo(
        "W002/detail-two.jpg", PhotoRole.Detail, new string('d', 64), 4000);

    public static LocalWardrobeState LocalWardrobeWithPhotos(params PhotoSnapshot[] photos)
    {
        var garments = photos
            .Select((photo, index) => new GarmentSnapshot(
                $"W{index + 1:000}", "Camisa", null, null, null, "L", null, null, null,
                null, null, null, null, null, null, Condition.New, Availability.Available,
                SleeveLength.Unknown, null, false, null, 0, [photo]))
            .ToDictionary(garment => garment.Id, StringComparer.Ordinal);

        return LocalWardrobeState.Empty with { Garments = garments };
    }

    public static LocalWardrobeState OutfitReadyWardrobe()
    {
        var garments = new[]
        {
            Garment("W001", "Camisa", ColorFamily.Green, FrontStudioPhoto()),
            Garment("W002", "Chino", ColorFamily.White, Photo("W002/front.jpg", PhotoRole.Front, new string('e', 64), 1100)),
            Garment("W003", "Zapatillas", ColorFamily.Navy, Photo("W003/front.jpg", PhotoRole.Front, new string('f', 64), 1200))
        }.ToDictionary(garment => garment.Id, StringComparer.Ordinal);

        return LocalWardrobeState.Empty with
        {
            DeviceId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
            IsOfflineEligible = true,
            Garments = garments
        };
    }

    public static LocalWardrobeState EditingWardrobe(params string[] itemIds)
    {
        var local = OutfitReadyWardrobe();
        var garments = new Dictionary<string, GarmentSnapshot>(local.Garments);
        garments["W004"] = garments["W001"] with { Id = "W004", Category = "Camiseta", PrimaryColor = ColorFamily.White };
        garments["W005"] = garments["W002"] with { Id = "W005", Category = "Bañador", PrimaryColor = ColorFamily.Navy };
        garments["W006"] = garments["W005"] with { Id = "W006" };
        garments["W007"] = garments["W001"] with { Id = "W007", Category = "Chaqueta" };
        garments["W008"] = garments["W001"] with { Id = "W008", Category = "Accesorio" };
        var outfit = new OutfitSnapshot("O001", "Mi conjunto", itemIds.Length == 0 ? ["W001", "W002", "W003"] : itemIds, false, 7);
        return local with { Garments = garments, Outfits = new Dictionary<string, OutfitSnapshot> { [outfit.Id] = outfit } };
    }

    private static GarmentSnapshot Garment(string id, string category, ColorFamily color, PhotoSnapshot photo) => new(
        id, category, null, "Prueba", null, "L", null, null, color.ToString(), color, null,
        "Todo el año", "Prueba", null, null, Condition.New, Availability.Available,
        SleeveLength.Unknown, null, false, null, 0, [photo], GarmentStyleProfile.Casual);

    private static PhotoSnapshot Photo(string relativePath, PhotoRole role, string sha256, long bytes) => new(
        relativePath,
        role,
        Path.GetFileName(relativePath),
        "original/" + relativePath,
        sha256,
        bytes,
        "image/jpeg");
}
