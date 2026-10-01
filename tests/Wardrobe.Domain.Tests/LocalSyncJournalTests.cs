using Wardrobe.Contracts;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class LocalSyncJournalTests
{
    [Fact]
    public async Task RepreparingMigrationPreservesQueuedKeysWithoutDuplicatingTheSameSnapshot()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        store.Save(ClothingItem.Create("W901", "Camisa"));
        await store.EnqueueCompleteLocalSnapshotAsync(CancellationToken.None);
        var before = store.GetPendingSyncOperations().Select(entry => entry.Operation).ToArray();
        await store.EnqueueCompleteLocalSnapshotAsync(CancellationToken.None);
        Assert.Equal(before, store.GetPendingSyncOperations().Select(entry => entry.Operation));
    }

    [Fact]
    public async Task MigrationRetryRetainsEditsMadeSinceThePreviousAttempt()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        var item = ClothingItem.Create("W901", "Camisa");
        store.Save(item);
        await store.EnqueueCompleteLocalSnapshotAsync(CancellationToken.None);
        item.Brand = "Marca corregida";
        store.Save(item);
        var updated = store.GetPendingSyncOperations().Last().Operation;
        await store.EnqueueCompleteLocalSnapshotAsync(CancellationToken.None);
        Assert.Equal(2, store.GetPendingSyncOperations().Count);
        Assert.Equal(updated, store.GetPendingSyncOperations().Last().Operation);
        Assert.Equal("Marca corregida", store.GetById("W901")!.Brand);
    }

    [Fact]
    public void BindingAuthorizedDevicePreservesPendingOperationAndLocalCatalog()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        store.Save(ClothingItem.Create("W901", "Camisa"));
        var before = Assert.Single(store.GetPendingSyncOperations());
        var authorizedDevice = Guid.Parse("22222222-2222-2222-2222-222222222222");

        store.BindSyncDevice(authorizedDevice);

        Assert.Equal(authorizedDevice, store.GetLocalSyncState().DeviceId);
        var after = Assert.Single(store.GetPendingSyncOperations());
        Assert.Equal(authorizedDevice, after.Operation.DeviceId);
        Assert.Equal(before.Operation.OperationId, after.Operation.OperationId);
        Assert.Equal(before.Operation.PayloadJson, after.Operation.PayloadJson);
        Assert.Equal(before.Operation.ClientChangedAtUtc, after.Operation.ClientChangedAtUtc);
        Assert.Equal(before.PhotoRelativePaths, after.PhotoRelativePaths);
        Assert.NotNull(store.GetById("W901"));
    }

    [Theory]
    [InlineData(SyncApplyStatus.Applied, null)]
    [InlineData(SyncApplyStatus.AlreadyApplied, null)]
    [InlineData(SyncApplyStatus.Rejected, "conflict_lost")]
    [InlineData(SyncApplyStatus.Rejected, "invalid_payload")]
    public void RenewalNeverChangesAcceptedOrUnrelatedRejectedOperations(SyncApplyStatus status, string? detail)
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        store.Save(ClothingItem.Create("W901", "Camisa"));
        var original = Assert.Single(store.GetPendingSyncOperations());
        Assert.Null(store.RenewRejectedSyncOperation(new(original.Operation.OperationId, status, 0, detail)));
        var after = Assert.Single(store.GetPendingSyncOperations());
        Assert.Equal(original.Operation, after.Operation);
        Assert.Equal(original.PhotoRelativePaths, after.PhotoRelativePaths);
    }

    [Fact]
    public void BindingCannotEraseDeviceIdentityOrChangePendingKeysOnReconnection()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        store.Save(ClothingItem.Create("W901", "Camisa"));
        var original = Assert.Single(store.GetPendingSyncOperations());
        Assert.Throws<ArgumentException>(() => store.BindSyncDevice(Guid.Empty));
        Assert.Equal(original.Operation.DeviceId, store.GetLocalSyncState().DeviceId);
        store.BindSyncDevice(Guid.Parse("22222222-2222-2222-2222-222222222222"));
        store.BindSyncDevice(Guid.Parse("33333333-3333-3333-3333-333333333333"));
        var pending = Assert.Single(store.GetPendingSyncOperations());
        Assert.Equal(original.Operation.OperationId, pending.Operation.OperationId);
        Assert.Equal(original.Operation.PayloadJson, pending.Operation.PayloadJson);
        Assert.Equal(Guid.Parse("33333333-3333-3333-3333-333333333333"), pending.Operation.DeviceId);
    }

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
