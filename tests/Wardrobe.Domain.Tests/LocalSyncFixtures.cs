using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Persistence;

namespace Wardrobe.Domain.Tests;

internal static class LocalSyncFixtures
{
    public static (WardrobeStore Store, string Root) CreateStore()
    {
        var root = Path.Combine(Path.GetTempPath(), "wardrobe-local-sync-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var store = new WardrobeStore(Path.Combine(root, "wardrobe.db"));
        store.Initialize();
        return (store, root);
    }

    public static WardrobeStore CreateStoreWithRecordedConflict()
    {
        var (store, _) = CreateStore();
        var local = ClothingItem.Create("W901", "Camisa");
        local.Brand = "Versión local";
        local.AddPhoto(new ClothingPhoto("W901/front.jpg", PhotoRole.Front, "front.jpg", "W901/front.jpg"));
        store.Save(local);

        var remote = new GarmentSnapshot(
            "W901", "Camisa", null, "Versión remota", null, null, null, null, "Azul", ColorFamily.Blue,
            null, null, null, null, null, Condition.Good, Availability.Available, SleeveLength.Long, null,
            false, null, 8,
            [new PhotoSnapshot("W901/front.jpg", PhotoRole.Front, "front.jpg", "W901/front.jpg", null, null, null)]);

        store.ApplyRemoteSnapshot(new SyncPullResponse(12,
        [
            new SyncChange(12, SyncEntityKind.Garment, "W901", SyncOperationKind.Upsert, 8,
                new DateTimeOffset(2026, 9, 21, 9, 0, 0, TimeSpan.Zero), JsonSerializer.Serialize(remote))
        ]));

        return store;
    }
}
