using Wardrobe.Api.Tests.Fakes;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Sync;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class DesktopUsagePersistenceIntegrationTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 8, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Day = new(2026, 10, 8);

    [Fact]
    public async Task MetadataEditAfterPendingWearIsAcceptedByRealServiceWithoutChangingHold()
    {
        await using var cloud = await GarmentSyncHarness.CreateAsync(Now);
        using var local = new DesktopStoreFixture(cloud);
        var store = local.Store;
        store.Save(ClothingItem.Create("W001", "Camisa"));
        await Synchronize(store, cloud);
        Assert.Equal(1, store.GetLocalSyncState().EntityVersions[(SyncEntityKind.Garment, "W001")]);
        Assert.Equal(Availability.Available, store.GetById("W001")!.Availability);

        Assert.True(store.RecordWear("W001", Day));
        var hold = store.GetById("W001")!.Laundry;
        var edit = store.GetById("W001")!;
        edit.Brand = "Metadata after wear";
        store.Save(edit);

        // Observe actual service acceptance first: the old baseline-1 metadata
        // snapshot is rejected by PreserveLaundryMetadataAsync after usage.
        await Synchronize(store, cloud);
        var garmentState = cloud.Db.EntityStates.Single(s => s.EntityKind == SyncEntityKind.Garment);
        var garment = CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(garmentState.PayloadJson);
        Assert.Equal("Metadata after wear", garment.Brand);
        Assert.Equal(Availability.Laundry, garment.Availability);
        Assert.Equal(hold, garment.Laundry);
        Assert.Equal(3, garmentState.Version);
        Assert.Equal(3, store.GetLocalSyncState().EntityVersions[(SyncEntityKind.Garment, "W001")]);
        Assert.Equal(hold, store.GetById("W001")!.Laundry);
        Assert.Equal("Metadata after wear", store.GetById("W001")!.Brand);
        Assert.Equal(1, Assert.Single(store.GetWearLooks(Day, Day)).Version);
        Assert.Empty(store.GetPendingSyncOperations());
    }

    [Fact]
    public async Task RepeatedOfflineSameDayWearUndoCyclesReachRealServiceAndTombstoneEveryLook()
    {
        await using var cloud = await GarmentSyncHarness.CreateAsync(Now);
        using var local = new DesktopStoreFixture(cloud);
        var store = local.Store;
        store.Save(ClothingItem.Create("W001", "Camisa"));
        var sources = new List<Guid>();
        for (var cycle = 0; cycle < 3; cycle++)
        {
            Assert.True(store.RecordWear("W001", Day));
            sources.Add(store.GetPendingSyncOperations().Last().Operation.OperationId);
            Assert.True(store.CanUndoWear("W001", Day));
            Assert.True(store.RemoveWear("W001", Day));
            Assert.Equal(sources[^1], CatalogSnapshotMapper.Deserialize<WearUndoSnapshot>(store.GetPendingSyncOperations().Last().Operation.PayloadJson).OriginalOperationId);
            Assert.False(store.CanUndoWear("W001", Day));
        }
        Assert.Equal(new long[] { 0, 1, 2, 3, 4, 5 }, store.GetPendingSyncOperations()
            .Where(p => p.Operation.EntityKind == SyncEntityKind.Wear).Select(p => p.Operation.BaseVersion));
        Assert.False(store.GetLocalSyncState().EntityVersions.ContainsKey((SyncEntityKind.Wear, "W001|2026-10-08")));
        Assert.Empty(store.GetWearHistory());
        var pendingLooks = store.GetWearLookStatuses(Day, Day);
        Assert.Equal(3, pendingLooks.Count);
        Assert.All(pendingLooks, look => Assert.Equal(0, look.Look.Version));

        var replay = store.GetPendingSyncOperations().Select(p => p.Operation).ToArray();
        await Synchronize(store, cloud);
        Assert.Empty(store.GetPendingSyncOperations());
        Assert.Empty(store.GetWearHistory());
        Assert.Empty(store.GetWearLooks(Day, Day));
        Assert.Null(store.GetById("W001")!.Laundry);
        Assert.Equal(Availability.Available, store.GetById("W001")!.Availability);
        Assert.Equal(6, store.GetLocalSyncState().EntityVersions[(SyncEntityKind.Wear, "W001|2026-10-08")]);
        var looks = cloud.Db.EntityStates.Where(s => s.EntityKind == SyncEntityKind.WearLook).ToArray();
        Assert.Equal(3, looks.Length);
        Assert.All(looks, look => { Assert.True(look.IsDeleted); Assert.Equal(2, look.Version); });
        var revisionCount = cloud.Db.SyncRevisions.Count();
        var receipts = await cloud.Service.PushAsync(cloud.OwnerId, cloud.DeviceId, new(replay), default);
        Assert.All(receipts, r => Assert.Equal(SyncApplyStatus.Applied, r.Status));
        Assert.Equal(revisionCount, cloud.Db.SyncRevisions.Count());
    }

    private static async Task Synchronize(WardrobeStore store, GarmentSyncHarness cloud)
    {
        var pending = store.GetPendingSyncOperations().Select(p => p.Operation).ToArray();
        var receipts = await cloud.Service.PushAsync(cloud.OwnerId, cloud.DeviceId, new(pending), default);
        Assert.All(receipts, receipt => Assert.True(receipt.Status is SyncApplyStatus.Applied or SyncApplyStatus.AlreadyApplied, receipt.Detail));
        store.MarkSyncAcknowledged(receipts);
        store.ApplyRemoteSnapshot(await cloud.Service.PullAsync(cloud.OwnerId, store.GetLocalSyncState().Cursor, default));
    }

    private sealed class DesktopStoreFixture : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("wardrobe-task5-round1-");
        public WardrobeStore Store { get; }
        public DesktopStoreFixture(GarmentSyncHarness cloud)
        {
            Store = new(Path.Combine(_root.FullName, "wardrobe.db"), new DesktopClock(cloud));
            Store.Initialize();
            Store.BindSyncDevice(cloud.DeviceId);
        }
        public void Dispose() => _root.Delete(true);
    }

    private sealed class DesktopClock(GarmentSyncHarness cloud) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => cloud.Clock.UtcNow;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
