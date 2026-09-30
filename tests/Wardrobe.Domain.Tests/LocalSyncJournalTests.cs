using Wardrobe.Contracts;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class LocalSyncJournalTests
{
    [Fact]
    public void SaveCommitsGarmentAndExactlyOnePendingSnapshotTogether()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        var item = ClothingItem.Create("W901", "Camisa");
        item.Brand = "Prueba";
        item.AddPhoto(new ClothingPhoto("W901/front.jpg", PhotoRole.Front, "front.jpg", "W901/front.jpg"));

        store.Save(item);

        Assert.NotNull(store.GetById("W901"));
        var pending = Assert.Single(store.GetPendingSyncOperations());
        Assert.Equal(SyncEntityKind.Garment, pending.Operation.EntityKind);
        Assert.Equal("W901", pending.Operation.EntityId);
        Assert.DoesNotContain(Path.GetTempPath(), pending.Operation.PayloadJson, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["W901/front.jpg"], pending.PhotoRelativePaths);
    }

    [Fact]
    public void FailedSaveLeavesNoGarmentAndNoQueuedOperation()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        var invalid = ClothingItem.Create("W902", "Camisa");
        invalid.PrimaryColor = (ColorFamily)999;

        Assert.Throws<ArgumentException>(() => store.Save(invalid));

        Assert.Null(store.GetById("W902"));
        Assert.Empty(store.GetPendingSyncOperations());
    }

    [Fact]
    public void RestoringConflictCreatesOneNewLocalMutationAtThePulledVersion()
    {
        var store = LocalSyncFixtures.CreateStoreWithRecordedConflict();

        Assert.True(store.RestoreSyncConflict(12));

        var operation = Assert.Single(store.GetPendingSyncOperations()).Operation;
        Assert.Equal(SyncEntityKind.Garment, operation.EntityKind);
        Assert.Equal("W901", operation.EntityId);
        Assert.Equal(8, operation.BaseVersion);
    }
}
