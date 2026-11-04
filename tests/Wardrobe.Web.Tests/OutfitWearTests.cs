using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public class OutfitWearTests
{
    [Fact]
    public async Task ForecastSuggestionCannotRecordUseForADifferentDay()
    {
        var (store, state, date) = await Setup();
        var expected = date.Today;
        date.Today = date.Today.AddDays(1);
        await Assert.ThrowsAsync<InvalidOperationException>(() => state.RecordOutfitWearTodayAsync(["W001", "W002"], null, default, expected));
        var saved = await store.ReadAsync(default);
        Assert.Empty(saved.Outbox);
        Assert.Empty(saved.WearHistory);
    }

    [Fact]
    public async Task ForecastSuggestionCannotRecordWearAfterItsOriginalDeviceChanged()
    {
        var (store, state, date) = await Setup();
        var device = (await store.ReadAsync(default)).DeviceId!.Value;
        await store.SaveSnapshotAsync((await store.ReadAsync(default)) with { DeviceId = Guid.NewGuid() }, default);
        await state.LoadAsync(default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => state.RecordOutfitWearTodayAsync(["W001", "W002"], null, default, date.Today, device));
        Assert.Empty((await store.ReadAsync(default)).Outbox);
    }

    [Fact]
    public async Task BatchAddsEachDistinctSelectedPieceAndNeverEditsTheOutfit()
    {
        var (store, state, date) = await Setup();
        var result = await state.RecordOutfitWearTodayAsync(["W001", "W002", "W001"], null, default);
        var saved = await store.ReadAsync(default);
        Assert.Equal(new DateOnly(2026, 10, 5), result.Date);
        Assert.Equal(new[] { "W001", "W002" }, saved.WearHistory.Select(w => w.ItemId).Order());
        Assert.Equal(new[] { "W001|2026-10-05", "W002|2026-10-05" }, saved.Outbox.Select(o => o.EntityId).Order());
        Assert.All(saved.Outbox, operation => Assert.Equal(SyncEntityKind.Wear, operation.EntityKind));
        Assert.Equal(new[] { "W001", "W002", "W003" }, saved.Outfits["O001"].ItemIds);
        Assert.Equal(7, saved.Outfits["O001"].Version);
    }

    [Fact]
    public async Task DoubleConfirmationCountsEachPieceOnlyOnceAndUpdatesCost()
    {
        var (store, state, _) = await Setup();
        await state.RecordOutfitWearTodayAsync(["W001", "W002", "W003"], null, default);
        var again = await state.RecordOutfitWearTodayAsync(["W001", "W002", "W003"], null, default);
        Assert.Empty(again.Changes);
        Assert.Equal(3, again.AlreadyRecorded);
        var saved = await store.ReadAsync(default);
        Assert.Equal(3, saved.WearHistory.Count);
        Assert.Equal(3, saved.Outbox.Count);
        Assert.Equal(30m, WearStatistics.Calculate(30m, saved.WearHistory.Where(w => w.ItemId == "W001").Select(w => new WearEntry(w.ItemId, w.Date))).CostPerWear);
    }

    [Fact]
    public async Task UndoPreservesUseRegisteredBeforeTheOutfit()
    {
        var (store, state, _) = await Setup();
        await state.RecordWearTodayAsync("W001", true, default);
        var result = await state.RecordOutfitWearTodayAsync(["W001", "W002", "W003"], null, default);
        Assert.Equal(1, result.AlreadyRecorded);
        await state.UndoOutfitWearAsync(result, default);
        var saved = await store.ReadAsync(default);
        Assert.Equal("W001", Assert.Single(saved.WearHistory).ItemId);
        Assert.Equal(new[] { "W002|2026-10-05", "W003|2026-10-05" }, saved.Outbox.Where(o => o.Kind == SyncOperationKind.UndoWear).Select(o => o.EntityId).Order());
    }

    [Fact]
    public async Task UndoUsesOriginalDayEvenAfterMidnight()
    {
        var (store, state, date) = await Setup();
        var result = await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        date.Today = new(2026, 10, 6);
        await state.ReleaseLaundryAsync("W001", (await store.ReadAsync(default)).Garments["W001"].Laundry!.Id, default);
        await state.RecordWearTodayAsync("W001", true, default);
        await state.UndoOutfitWearAsync(result, default);
        Assert.Equal(new DateOnly(2026, 10, 6), Assert.Single((await store.ReadAsync(default)).WearHistory).Date);
    }

    [Theory]
    [InlineData(Availability.Laundry)]
    [InlineData(Availability.Available)]
    public async Task UnavailableOrDeletedPieceDoesNotPartiallyRecord(Availability availability)
    {
        var (store, state, _) = await Setup();
        var current = await store.ReadAsync(default);
        var garments = current.Garments.ToDictionary(p => p.Key, p => p.Value);
        garments["W003"] = garments["W003"] with { Availability = availability, IsDeleted = availability == Availability.Available };
        await store.SaveSnapshotAsync(current with { Garments = garments }, default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => state.RecordOutfitWearTodayAsync(["W001", "W002", "W003"], null, default));
        Assert.Empty((await store.ReadAsync(default)).WearHistory);
        Assert.Empty((await store.ReadAsync(default)).Outbox);
    }

    [Fact]
    public async Task FailedBatchWriteDoesNotProjectAnyUsage()
    {
        var (store, state, _) = await Setup();
        await state.LoadAsync(default);
        store.FailWrites = true;
        await Assert.ThrowsAsync<IOException>(() => state.RecordOutfitWearTodayAsync(["W001", "W002"], null, default));
        Assert.Empty(state.Local.WearHistory);
        Assert.Empty((await store.ReadAsync(default)).Outbox);
    }

    [Fact]
    public async Task ContendedBatchRetriesWithStableOperationIdsButLeavesNoPartialWrites()
    {
        var (inner, _, _) = await Setup();
        var store = new ContendedLocalWardrobeStore(inner);
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store), clientDateProvider: new FakeClientDateProvider());
        await Assert.ThrowsAsync<LocalStoreContentionException>(() => state.RecordOutfitWearTodayAsync(["W001", "W002"], null, default));
        Assert.Equal(5, store.Attempts.Count);
        Assert.All(store.Attempts, attempt => Assert.Equal(2, attempt.WearHistory.Count));
        Assert.Single(store.Attempts.Select(attempt => string.Join('|', attempt.Outbox.Select(o => o.OperationId)) ).Distinct());
        Assert.Empty((await inner.ReadAsync(default)).WearHistory);
    }

    [Fact]
    public async Task StaleSavedOutfitMustBeReopenedBeforeRecording()
    {
        var (store, state, _) = await Setup();
        var current = await store.ReadAsync(default);
        var stale = current.Outfits["O001"];
        await store.SaveSnapshotAsync(current with { Outfits = new Dictionary<string, OutfitSnapshot> { ["O001"] = stale with { ItemIds = ["W001", "W003"], Version = 8 } } }, default);
        await Assert.ThrowsAsync<OutfitChangedException>(() => state.RecordOutfitWearTodayAsync(["W001", "W002"], stale, default));
        Assert.Empty((await store.ReadAsync(default)).WearHistory);
    }

    [Fact]
    public async Task PendingReviewPreventsTheWholeBatch()
    {
        var (store, state, _) = await Setup();
        await state.RecordWearTodayAsync("W002", true, default);
        var current = await store.ReadAsync(default);
        var operation = current.Outbox.Single();
        await store.SaveSnapshotAsync(current with { Outbox = [], WearHistory = [], ChangeReviews = [new(operation.OperationId, operation, "conflict_lost", null, null, 0)] }, default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => state.RecordOutfitWearTodayAsync(["W001", "W002"], null, default));
        Assert.Empty((await store.ReadAsync(default)).WearHistory);
    }

    [Fact]
    public async Task UndoCannotDeleteAnEntryChangedSinceThisAction()
    {
        var (store, state, _) = await Setup();
        var result = await state.RecordOutfitWearTodayAsync(["W001", "W002"], null, default);
        await state.RecordWearTodayAsync("W002", false, default);
        Assert.Null((await store.ReadAsync(default)).Garments["W002"].Laundry);
        var undone = await store.ReadAsync(default);
        await store.ApplyRemoteAsync(undone.Outbox.Select((o, i) => new SyncOperationReceipt(o.OperationId,
            SyncApplyStatus.Applied, i + 1, null)).ToArray(), new(3, []), default);
        await state.RecordWearTodayAsync("W002", true, default);
        var before = store.RawJson;
        await Assert.ThrowsAsync<InvalidOperationException>(() => state.UndoOutfitWearAsync(result, default));
        Assert.Equal(before, store.RawJson);
    }

    [Fact]
    public async Task UndoAfterAcknowledgementUsesTheAcceptedVersionAndIsIdempotent()
    {
        var (store, state, _) = await Setup();
        var result = await state.RecordOutfitWearTodayAsync(["W001", "W002"], null, default);
        var current = await store.ReadAsync(default);
        var receipts = current.Outbox.Select((o, i) => new SyncOperationReceipt(o.OperationId, SyncApplyStatus.Applied, i + 1, null)).ToArray();
        var changes = current.Outbox.Select((o, i) => new SyncChange(i + 1, o.EntityKind, o.EntityId, o.Kind, 1, DateTimeOffset.UtcNow, o.PayloadJson)).ToArray();
        await store.ApplyRemoteAsync(receipts, new(2, changes), default);
        await state.UndoOutfitWearAsync(result, default);
        await state.UndoOutfitWearAsync(result, default);
        var saved = await store.ReadAsync(default);
        Assert.Empty(saved.WearHistory);
        Assert.Equal(2, saved.Outbox.Count);
        Assert.All(saved.Outbox, operation => { Assert.Equal(SyncOperationKind.UndoWear, operation.Kind); Assert.Equal(1, operation.BaseVersion); });
    }

    [Fact]
    public async Task EmptySelectionOrDifferentDeviceCannotWrite()
    {
        var (store, state, _) = await Setup();
        await Assert.ThrowsAsync<ArgumentException>(() => state.RecordOutfitWearTodayAsync([], null, default));
        var result = await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        var current = await store.ReadAsync(default);
        await store.SaveSnapshotAsync(current with { DeviceId = Guid.NewGuid() }, default);
        var before = store.RawJson;
        await Assert.ThrowsAsync<InvalidOperationException>(() => state.UndoOutfitWearAsync(result, default));
        Assert.Equal(before, store.RawJson);
    }

    private static async Task<(FakeLocalWardrobeStore Store, PwaWardrobeState State, FakeClientDateProvider Date)> Setup()
    {
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(WebFixtures.EditingWardrobe(), default);
        var date = new FakeClientDateProvider();
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store), clientDateProvider: date);
        return (store, state, date);
    }
}
