using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class GarmentWearLookTests
{
    [Fact]
    public async Task DirectUseCreatesTimedLaundryAndAtomicOneItemLook()
    {
        var (store, state) = await Setup();
        await state.RecordWearTodayAsync("W001", true, default);
        var saved = await store.ReadAsync(default);
        Assert.Equal(Availability.Laundry, saved.Garments["W001"].Availability);
        var hold = saved.Garments["W001"].Laundry!;
        Assert.Equal(TimeSpan.FromHours(96), hold.AvailableAtUtc - hold.StartedAtUtc);
        var operation = Assert.Single(saved.Outbox);
        Assert.Equal(SyncOperationKind.WearWithLaundry, operation.Kind);
        using var payload = JsonDocument.Parse(operation.PayloadJson);
        var look = payload.RootElement.GetProperty("look");
        Assert.Equal(payload.RootElement.GetProperty("groupId").GetGuid(), look.GetProperty("id").GetGuid());
        Assert.Equal("W001", Assert.Single(look.GetProperty("itemIds").EnumerateArray()).GetString());
        Assert.Equal(JsonValueKind.Null, look.GetProperty("sourceOutfitId").ValueKind);
    }

    [Fact]
    public async Task OutfitUseRecordsEveryGarmentButOnlyFrequentUseCategoriesEnterTimedLaundry()
    {
        var (store, state) = await Setup();

        await state.RecordOutfitWearTodayAsync(["W001", "W002", "W003"], null, default);

        var saved = await store.ReadAsync(default);
        var envelopes = saved.Outbox.Select(operation =>
            JsonSerializer.Deserialize<WearWithLaundrySnapshot>(operation.PayloadJson, JsonSerializerOptions.Web)!).ToArray();
        Assert.Equal(3, saved.WearHistory.Count);
        Assert.True(envelopes.Single(e => e.Wear.ItemId == "W001").HasTimedLaundryHold);
        Assert.False(envelopes.Single(e => e.Wear.ItemId == "W002").HasTimedLaundryHold);
        Assert.False(envelopes.Single(e => e.Wear.ItemId == "W003").HasTimedLaundryHold);
        Assert.Equal(Availability.Laundry, saved.Garments["W001"].Availability);
        Assert.Null(saved.Garments["W002"].Laundry);
        Assert.Equal(Availability.Available, saved.Garments["W002"].Availability);
        Assert.Null(saved.Garments["W003"].Laundry);
        Assert.Equal(Availability.Available, saved.Garments["W003"].Availability);

        var resetGarments = saved.Garments.ToDictionary(pair => pair.Key,
            pair => pair.Value with { Availability = Availability.Available, Laundry = null });
        var replayed = LocalWardrobeState.ApplyRemote(saved with { Garments = resetGarments, WearHistory = [] }, [], new(saved.Cursor, []));
        Assert.Equal(3, replayed.WearHistory.Count);
        Assert.Equal(Availability.Laundry, replayed.Garments["W001"].Availability);
        Assert.Equal(Availability.Available, replayed.Garments["W002"].Availability);
        Assert.Null(replayed.Garments["W002"].Laundry);
        Assert.Equal(Availability.Available, replayed.Garments["W003"].Availability);
        Assert.Null(replayed.Garments["W003"].Laundry);
    }

    [Fact]
    public async Task SelectiveLaundryWaitsForACompatibleServer()
    {
        var (store, state) = await Setup();
        await state.RecordOutfitWearTodayAsync(["W002"], null, default);
        var api = new ScriptedWardrobeApiClient { Capabilities = new(1, 1) { WearLookProtocol = 1 } };

        var status = await new WebSyncClient(api, store).SynchronizeAsync(default);

        Assert.Equal(SyncStatus.CompatibilityRequired, status);
        Assert.Empty(api.Requests);
    }

    [Fact]
    public async Task ReloadedDirectUndoUsesOriginalSourceAndAllowsPlannedOfflineRewear()
    {
        var (store, state) = await Setup();
        await state.RecordWearTodayAsync("W001", true, default);
        var source = Assert.Single((await store.ReadAsync(default)).Outbox).OperationId;
        var reopened = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store), clientDateProvider: new FakeClientDateProvider());
        await reopened.RecordWearTodayAsync("W001", false, default);
        var saved = await store.ReadAsync(default);
        var undo = Assert.Single(saved.Outbox, o => o.Kind == SyncOperationKind.UndoWear);
        Assert.Equal(source, JsonSerializer.Deserialize<WearUndoSnapshot>(undo.PayloadJson, JsonSerializerOptions.Web)!.OriginalOperationId);
        Assert.Empty(saved.WearHistory);
        Assert.Null(saved.Garments["W001"].Laundry);
        Assert.True((await reopened.RecordWearTodayAsync("W001", true, default)).Changed);
        Assert.NotEqual(source, reopened.Local.Outbox.Last().OperationId);
        Assert.Equal(2, reopened.Local.Outbox.Last().BaseVersion);
    }

    internal static async Task<(FakeLocalWardrobeStore Store, PwaWardrobeState State)> Setup()
    {
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(WebFixtures.EditingWardrobe(), default);
        return (store, new(store, new(new FakeWardrobeApiClient(), store), clientDateProvider: new FakeClientDateProvider()));
    }
}
