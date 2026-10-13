using Wardrobe.Domain;
using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;
public class GarmentWearTests
{
    [Fact]
    public async Task ContendedWearDoesNotProjectUnpersistedUse()
    {
        var inner = new FakeLocalWardrobeStore(); await inner.SaveSnapshotAsync(WebFixtures.OutfitReadyWardrobe(), default);
        var store = new ContendedLocalWardrobeStore(inner); var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store), clientDateProvider: new FakeClientDateProvider());
        await Assert.ThrowsAsync<Wardrobe.Web.Offline.LocalStoreContentionException>(() => state.RecordWearTodayAsync("W001", true, default));
        Assert.Equal(5, store.Attempts.Count); Assert.Single(store.Attempts.Select(s => s.Outbox.Single().OperationId).Distinct());
        Assert.Empty((await inner.ReadAsync(default)).WearHistory); Assert.Empty((await inner.ReadAsync(default)).Outbox);
    }
    [Fact]
    public async Task FailedWearWriteDoesNotChangeCountOrQueue()
    {
        var store = new FakeLocalWardrobeStore(); await store.SaveSnapshotAsync(WebFixtures.OutfitReadyWardrobe(), default); store.FailWrites = true;
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store), clientDateProvider: new FakeClientDateProvider());
        await Assert.ThrowsAsync<IOException>(() => state.RecordWearTodayAsync("W001", true, default));
        Assert.Empty((await store.ReadAsync(default)).WearHistory); Assert.Empty((await store.ReadAsync(default)).Outbox);
    }
    [Fact]
    public async Task DuplicateClickReloadUndoAndOfflineRewearCountOnlyOnce()
    {
        var store = new FakeLocalWardrobeStore(); await store.SaveSnapshotAsync(WebFixtures.OutfitReadyWardrobe(), default);
        var date = new FakeClientDateProvider(); var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store), clientDateProvider: date);
        Assert.True((await state.RecordWearTodayAsync("W001", true, default)).Changed);
        Assert.False((await state.RecordWearTodayAsync("W001", true, default)).Changed);
        Assert.Single((await store.ReadAsync(default)).Outbox);
        var reloaded = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store), clientDateProvider: date);
        await reloaded.RecordWearTodayAsync("W001", false, default);
        Assert.Empty((await store.ReadAsync(default)).WearHistory);
        Assert.True((await reloaded.RecordWearTodayAsync("W001", true, default)).Changed);
        var undone = await store.ReadAsync(default);
        Assert.Single(undone.WearHistory);
        Assert.Equal(3, undone.Outbox.Count);
        Assert.Equal(2, undone.Outbox.Count(operation => operation.Kind == Wardrobe.Contracts.SyncOperationKind.WearWithLaundry));
        Assert.Single(undone.Outbox, operation => operation.Kind == Wardrobe.Contracts.SyncOperationKind.UndoWear);
        await store.ApplyRemoteAsync(undone.Outbox.Select((o, i) => new Wardrobe.Contracts.SyncOperationReceipt(o.OperationId,
            Wardrobe.Contracts.SyncApplyStatus.Applied, i + 1, null)).ToArray(), new(2, []), default);
        Assert.False((await reloaded.RecordWearTodayAsync("W001", true, default)).Changed);
        Assert.Single((await store.ReadAsync(default)).WearHistory);
        Assert.Empty((await store.ReadAsync(default)).Outbox);
    }
    [Fact]
    public async Task OpeningBeforeMidnightRecordsTheDayOfTheClick()
    {
        var store = new FakeLocalWardrobeStore(); await store.SaveSnapshotAsync(WebFixtures.OutfitReadyWardrobe(), default);
        var date = new FakeClientDateProvider(); var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store), clientDateProvider: date);
        await state.LoadAsync(default); date.Today = new(2026,10,6);
        await state.RecordWearTodayAsync("W001", true, default);
        Assert.Equal("W001|2026-10-06", (await store.ReadAsync(default)).Outbox.Single().EntityId);
    }
    [Fact]
    public async Task UndoReleasesLaundryAndAllowsOfflineRewear()
    {
        var store = new FakeLocalWardrobeStore(); await store.SaveSnapshotAsync(WebFixtures.OutfitReadyWardrobe(), default);
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store), clientDateProvider: new FakeClientDateProvider());
        await state.RecordWearTodayAsync("W001", true, default);
        var current = await store.ReadAsync(default); var garments = current.Garments.ToDictionary(p => p.Key, p => p.Value);
        garments["W001"] = garments["W001"] with { Availability = Availability.Laundry }; await store.SaveSnapshotAsync(current with { Garments = garments }, default);
        await state.RecordWearTodayAsync("W001", false, default);
        Assert.True((await state.RecordWearTodayAsync("W001", true, default)).Changed);
        var reworn = await store.ReadAsync(default);
        Assert.Equal(Availability.Laundry, reworn.Garments["W001"].Availability);
        Assert.Equal(2, reworn.Outbox.Count(operation => operation.Kind == Wardrobe.Contracts.SyncOperationKind.WearWithLaundry));
    }
}
