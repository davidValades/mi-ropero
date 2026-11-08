using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class OutfitPreferenceStoreTests
{
    [Fact]
    public void SuperLikeCatalogRetainsIntensityAcrossSqliteReopenAndRejectsInvalidStrength()
    {
        var directory = Directory.CreateTempSubdirectory("wardrobe-superlike-store-");
        try
        {
            var path = Path.Combine(directory.FullName, "test.db");
            var store = new WardrobeStore(path); store.Initialize();
            store.Save(ClothingItem.Create("W1", "Camisa"));
            var key = OutfitPreferenceKey.Create(["W1"]);
            var strong = new OutfitPreferenceSnapshot(key, ["W1"], OutfitPreferenceValue.Like, false, 1) { IsSuperLike = true };
            store.ApplyOutfitPreferenceCatalog(new(5, [strong]));
            var reopened = new WardrobeStore(path); reopened.Initialize();
            Assert.True(Assert.Single(reopened.GetOutfitPreferences()).IsSuperLike);
            reopened.ApplyOutfitPreferenceCatalog(new(6, [strong with { IsSuperLike = false }]));
            Assert.False(Assert.Single(reopened.GetOutfitPreferences()).IsSuperLike);
            reopened.ApplyOutfitPreferenceCatalog(new(7, [strong]));
            Assert.True(Assert.Single(reopened.GetOutfitPreferences()).IsSuperLike);
            Assert.Throws<ArgumentException>(() => reopened.ApplyOutfitPreferenceCatalog(new(6, [strong with { Value = OutfitPreferenceValue.Dislike, Version = 2 }])));
            Assert.Equal(1, Assert.Single(reopened.GetOutfitPreferences()).Version);
            Assert.DoesNotContain(reopened.GetPendingSyncOperations(), p => p.Operation.EntityKind == SyncEntityKind.OutfitPreference);
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); directory.Delete(true); }
    }

    [Fact]
    public void ConfirmedRemovalDoesNotResurrectAnOlderRejectedLike()
    {
        var directory = Directory.CreateTempSubdirectory("wardrobe-preference-superseded-");
        try
        {
            var store = new WardrobeStore(Path.Combine(directory.FullName, "test.db")); store.Initialize();
            store.Save(ClothingItem.Create("W1", "Camisa"));
            store.SetOutfitPreference(["W1"], OutfitPreferenceValue.Like);
            var key = OutfitPreferenceKey.Create(["W1"]);
            store.ApplyOutfitPreferenceCatalog(new(10, [new(key, ["W1"], OutfitPreferenceValue.Dislike, false, 1)]));
            store.SetOutfitPreference(["W1"], null);
            var removal = store.GetPendingSyncOperations().Last(p => p.Operation.EntityKind == SyncEntityKind.OutfitPreference);
            store.MarkSyncAcknowledged([new(removal.Operation.OperationId, SyncApplyStatus.Applied, 20, null)]);
            var tombstone = new OutfitPreferenceSnapshot(key, ["W1"], null, true, 2);
            store.ApplyRemoteSnapshot(new(20, [new(20, SyncEntityKind.OutfitPreference, key, SyncOperationKind.Delete, 2,
                DateTimeOffset.Parse("2026-10-15T10:00:00Z"), System.Text.Json.JsonSerializer.Serialize(tombstone))]));
            Assert.True(store.GetOutfitPreferences().Single().IsDeleted);
            Assert.DoesNotContain(store.GetPendingSyncOperations(), p => p.Operation.EntityKind == SyncEntityKind.OutfitPreference);
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); directory.Delete(true); }
    }

    [Fact]
    public void BootstrapDoesNotAdvanceGeneralCursorOrReplacePendingReaction()
    {
        var directory = Directory.CreateTempSubdirectory("wardrobe-preferences-");
        try
        {
            var store = new WardrobeStore(Path.Combine(directory.FullName, "test.db")); store.Initialize();
            var item = ClothingItem.Create("W1", "Camisa"); store.Save(item);
            store.SetOutfitPreference(["W1"], OutfitPreferenceValue.Like);
            var key = OutfitPreferenceKey.Create(["W1"]);
            store.ApplyOutfitPreferenceCatalog(new(20, [new(key, ["W1"], OutfitPreferenceValue.Dislike, false, 5)]));
            Assert.Equal(0, store.GetLocalSyncState().Cursor);
            Assert.True(store.IsOutfitPreferenceCatalogInitialized);
            Assert.Equal(OutfitPreferenceValue.Like, store.GetOutfitPreferences().Single().Value);
            Assert.Single(store.GetPendingSyncOperations(), p => p.Operation.EntityKind == SyncEntityKind.OutfitPreference);
            Assert.Empty(store.GetWearHistory());
            Assert.Equal(Availability.Available, store.GetById("W1")!.Availability);
            var reopened = new WardrobeStore(Path.Combine(directory.FullName, "test.db")); reopened.Initialize();
            Assert.Equal(OutfitPreferenceValue.Like, reopened.GetOutfitPreferences().Single().Value);
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); directory.Delete(true); }
    }
}
