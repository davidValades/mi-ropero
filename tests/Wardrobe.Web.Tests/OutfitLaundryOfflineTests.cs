using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class OutfitLaundryOfflineTests
{
    [Fact]
    public async Task LaundryBasketKeepsActiveHoldsAndManualLaundryButHidesExpiredHolds()
    {
        var (store, state, clock) = await Setup();
        await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        var current = await store.ReadAsync(default);
        var expiredHoldId = Guid.NewGuid();
        var garments = new Dictionary<string, GarmentSnapshot>(current.Garments)
        {
            ["W002"] = current.Garments["W002"] with { Availability = Availability.Laundry, Laundry = null },
            ["W003"] = current.Garments["W003"] with
            {
                Availability = Availability.Laundry,
                Laundry = new(expiredHoldId, expiredHoldId, clock.Now.AddHours(-96), clock.Now)
            }
        };
        await store.SaveSnapshotAsync(current with { Garments = garments }, default);
        await state.LoadAsync(default);

        var basket = state.GetLaundryBasket();

        Assert.Equal(["W001", "W002"], basket.Select(entry => entry.Garment.Id));
        Assert.NotNull(basket[0].AvailableAtUtc);
        Assert.Null(basket[1].AvailableAtUtc);
    }

    [Fact]
    public async Task RewearPlansNewSourceWithoutReusingTheOldUndo()
    {
        var (store, state, _) = await Setup();
        var first = await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        await state.UndoOutfitWearAsync(first, default);
        var replacement = await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        var after = await store.ReadAsync(default);
        Assert.Equal(new long[] { 0, 1, 2 }, after.Outbox.Select(o => o.BaseVersion));
        Assert.NotEqual(first.LookId, replacement.LookId);
        Assert.Equal(replacement.Changes[0].OperationId, after.Garments["W001"].Laundry!.SourceWearOperationId);
        Assert.Single(after.WearHistory);
        await state.UndoOutfitWearAsync(first, default);
        Assert.Equal(after.Outbox.Select(o => o.OperationId), state.Local.Outbox.Select(o => o.OperationId));
        Assert.Equal(replacement.Changes[0].OperationId, state.Local.Garments["W001"].Laundry!.SourceWearOperationId);
    }

    [Fact]
    public async Task ExistingEditorSeesExpiredCandidatesWithoutCatalogReload()
    {
        var (store, _, clock) = await Setup();
        var catalog = await store.ReadAsync(default);
        var id = Guid.NewGuid();
        var garments = new Dictionary<string, GarmentSnapshot>(catalog.Garments);
        garments["W003"] = garments["W003"] with { Availability = Availability.Laundry,
            Laundry = new(id, id, clock.Now, clock.Now.AddHours(96)) };
        var editor = OutfitEditorSession.Create(catalog with { Garments = garments }, "W001", clock);
        Assert.DoesNotContain(editor.Composer!.EligibleCandidates(OutfitSlot.Footwear), i => i.Id == "W003");
        clock.Now = clock.Now.AddHours(96);
        Assert.Contains(editor.Composer.EligibleCandidates(OutfitSlot.Footwear), i => i.Id == "W003");
        Assert.Equal("W001", editor.Composer.AnchorId);
        Assert.Equal(Availability.Laundry, garments["W003"].Availability);
    }

    [Fact]
    public async Task ForegroundRefreshRestoresExpiredIntendedPieceAndKeepsDraftChoices()
    {
        var (store, _, clock) = await Setup();
        var catalog = await store.ReadAsync(default);
        var id = Guid.NewGuid();
        var garments = new Dictionary<string, GarmentSnapshot>(catalog.Garments);
        garments["W003"] = garments["W003"] with { Availability = Availability.Laundry,
            Laundry = new(id, id, clock.Now, clock.Now.AddHours(96)) };
        var editor = OutfitEditorSession.Open(catalog with { Garments = garments }, "O001", OutfitEditMode.Edit, clock);
        editor.Name = "Borrador conservado";
        editor.SelectVariationStyle(PaletteIntent.Accent);
        editor.Composer!.SetLocked(OutfitSlot.Bottoms, true);
        Assert.NotEmpty(editor.Issues);
        clock.Now = clock.Now.AddHours(96);
        editor.RefreshAvailability();
        Assert.Empty(editor.Issues);
        Assert.Equal("W003", editor.Composer!.Selected(OutfitSlot.Footwear)?.Id);
        Assert.Equal("Borrador conservado", editor.Name);
        Assert.True(editor.Composer.IsLocked(OutfitSlot.Bottoms));
        Assert.Equal(PaletteIntent.Accent, editor.VariationStyle);
        Assert.Null(editor.Composer.Selected(OutfitSlot.Outerwear));
    }

    [Fact]
    public async Task RecordingOutfitPersistsUsesAndHoldsInOneCas()
    {
        var (store, state, clock) = await Setup();
        var result = await state.RecordOutfitWearTodayAsync(["W001", "W003", "W007"], null, default);
        var saved = await store.ReadAsync(default);
        Assert.Equal(3, saved.WearHistory.Count);
        Assert.Equal(3, saved.Outbox.Count);
        Assert.Null(saved.Garments["W002"].Laundry);
        foreach (var change in result.Changes)
        {
            var item = saved.Garments[change.ItemId];
            if (change.ItemId == "W001")
            {
                Assert.Equal(Availability.Laundry, item.Availability);
                Assert.Equal(change.OperationId, item.Laundry!.Id);
                Assert.Equal(new DateTimeOffset(2026, 10, 9, 12, 0, 0, TimeSpan.Zero), item.Laundry.AvailableAtUtc);
            }
            else
            {
                Assert.Equal(Availability.Available, item.Availability);
                Assert.Null(item.Laundry);
            }
            var operation = Assert.Single(saved.Outbox, o => o.OperationId == change.OperationId);
            Assert.Equal(SyncOperationKind.WearWithLaundry, operation.Kind);
            var payload = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(operation.PayloadJson, JsonSerializerOptions.Web)!;
            Assert.Equal(change.ItemId == "W001", payload.HasTimedLaundryHold);
            Assert.Equal(clock.Now, payload.StartedAtUtc);
            Assert.Equal(saved.Outbox.Select(o => o.OperationId).OrderBy(id => id.ToString("N"), StringComparer.Ordinal), payload.GroupOperationIds);
        }
    }

    [Fact]
    public async Task AlreadyRecordedDoesNotRestartLaundry()
    {
        var (store, state, clock) = await Setup();
        await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        var original = (await store.ReadAsync(default)).Garments["W001"].Laundry;
        clock.Now = clock.Now.AddHours(1);
        var result = await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        Assert.Empty(result.Changes);
        Assert.Equal(1, result.AlreadyRecorded);
        Assert.Equal(original, (await store.ReadAsync(default)).Garments["W001"].Laundry);
    }

    [Fact]
    public async Task OfflineReloadAndExpiry()
    {
        var (store, state, clock) = await Setup();
        await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        var queued = (await store.ReadAsync(default)).Outbox.Select(o => o.OperationId).ToArray();
        var reopened = new PwaWardrobeState(store, new(new FakeWardrobeApiClient().Offline(), store), clock);
        await reopened.LoadAsync(default);
        Assert.Equal(Availability.Laundry, Assert.Single(reopened.VisibleGarments, i => i.Id == "W001").Availability);
        clock.Now = clock.Now.AddHours(96);
        await reopened.LoadAsync(default);
        Assert.Equal(Availability.Available, Assert.Single(reopened.VisibleGarments, i => i.Id == "W001").Availability);
        Assert.Equal(queued, (await store.ReadAsync(default)).Outbox.Select(o => o.OperationId));
        Assert.Equal(Availability.Laundry, (await store.ReadAsync(default)).Garments["W001"].Availability);
    }

    [Fact]
    public async Task UndoPreservesNewerHold()
    {
        var (store, state, clock) = await Setup();
        var result = await state.RecordOutfitWearTodayAsync(["W001", "W002"], null, default);
        var current = await store.ReadAsync(default);
        var source = Guid.NewGuid();
        var later = new LaundryHold(source, source, clock.Now.AddHours(1), clock.Now.AddHours(97));
        var items = current.Garments.ToDictionary(p => p.Key, p => p.Value);
        items["W001"] = items["W001"] with { Laundry = later };
        await store.SaveSnapshotAsync(current with { Garments = items }, default);
        await state.UndoOutfitWearAsync(result, default);
        var after = await store.ReadAsync(default);
        Assert.Equal(later, after.Garments["W001"].Laundry);
        Assert.Equal(Availability.Laundry, after.Garments["W001"].Availability);
        Assert.Null(after.Garments["W002"].Laundry);
        Assert.Equal(Availability.Available, after.Garments["W002"].Availability);
    }

    [Fact]
    public async Task AuthoritativeRejectionRestoresWholeGroup()
    {
        var (store, state, _) = await Setup();
        var baseline = await store.ReadAsync(default);
        await state.RecordOutfitWearTodayAsync(["W001", "W002"], null, default);
        var current = await store.ReadAsync(default);
        var receipts = current.Outbox.Select(o => new SyncOperationReceipt(o.OperationId, SyncApplyStatus.Rejected, 0, "laundry_target_changed")).ToArray();
        var changes = new[] { "W001", "W002" }.Select((id, index) => new SyncChange(index + 1, SyncEntityKind.Garment, id,
            SyncOperationKind.Upsert, 1, DateTimeOffset.UtcNow, JsonSerializer.Serialize(baseline.Garments[id], JsonSerializerOptions.Web))).ToArray();
        await ((ILocalWardrobeStore)store).ApplyAuthoritativeRemoteAsync(receipts, new(2, changes), default);
        var after = await store.ReadAsync(default);
        Assert.Empty(after.WearHistory);
        Assert.Empty(after.Outbox);
        Assert.Equal(2, after.ChangeReviews.Count);
        Assert.Null(after.Garments["W001"].Laundry);
        Assert.Null(after.Garments["W002"].Laundry);
    }

    [Fact]
    public async Task OldApiLeavesIntentPending()
    {
        var (store, state, _) = await Setup();
        await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        var before = (await store.ReadAsync(default)).Outbox.Select(o => o.OperationId).ToArray();
        var sync = new WebSyncClient(new OldApi(), store);
        var result = await sync.SynchronizeWithReceiptsAsync(default);
        Assert.Equal("CompatibilityRequired", result.Status.ToString());
        Assert.Empty(result.Receipts);
        Assert.Equal(before, (await store.ReadAsync(default)).Outbox.Select(o => o.OperationId));
    }

    private sealed class OldApi : IWardrobeApiClient
    {
        public Task<SyncCapabilities> GetCapabilitiesAsync(CancellationToken ct) => Task.FromResult(new SyncCapabilities(1, 0));
        public Task<IReadOnlyList<SyncOperationReceipt>> PushAsync(SyncPushRequest request, CancellationToken ct) =>
            throw new InvalidOperationException("An old API must never receive a timed-laundry operation.");
        public Task<SyncPullResponse> PullAsync(long revision, CancellationToken ct) => Task.FromResult(new SyncPullResponse(revision, []));
    }

    [Fact]
    public async Task EarlyReleaseIsExplicitAndSourceBound()
    {
        var (store, state, _) = await Setup();
        await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        var held = (await store.ReadAsync(default)).Garments["W001"].Laundry!;
        var method = typeof(PwaWardrobeState).GetMethod("ReleaseLaundryAsync");
        Assert.NotNull(method);
        await (Task)method.Invoke(state, ["W001", held.Id, CancellationToken.None])!;
        var saved = await store.ReadAsync(default);
        Assert.Null(saved.Garments["W001"].Laundry);
        Assert.Equal(Availability.Available, saved.Garments["W001"].Availability);
        var release = Assert.Single(saved.Outbox, o => o.Kind == SyncOperationKind.SetLaundryAvailability);
        var sourcePayload = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(saved.Outbox.Single(o => o.Kind == SyncOperationKind.WearWithLaundry).PayloadJson, JsonSerializerOptions.Web)!;
        Assert.Equal(sourcePayload.GarmentBaseVersion + 1, release.BaseVersion);
        Assert.True(release.ClientChangedAtUtc > saved.Outbox.Single(o => o.Kind == SyncOperationKind.WearWithLaundry).ClientChangedAtUtc);
        Assert.Equal(held.Id, JsonSerializer.Deserialize<SetLaundryAvailabilitySnapshot>(release.PayloadJson, JsonSerializerOptions.Web)!.ExpectedHoldId);
    }

    [Fact]
    public async Task RejectedUndoRestoresAuthoritativeHoldBelowCursor()
    {
        var (store, state, clock) = await Setup();
        var result = await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        var pending = await store.ReadAsync(default);
        var source = pending.Outbox.Single();
        var garment = pending.Garments["W001"] with { Version = 2 };
        var wear = pending.WearHistory.Single() with { Version = 1 };
        var remote = new SyncPullResponse(2, [
            new(1, SyncEntityKind.Wear, source.EntityId, SyncOperationKind.Upsert, 1, clock.Now, JsonSerializer.Serialize(wear, JsonSerializerOptions.Web)),
            new(2, SyncEntityKind.Garment, "W001", SyncOperationKind.Upsert, 2, clock.Now, JsonSerializer.Serialize(garment, JsonSerializerOptions.Web))]);
        await store.ApplyRemoteAsync([new(source.OperationId, SyncApplyStatus.Applied, 1, null)], remote, default);
        await state.UndoOutfitWearAsync(result, default);
        Assert.Null((await store.ReadAsync(default)).Garments["W001"].Laundry);
        var undo = (await store.ReadAsync(default)).Outbox.Single();
        await ((ILocalWardrobeStore)store).ApplyAuthoritativeRemoteAsync([new(undo.OperationId, SyncApplyStatus.Rejected, 0, "undo_target_changed")], remote, default);
        Assert.Equal(garment.Laundry, (await store.ReadAsync(default)).Garments["W001"].Laundry);
    }

    [Fact]
    public async Task BlockedCandidatesStayOutUntilDeadline()
    {
        var (store, state, clock) = await Setup();
        await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        await state.SelectBaseAsync("W002", default);
        Assert.DoesNotContain(state.Composer!.EligibleCandidates(OutfitSlot.Base), i => i.Id == "W001");
        clock.Now = clock.Now.AddHours(96).AddTicks(-1);
        await state.LoadAsync(default);
        Assert.DoesNotContain(state.Composer!.EligibleCandidates(OutfitSlot.Base), i => i.Id == "W001");
        clock.Now = clock.Now.AddTicks(1);
        await state.LoadAsync(default);
        Assert.Contains(state.Composer!.EligibleCandidates(OutfitSlot.Base), i => i.Id == "W001");
        Assert.Equal(Availability.Laundry, (await store.ReadAsync(default)).Garments["W001"].Availability);
    }

    [Fact]
    public async Task EditingHeldAvailabilityUsesExplicitOperation()
    {
        var (store, state, _) = await Setup();
        await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        var held = (await store.ReadAsync(default)).Garments["W001"];
        var session = GarmentEditorSession.Open(held);
        session.Update(session.Values with { Availability = Availability.Repair, Brand = "Marca corregida" });
        await state.SaveGarmentAsync(session, default);
        var saved = await store.ReadAsync(default);
        Assert.Equal(Availability.Repair, saved.Garments["W001"].Availability);
        Assert.Null(saved.Garments["W001"].Laundry);
        var metadata = saved.Outbox.Single(o => o.EntityKind == SyncEntityKind.Garment && o.Kind == SyncOperationKind.Upsert);
        var snapshot = JsonSerializer.Deserialize<GarmentSnapshot>(metadata.PayloadJson, JsonSerializerOptions.Web)!;
        Assert.Equal(held.Laundry, snapshot.Laundry);
        Assert.Equal(Availability.Laundry, snapshot.Availability);
        var transition = saved.Outbox.Single(o => o.Kind == SyncOperationKind.SetLaundryAvailability);
        Assert.Equal(held.Version + 2, transition.BaseVersion);
        Assert.True(transition.ClientChangedAtUtc > metadata.ClientChangedAtUtc);
    }

    [Fact]
    public async Task PendingLegacyMetadataDoesNotHideRemoteLaundry()
    {
        var (store, _, clock) = await Setup();
        var original = await store.ReadAsync(default);
        var item = original.Garments["W001"];
        var operation = new SyncOperation(Guid.NewGuid(), original.DeviceId!.Value, SyncEntityKind.Garment, item.Id,
            SyncOperationKind.Upsert, item.Version, clock.Now, JsonSerializer.Serialize(item with { Brand = "Edición antigua" }, JsonSerializerOptions.Web));
        var source = Guid.NewGuid();
        var remote = item with { Version = 2, Availability = Availability.Laundry,
            Laundry = new(source, source, clock.Now, clock.Now.AddHours(96)) };
        var next = LocalWardrobeState.ApplyRemote(original with { Outbox = [operation] }, [],
            new(2, [new(2, SyncEntityKind.Garment, item.Id, SyncOperationKind.Upsert, 2, clock.Now, JsonSerializer.Serialize(remote, JsonSerializerOptions.Web))]));
        Assert.Equal("Edición antigua", next.Garments[item.Id].Brand);
        Assert.Equal(remote.Laundry, next.Garments[item.Id].Laundry);
        Assert.Equal(Availability.Laundry, next.Garments[item.Id].Availability);
        Assert.Single(next.Outbox);
    }

    [Fact]
    public async Task QueuedMetadataPrecedesTheOutfitGarmentVersion()
    {
        var (store, state, _) = await Setup();
        var session = GarmentEditorSession.Open(state.Local.Garments["W001"]);
        session.Update(session.Values with { Brand = "Corrección sin conexión" });
        await state.SaveGarmentAsync(session, default);
        await state.RecordOutfitWearTodayAsync(["W001", "W002"], null, default);
        var saved = await store.ReadAsync(default);
        var group = saved.Outbox.Where(o => o.Kind == SyncOperationKind.WearWithLaundry)
            .Select(o => JsonSerializer.Deserialize<WearWithLaundrySnapshot>(o.PayloadJson, JsonSerializerOptions.Web)!).ToArray();
        Assert.Equal(1, group.Single(p => p.Wear.ItemId == "W001").GarmentBaseVersion);
        Assert.Equal(0, group.Single(p => p.Wear.ItemId == "W002").GarmentBaseVersion);
        Assert.Equal("Corrección sin conexión", saved.Garments["W001"].Brand);
        Assert.Equal(Availability.Laundry, saved.Garments["W001"].Availability);
    }

    [Fact]
    public async Task ExpiredPendingLaundryCanStartANewOfflineWearWithoutExtendingTheOldHold()
    {
        var (store, state, clock) = await Setup();
        var first = await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        var oldHold = (await store.ReadAsync(default)).Garments["W001"].Laundry!;
        clock.Now = clock.Now.AddHours(96);
        var dates = new FakeClientDateProvider { Today = new(2026, 10, 9) };
        var reopened = new PwaWardrobeState(store, new(new FakeWardrobeApiClient().Offline(), store), clock, dates);
        await reopened.LoadAsync(default);
        var second = await reopened.RecordOutfitWearTodayAsync(["W001"], null, default);
        var saved = await store.ReadAsync(default);
        Assert.Equal(second.Changes.Single().OperationId, saved.Garments["W001"].Laundry!.Id);
        Assert.NotEqual(first.Changes.Single().OperationId, saved.Garments["W001"].Laundry!.Id);
        Assert.Equal(new DateTimeOffset(2026, 10, 13, 12, 0, 0, TimeSpan.Zero), saved.Garments["W001"].Laundry!.AvailableAtUtc);
        var originalPayload = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(saved.Outbox.Single(o => o.OperationId == first.Changes.Single().OperationId).PayloadJson, JsonSerializerOptions.Web)!;
        Assert.Equal(oldHold.AvailableAtUtc, originalPayload.AvailableAtUtc);
        var newPayload = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(saved.Outbox.Single(o => o.OperationId == second.Changes.Single().OperationId).PayloadJson, JsonSerializerOptions.Web)!;
        Assert.Equal(1, newPayload.GarmentBaseVersion);
        Assert.Equal(Availability.Laundry, reopened.VisibleGarments.Single(i => i.Id == "W001").Availability);
    }

    [Fact]
    public async Task ExpiredServerHoldQueuesTheReconciledGarmentVersion()
    {
        var (store, state, clock) = await Setup();
        var original = await store.ReadAsync(default);
        var source = Guid.NewGuid();
        var items = original.Garments.ToDictionary(p => p.Key, p => p.Value);
        items["W001"] = items["W001"] with { Version = 2, Availability = Availability.Laundry,
            Laundry = new(source, source, clock.Now.AddHours(-96), clock.Now) };
        await store.SaveSnapshotAsync(original with { Garments = items }, default);
        await state.LoadAsync(default);
        var result = await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        var saved = await store.ReadAsync(default);
        var queued = Assert.Single(saved.Outbox);
        var payload = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(queued.PayloadJson, JsonSerializerOptions.Web)!;
        Assert.Equal(3, payload.GarmentBaseVersion);
        Assert.Equal(result.Changes.Single().OperationId, saved.Garments["W001"].Laundry!.Id);
    }

    private static async Task<(FakeLocalWardrobeStore, PwaWardrobeState, TodayClock)> Setup()
    {
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(WebFixtures.EditingWardrobe(), default);
        var clock = new TodayClock();
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient().Offline(), store), clock, new FakeClientDateProvider());
        await state.LoadAsync(default);
        return (store, state, clock);
    }
}
