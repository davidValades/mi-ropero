using System.Text.Json;
using Microsoft.Data.Sqlite;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Sync;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class LaundryPersistenceTests
{
    [Fact]
    public void LocalDatabaseUpgradePreservesPhotosAndUses()
    {
        var temp = Directory.CreateTempSubdirectory("wardrobe-laundry-");
        try
        {
            var path = Path.Combine(temp.FullName, "wardrobe.db");
            var store = new WardrobeStore(path);
            store.Initialize();
            var item = ClothingItem.Create("W900", "Camisa");
            item.AddPhoto(new("W900/front.webp", PhotoRole.Front, "original.jpg", "original.jpg"));
            store.Save(item);
            Assert.True(store.RecordWear(item.Id, new DateOnly(2026, 1, 1)));
            // Recreate the previous schema shape to exercise the additive upgrade.
            using (var db = new SqliteConnection($"Data Source={path}"))
            {
                db.Open();
                using var inspect = db.CreateCommand();
                inspect.CommandText = "SELECT COUNT(*) FROM pragma_table_info('clothing_items') WHERE name='laundry_json'";
                if ((long)inspect.ExecuteScalar()! > 0)
                {
                    using var drop = db.CreateCommand();
                    drop.CommandText = "ALTER TABLE clothing_items DROP COLUMN laundry_json";
                    drop.ExecuteNonQuery();
                }
            }
            var upgraded = new WardrobeStore(path);
            upgraded.Initialize();
            var loaded = upgraded.GetById(item.Id)!;
            Assert.Single(loaded.Photos);
            using (var db = new SqliteConnection($"Data Source={path}"))
            {
                db.Open();
                using var count = db.CreateCommand();
                count.CommandText = "SELECT COUNT(*) FROM wear_history WHERE item_id='W900'";
                Assert.Equal(1L, count.ExecuteScalar());
            }
            var property = typeof(ClothingItem).GetProperty("Laundry");
            Assert.NotNull(property);
            Assert.Null(property.GetValue(loaded));
            var start = new DateTimeOffset(2026, 10, 8, 12, 0, 0, TimeSpan.Zero);
            var hold = LaundryPolicyTests.MakeHold(start, start.AddHours(96));
            property.SetValue(loaded, hold);
            loaded.Availability = Availability.Laundry;
            upgraded.Save(loaded);
            var reopened = new WardrobeStore(path);
            reopened.Initialize();
            var roundTrip = reopened.GetById(item.Id)!;
            Assert.Equal(hold, property.GetValue(roundTrip));
            Assert.Single(roundTrip.Photos);
            var snapshot = CatalogSnapshotMapper.ToGarment(roundTrip, false, null, 2);
            var mapped = CatalogSnapshotMapper.ToClothingItem(snapshot);
            Assert.Equal(hold, property.GetValue(mapped));
            Assert.Contains("laundry", JsonSerializer.Serialize(snapshot, CatalogSnapshotMapper.JsonOptions));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            temp.Delete(true);
        }
    }
}
