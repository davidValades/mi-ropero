using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Sync;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class StyleAttributesStoreTests
{
    [Fact]
    public void LegacyDatabaseAddsUnknownAttributesWithoutChangingPhotosOrWear()
    {
        var directory = Directory.CreateTempSubdirectory("wardrobe-legacy-attributes-");
        try
        {
            var path = Path.Combine(directory.FullName, "legacy.db");
            var store = new WardrobeStore(path); store.Initialize();
            var item = ClothingItem.Create("W1", "Camisa"); item.Brand = "Zara";
            item.AddPhoto(new("W1/front.webp", PhotoRole.Front, "front.jpg", "original.jpg"));
            store.Save(item);
            store.RecordWear("W1", new(2026, 10, 10));
            using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path}"))
            {
                connection.Open(); using var command = connection.CreateCommand();
                command.CommandText = "ALTER TABLE clothing_items DROP COLUMN style_attributes_json";
                command.ExecuteNonQuery();
            }
            store.Initialize(); store.Initialize();
            var restored = store.GetById("W1")!;
            Assert.Equal(OutfitStyleAttributes.Unknown, restored.StyleAttributes);
            Assert.Equal("Zara", restored.Brand);
            Assert.Single(restored.Photos);
            Assert.Single(store.GetWearHistory());
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            directory.Delete(true);
        }
    }

    [Fact]
    public void RepeatedLocalMigrationPreservesCatalog()
    {
        var directory = Directory.CreateTempSubdirectory("wardrobe-style-attributes-");
        try
        {
            var store = new WardrobeStore(Path.Combine(directory.FullName, "test.db"));
            store.Initialize();
            var item = ClothingItem.Create("W1", "Zapatillas");
            item.Size = "40"; item.Materials = "tejido original"; item.Fit = "texto original";
            item.StyleAttributes = new(FootwearProfile.Minimalist, GarmentPattern.Solid, PatternPresence.Subtle, GarmentFitProfile.Regular);
            item.AddPhoto(new("W1/front.webp", PhotoRole.Front, "front.jpg", "W1/original.jpg"));
            store.Save(item);
            store.Initialize(); store.Initialize();
            var loaded = store.GetById("W1")!;
            Assert.Equal(item.StyleAttributes, loaded.StyleAttributes);
            Assert.Equal("tejido original", loaded.Materials);
            Assert.Equal("texto original", loaded.Fit);
            Assert.Equal("40", loaded.Size);
            Assert.Single(loaded.Photos);
            var snapshot = CatalogSnapshotMapper.ToGarment(loaded, false, null, 0);
            Assert.Equal(item.StyleAttributes, snapshot.StyleAttributes);
            Assert.Equal(item.StyleAttributes, CatalogSnapshotMapper.ToClothingItem(snapshot).StyleAttributes);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            directory.Delete(true);
        }
    }
}
