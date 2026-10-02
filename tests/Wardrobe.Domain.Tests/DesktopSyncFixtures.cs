using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Persistence;

namespace Wardrobe.Domain.Tests;

internal static class DesktopSyncFixtures
{
    public static (WardrobeStore Store, string PhotosRoot) CreateStoreWithLocalGarment()
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        var photosRoot = Path.Combine(root, "photos");
        Directory.CreateDirectory(Path.Combine(photosRoot, "W901"));
        File.WriteAllBytes(Path.Combine(photosRoot, "W901", "front.jpg"), [0xFF, 0xD8, 0xFF, 0xD9]);
        Directory.CreateDirectory(Path.Combine(photosRoot, "W901", "studio"));
        File.WriteAllBytes(Path.Combine(photosRoot, "W901", "studio", "front.jpg"), [0xFF, 0xD8, 0xFF, 0xD9]);

        var item = ClothingItem.Create("W901", "Camisa");
        item.Brand = "Prueba";
        item.AddPhoto(new ClothingPhoto("W901/front.jpg", PhotoRole.Front, "front.jpg", "W901/front.jpg"));
        store.Save(item);
        return (store, photosRoot);
    }

    public static SyncPullResponse RemoteGarmentPull(long version) =>
        new(version,
        [
            new SyncChange(
                version,
                SyncEntityKind.Garment,
                "W901",
                SyncOperationKind.Upsert,
                version,
                new DateTimeOffset(2026, 9, 21, 10, 0, 0, TimeSpan.Zero),
                JsonSerializer.Serialize(new GarmentSnapshot(
                    "W901", "Camisa", null, "Remota", null, null, null, null, "Blanco", ColorFamily.White,
                    null, null, null, null, null, Condition.Good, Availability.Available, SleeveLength.Long, null,
                    false, null, version, [])))
        ]);
}
