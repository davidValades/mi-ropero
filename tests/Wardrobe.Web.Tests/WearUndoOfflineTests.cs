using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class WearUndoOfflineTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task DeviceReplacementDuringCasCannotRecordIntoAnotherIdentity()
    {
        var (inner, _, date) = await Setup();
        var store = new ContendedLocalWardrobeStore(inner, async () =>
        {
            var current = await inner.ReadAsync(default);
            await inner.SaveSnapshotAsync(current with { DeviceId = Guid.NewGuid() }, default);
        });
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store), clientDateProvider: date);
        await state.LoadAsync(default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => state.RecordOutfitWearTodayAsync(["W001", "W002"], null, default));
        Assert.Single(store.Attempts);
        Assert.Empty((await inner.ReadAsync(default)).WearHistory);
        Assert.Empty((await inner.ReadAsync(default)).Outbox);
    }

    [Fact]
    public async Task PendingLaterDeleteIsNotAuthoritativeAbsenceOfRemoteWear()
    {
        var (store, _, date) = await Setup();
        var state = new PwaWardrobeState(store, new(new ReceiptApi(), store), clientDateProvider: date);
        var result = await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        await state.UndoOutfitWearAsync(result, default);
        await state.SynchronizeAsync(default);
        Assert.Equal(WearUndoPhase.Confirmed, state.GetOutfitWearUndoStatus(result).Phase);
        var remote = new WearSnapshot("W001", new(2026, 10, 6), false, 3);
        await store.ApplyRemoteAsync([], new(3, [new(3, SyncEntityKind.Wear, "W001|2026-10-06", SyncOperationKind.Upsert, 3,
            DateTimeOffset.UtcNow, JsonSerializer.Serialize(remote, Json))]), default);
        var before = store.RawJson;
        await Assert.ThrowsAsync<InvalidOperationException>(() => state.RecordWearTodayAsync("W001", false, default));
        Assert.Equal(before, store.RawJson);
        await state.LoadAsync(default);
        Assert.Equal(3, Assert.Single((await store.ReadAsync(default)).WearHistory).Version);
        Assert.NotEqual(WearUndoPhase.Confirmed, state.GetOutfitWearUndoStatus(result).Phase);
    }

    [Fact]
    public async Task FailedLocalReceiptApplicationPreservesQueueAndDoesNotPublishEvidence()
    {
        var (store, state, _) = await Setup();
        var result = await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        await state.UndoOutfitWearAsync(result, default);
        var before = store.RawJson;
        store.FailWrites = true;
        var sync = await new WebSyncClient(new ReceiptApi(), store).SynchronizeWithReceiptsAsync(default);
        Assert.Equal(SyncStatus.Failed, sync.Status);
        Assert.Empty(sync.Receipts);
        Assert.Equal(before, store.RawJson);
    }

    [Fact]
    public async Task CancellationBeforeUndoDoesNotWriteAnyPiece()
    {
        var (store, state, _) = await Setup();
        var receipt = await state.RecordOutfitWearTodayAsync(["W001", "W002"], null, default);
        var before = store.RawJson;
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => state.UndoOutfitWearAsync(receipt, cancel.Token));
        Assert.Equal(before, store.RawJson);
    }

    [Fact]
    public async Task PendingAndDurablyAcceptedUndoHaveDifferentStatus()
    {
        var (store, _, date) = await Setup();
        var api = new ReceiptApi();
        var state = new PwaWardrobeState(store, new(api, store), clientDateProvider: date);
        var result = await state.RecordOutfitWearTodayAsync(["W001", "W002"], null, default);
        await state.UndoOutfitWearAsync(result, default);
        Assert.Equal(WearUndoPhase.Pending, state.GetOutfitWearUndoStatus(result).Phase);
        Assert.Equal(SyncStatus.Synchronized, await state.SynchronizeAsync(default));
        var status = state.GetOutfitWearUndoStatus(result);
        Assert.Equal(WearUndoPhase.Confirmed, status.Phase);
        Assert.Equal(2, status.ConfirmedCount);
        Assert.Empty(status.PreservedItemIds);
        await state.UndoOutfitWearAsync(result, default);
        Assert.Empty((await store.ReadAsync(default)).Outbox);
    }

    [Fact]
    public async Task PartialRejectionAndOldApiNeverClaimFullUndoOrFallbackToDelete()
    {
        var (store, _, date) = await Setup();
        var api = new ReceiptApi { RejectItem = "W002", RejectReason = "invalid_operation" };
        var state = new PwaWardrobeState(store, new(api, store), clientDateProvider: date);
        var result = await state.RecordOutfitWearTodayAsync(["W001", "W002", "W003"], null, default);
        await state.UndoOutfitWearAsync(result, default);
        await state.SynchronizeAsync(default);
        var status = state.GetOutfitWearUndoStatus(result);
        Assert.Equal(WearUndoPhase.NeedsReview, status.Phase);
        Assert.Equal(2, status.ConfirmedCount);
        Assert.Equal(new[] { "W002" }, status.PreservedItemIds);
        Assert.Equal("W002", Assert.Single((await store.ReadAsync(default)).WearHistory).ItemId);
        Assert.All(api.Submitted.Where(o => o.Kind is not (SyncOperationKind.Upsert or SyncOperationKind.WearWithLaundry)), o => Assert.Equal(SyncOperationKind.UndoWear, o.Kind));
        var rejected = Assert.Single((await store.ReadAsync(default)).ChangeReviews);
        await state.DiscardReviewAsync(rejected.OperationId, default);
        Assert.Equal(WearUndoPhase.NeedsReview, state.GetOutfitWearUndoStatus(result).Phase);
        await state.UndoOutfitWearAsync(result, default);
        Assert.Empty((await store.ReadAsync(default)).Outbox);
    }

    [Fact]
    public async Task AbsenceOfQueueIsNotProofAndIdentityChangeClearsPositiveEvidence()
    {
        var (store, _, date) = await Setup();
        var state = new PwaWardrobeState(store, new(new ReceiptApi(), store), clientDateProvider: date);
        var result = await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        await state.UndoOutfitWearAsync(result, default);
        var saved = await store.ReadAsync(default);
        await store.SaveSnapshotAsync(saved with { Outbox = [] }, default);
        await state.LoadAsync(default);
        Assert.Equal(WearUndoPhase.Unknown, state.GetOutfitWearUndoStatus(result).Phase);
        await store.SaveSnapshotAsync(saved, default);
        await state.SynchronizeAsync(default);
        Assert.Equal(WearUndoPhase.Confirmed, state.GetOutfitWearUndoStatus(result).Phase);
        await store.ClearForSignOutAsync(default);
        await state.LoadAsync(default);
        Assert.Equal(WearUndoPhase.Unknown, state.GetOutfitWearUndoStatus(result).Phase);
        await store.SaveSnapshotAsync(saved with { Outbox = [] }, default);
        await state.LoadAsync(default);
        Assert.Equal(WearUndoPhase.Unknown, state.GetOutfitWearUndoStatus(result).Phase);
    }

    [Fact]
    public async Task ReceiptsAreExposedOnlyAfterDurableLocalApplication()
    {
        var (store, state, _) = await Setup();
        await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        var result = await new WebSyncClient(new ReceiptApi(), store).SynchronizeWithReceiptsAsync(default);
        Assert.Single(result.Receipts);
        Assert.Empty((await store.ReadAsync(default)).Outbox);
        Assert.Single((await store.ReadAsync(default)).WearHistory);
    }

    private sealed class ReceiptApi : IWardrobeApiClient
    {
        public Task<SyncCapabilities> GetCapabilitiesAsync(CancellationToken ct) => Task.FromResult(new SyncCapabilities(WearUndoProtocol: 1, OutfitLaundryProtocol: 2) { WearLookProtocol = 1 });
        private readonly List<SyncChange> _changes = [];
        public List<SyncOperation> Submitted { get; } = [];
        public string? RejectItem { get; init; }
        public string RejectReason { get; init; } = "undo_target_changed";
        public Task<IReadOnlyList<SyncOperationReceipt>> PushAsync(SyncPushRequest request, CancellationToken ct)
        {
            var receipts = new List<SyncOperationReceipt>();
            foreach (var op in request.Operations)
            {
                Submitted.Add(op);
                if (op.Kind == SyncOperationKind.UndoWear && op.EntityId.StartsWith(RejectItem + "|", StringComparison.Ordinal))
                { receipts.Add(new(op.OperationId, SyncApplyStatus.Rejected, 0, RejectReason)); continue; }
                var version = _changes.Count(c => c.EntityId == op.EntityId) + 1;
                var wear = op.Kind == SyncOperationKind.UndoWear
                    ? new WearSnapshot(op.EntityId.Split('|')[0], new(2026, 10, 6), true, version)
                    : WearOperationPayload.Read(op.Kind, op.EntityId, op.PayloadJson, version);
                _changes.Add(new(_changes.Count + 1, SyncEntityKind.Wear, op.EntityId,
                    op.Kind == SyncOperationKind.UndoWear ? SyncOperationKind.Delete : SyncOperationKind.Upsert, version, op.ClientChangedAtUtc, JsonSerializer.Serialize(wear, Json)));
                receipts.Add(new(op.OperationId, SyncApplyStatus.Applied, _changes.Count, null));
            }
            return Task.FromResult<IReadOnlyList<SyncOperationReceipt>>(receipts);
        }
        public Task<SyncPullResponse> PullAsync(long cursor, CancellationToken ct) => Task.FromResult(new SyncPullResponse(_changes.Count, _changes.Where(c => c.ServerRevision > cursor).ToArray()));
    }

    [Fact]
    public async Task OfflineUndoReferencesOnlyAddedPiecesAndRetainsOriginalDay()
    {
        var (store, state, date) = await Setup();
        await state.RecordWearTodayAsync("W001", true, default);
        var receipt = await state.RecordOutfitWearTodayAsync(["W001", "W002"], null, default);
        var original = (await store.ReadAsync(default)).Outbox.Single(o => o.EntityId == "W002|2026-10-06");
        date.Today = new(2026, 10, 7);
        await state.UndoOutfitWearAsync(receipt, default);
        var saved = await store.ReadAsync(default);
        var undo = Assert.Single(saved.Outbox, o => o.Kind == SyncOperationKind.UndoWear);
        var payload = JsonSerializer.Deserialize<WearUndoSnapshot>(undo.PayloadJson, Json)!;
        Assert.Equal("W002", payload.ItemId);
        Assert.Equal(new DateOnly(2026, 10, 6), payload.Date);
        Assert.Equal(original.OperationId, payload.OriginalOperationId);
        Assert.Equal("W001", Assert.Single(saved.WearHistory).ItemId);
        Assert.True(undo.ClientChangedAtUtc > original.ClientChangedAtUtc);
        await state.UndoOutfitWearAsync(receipt, default);
        Assert.Equal(undo.OperationId, Assert.Single((await store.ReadAsync(default)).Outbox, o => o.Kind == SyncOperationKind.UndoWear).OperationId);
    }

    [Fact]
    public async Task DiscardedRejectedSourceStillUsesItsOriginalReferenceNotAnEstimatedVersion()
    {
        var (store, state, _) = await Setup();
        var receipt = await state.RecordOutfitWearTodayAsync(["W002"], null, default);
        var original = Assert.Single((await store.ReadAsync(default)).Outbox);
        var remote = new WearSnapshot("W002", new(2026, 10, 6), false, 1);
        await ((ILocalWardrobeStore)store).ApplyAuthoritativeRemoteAsync([new(original.OperationId, SyncApplyStatus.Rejected, 0, "conflict_lost")],
            new(1, [new(1, SyncEntityKind.Wear, original.EntityId, SyncOperationKind.Upsert, 1, original.ClientChangedAtUtc, JsonSerializer.Serialize(remote, Json))]), default);
        await state.DiscardReviewAsync(original.OperationId, default);
        await state.UndoOutfitWearAsync(receipt, default);
        var undo = Assert.Single((await store.ReadAsync(default)).Outbox);
        Assert.Equal(SyncOperationKind.UndoWear, undo.Kind);
        Assert.Equal(original.OperationId, JsonSerializer.Deserialize<WearUndoSnapshot>(undo.PayloadJson, Json)!.OriginalOperationId);
    }

    [Fact]
    public async Task RejectedUndoRestoresRemoteAndExplicitResendNeverTurnsIntoDelete()
    {
        var (store, state, _) = await Setup();
        var source = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var undo = Undo(store, source);
        await store.EnqueueAsync(undo, default);
        var projected = LocalWardrobeState.ApplyRemote(await store.ReadAsync(default), [], new(0, []));
        Assert.Empty(projected.WearHistory);
        await store.SaveSnapshotAsync(projected, default);
        var remote = new WearSnapshot("W002", new(2026, 10, 6), false, 3);
        await ((ILocalWardrobeStore)store).ApplyAuthoritativeRemoteAsync([new(undo.OperationId, SyncApplyStatus.Rejected, 0, "undo_target_changed")],
            new(3, [new(3, SyncEntityKind.Wear, undo.EntityId, SyncOperationKind.Upsert, 3, undo.ClientChangedAtUtc, JsonSerializer.Serialize(remote, Json))]), default);
        Assert.Equal(3, Assert.Single((await store.ReadAsync(default)).WearHistory).Version);
        var snapshot = await store.ReadAsync(default);
        await store.SaveSnapshotAsync(snapshot with { Garments = snapshot.Garments.ToDictionary(p => p.Key, p => p.Value with { Availability = Availability.Laundry }) }, default);
        await state.ResendReviewAsync(undo.OperationId, null, default);
        var resent = Assert.Single((await store.ReadAsync(default)).Outbox);
        Assert.NotEqual(undo.OperationId, resent.OperationId);
        Assert.Equal(SyncOperationKind.UndoWear, resent.Kind);
        Assert.Equal(source, JsonSerializer.Deserialize<WearUndoSnapshot>(resent.PayloadJson, Json)!.OriginalOperationId);
    }

    [Fact]
    public async Task MissingRemoteUndoReviewCanBeDiscardedWithoutDeserializingItAsAnActiveWear()
    {
        var (store, state, _) = await Setup();
        var undo = Undo(store, Guid.NewGuid());
        await store.EnqueueAsync(undo, default);
        await ((ILocalWardrobeStore)store).ApplyAuthoritativeRemoteAsync([new(undo.OperationId, SyncApplyStatus.Rejected, 0, "undo_source_not_accepted")], new(0, []), default);
        Assert.True(Assert.Single((await store.ReadAsync(default)).ChangeReviews).RemoteAbsenceConfirmed);
        await state.DiscardReviewAsync(undo.OperationId, default);
        Assert.Empty((await store.ReadAsync(default)).WearHistory);
        Assert.Empty((await store.ReadAsync(default)).Outbox);
    }

    [Fact]
    public async Task FailedUndoWriteDoesNotProjectHalfTheOutfit()
    {
        var (store, state, _) = await Setup();
        var receipt = await state.RecordOutfitWearTodayAsync(["W001", "W002"], null, default);
        var before = store.RawJson;
        store.FailWrites = true;
        await Assert.ThrowsAsync<IOException>(() => state.UndoOutfitWearAsync(receipt, default));
        Assert.Equal(before, store.RawJson);
        Assert.Equal(2, state.Local.WearHistory.Count);
    }

    private static SyncOperation Undo(FakeLocalWardrobeStore store, Guid source) => new(Guid.NewGuid(), WebFixtures.EditingWardrobe().DeviceId!.Value,
        SyncEntityKind.Wear, "W002|2026-10-06", SyncOperationKind.UndoWear, 1, new(2026, 10, 6, 12, 0, 0, TimeSpan.Zero),
        JsonSerializer.Serialize(new WearUndoSnapshot("W002", new(2026, 10, 6), source), Json));
    private static async Task<(FakeLocalWardrobeStore Store, PwaWardrobeState State, FakeClientDateProvider Date)> Setup()
    {
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(WebFixtures.EditingWardrobe(), default);
        var date = new FakeClientDateProvider { Today = new(2026, 10, 6) };
        return (store, new(store, new(new FakeWardrobeApiClient().Offline(), store), clientDateProvider: date), date);
    }
}
