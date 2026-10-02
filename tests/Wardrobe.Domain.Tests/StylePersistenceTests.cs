using System.IO.Compression;
using Microsoft.Data.Sqlite;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Sync;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class StylePersistenceTests
{
    [Fact]
    public void StyleMigrationPreservesLegacyMetadataAndPhotos()
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        var item = StyleFixtures.Item("W1", "Camisa", GarmentStyleProfile.Unknown);
        item.Size = "L"; item.Materials = "Algodón"; item.Fit = "Recto";
        item.AddPhoto(new("W1/front.webp", PhotoRole.Front, "original.jpeg", "W1/originals/front.jpeg"));
        store.Save(item);
        using (var connection = new SqliteConnection("Data Source=" + Path.Combine(root, "wardrobe.db")))
        {
            connection.Open(); using var inspect = connection.CreateCommand();
            inspect.CommandText = "SELECT count(*) FROM pragma_table_info('clothing_items') WHERE name='style_profile'";
            if ((long)inspect.ExecuteScalar()! > 0)
            {
                using var remove = connection.CreateCommand();
                remove.CommandText = "ALTER TABLE clothing_items DROP COLUMN style_profile"; remove.ExecuteNonQuery();
            }
        }
        store.Initialize(); store.Initialize();
        var migrated = store.GetById("W1")!;
        Assert.Equal(GarmentStyleProfile.Unknown, migrated.StyleProfile);
        Assert.Equal("L", migrated.Size); Assert.Equal("Algodón", migrated.Materials); Assert.Equal("Recto", migrated.Fit);
        Assert.Equal("W1/originals/front.jpeg", Assert.Single(migrated.Photos).SourceRelativePath);
        migrated.SetStyleProfile(GarmentStyleProfile.Beach); store.Save(migrated);
        Assert.Equal(GarmentStyleProfile.Beach, new WardrobeStore(Path.Combine(root, "wardrobe.db")).GetById("W1")!.StyleProfile);
    }

    [Fact]
    public void StyleSaveQueuesProfileAndBackupRestoresIt()
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        var photos = Directory.CreateDirectory(Path.Combine(root, "photos")).FullName;
        store.Save(StyleFixtures.Item("W1", "Chino", GarmentStyleProfile.SmartCasual));
        var operation = Assert.Single(store.GetPendingSyncOperations());
        Assert.Equal(GarmentStyleProfile.SmartCasual,
            CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(operation.Operation.PayloadJson).StyleProfile);
        var backup = WardrobeBackup.Create(store, photos, Path.Combine(root, "backups"));
        using var archive = ZipFile.OpenRead(backup);
        var restoredPath = Path.Combine(root, "restored.db");
        archive.GetEntry("wardrobe.db")!.ExtractToFile(restoredPath);
        Assert.Equal(GarmentStyleProfile.SmartCasual, new WardrobeStore(restoredPath).GetById("W1")!.StyleProfile);
    }

    [Fact]
    public void StyleSnapshotMappingsAndRemoteApplyKeepReviewedProfile()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        var item = StyleFixtures.Item("W1", "Zapatillas", GarmentStyleProfile.Training);
        var snapshot = CatalogSnapshotMapper.ToGarment(item, false, null, 4);
        Assert.Equal(GarmentStyleProfile.Training, snapshot.StyleProfile);
        Assert.Equal(GarmentStyleProfile.Training, CatalogSnapshotMapper.ToClothingItem(snapshot).StyleProfile);
        store.ApplyRemoteSnapshot(new SyncPullResponse(1, [new(1, SyncEntityKind.Garment, "W1",
            SyncOperationKind.Upsert, 4, DateTimeOffset.UtcNow, CatalogSnapshotMapper.Serialize(snapshot))]));
        Assert.Equal(GarmentStyleProfile.Training, store.GetById("W1")!.StyleProfile);
        Assert.Empty(store.GetPendingSyncOperations());
    }
}
