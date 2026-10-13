using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class OutfitWearLookTests
{
    [Fact]
    public async Task RemoteInvalidationThenSameDayRegistrationAndUndoNeverReprojectsOldHold()
    {
        var (store, state) = await GarmentWearLookTests.Setup();
        var original = await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        var queued = await store.ReadAsync(default);
        var oldOperation = queued.Outbox.Single();
        var available = queued.Garments["W001"] with { Version = 2, Availability = Availability.Available, Laundry = null };
        var remoteDeletion = new WearSnapshot("W001", original.Date, true, 2);
        await store.ApplyRemoteAsync([], new(2, [
            new(1, SyncEntityKind.Wear, oldOperation.EntityId, SyncOperationKind.Delete, 2, oldOperation.ClientChangedAtUtc,
                JsonSerializer.Serialize(remoteDeletion, JsonSerializerOptions.Web)),
            new(2, SyncEntityKind.Garment, "W001", SyncOperationKind.Upsert, 2, oldOperation.ClientChangedAtUtc,
                JsonSerializer.Serialize(available, JsonSerializerOptions.Web))]), default);
        var invalidated = await store.ReadAsync(default);
        Assert.False(invalidated.WearSources[oldOperation.EntityId].IsCurrent);
        Assert.Empty(invalidated.WearHistory);
        Assert.Null(invalidated.Garments["W001"].Laundry);
        Assert.Equal(oldOperation.OperationId, Assert.Single(invalidated.Outbox).OperationId);

        var replacement = await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        var newSource = Assert.Single(replacement.Changes).OperationId;
        Assert.NotEqual(oldOperation.OperationId, newSource);
        var registered = await store.ReadAsync(default);
        Assert.Equal(2, registered.Outbox.Count);
        Assert.Contains(registered.Outbox, o => o.OperationId == oldOperation.OperationId);
        Assert.Equal(newSource, registered.WearSources[oldOperation.EntityId].OperationId);
        Assert.Equal(2, Assert.Single(registered.WearHistory).Version);
        Assert.Equal(newSource, registered.Garments["W001"].Laundry!.Id);
        Assert.Equal(newSource, registered.Garments["W001"].Laundry!.SourceWearOperationId);
        Assert.Equal(Availability.Laundry, registered.Garments["W001"].Availability);

        await state.UndoOutfitWearAsync(replacement, default);
        var undone = await store.ReadAsync(default);
        Assert.Empty(undone.WearHistory);
        Assert.Null(undone.Garments["W001"].Laundry);
        Assert.Equal(Availability.Available, undone.Garments["W001"].Availability);
        Assert.Equal(newSource, JsonSerializer.Deserialize<WearUndoSnapshot>(
            Assert.Single(undone.Outbox, o => o.Kind == SyncOperationKind.UndoWear).PayloadJson, JsonSerializerOptions.Web)!.OriginalOperationId);
        var reprojected = LocalWardrobeState.ApplyRemote(undone, [], new(undone.Cursor, []));
        Assert.Empty(reprojected.WearHistory);
        Assert.Null(reprojected.Garments["W001"].Laundry);
        Assert.Equal(Availability.Available, reprojected.Garments["W001"].Availability);
    }

    [Fact]
    public async Task PendingSourcedWearCannotProjectWithAnotherDeviceProvenance()
    {
        var (store, state) = await GarmentWearLookTests.Setup();
        await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        var queued = await store.ReadAsync(default);
        var operation = queued.Outbox.Single();
        var sources = queued.WearSources.ToDictionary(p => p.Key, p => p.Value);
        sources[operation.EntityId] = sources[operation.EntityId] with { DeviceId = Guid.NewGuid() };
        var garments = queued.Garments.ToDictionary(p => p.Key, p => p.Value);
        garments["W001"] = garments["W001"] with { Availability = Availability.Available, Laundry = null };
        var projected = LocalWardrobeState.ApplyRemote(queued with { WearSources = sources, Garments = garments, WearHistory = [] }, [], new(queued.Cursor, []));
        Assert.Empty(projected.WearHistory);
        Assert.Null(projected.Garments["W001"].Laundry);
        Assert.Equal(Availability.Available, projected.Garments["W001"].Availability);
        Assert.Equal(operation, Assert.Single(projected.Outbox));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingProvenanceProjectsOnlyLegacyLooklessWear(bool hasLook)
    {
        var (store, state) = await GarmentWearLookTests.Setup();
        await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        var queued = await store.ReadAsync(default);
        var operation = queued.Outbox.Single();
        var envelope = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(operation.PayloadJson, JsonSerializerOptions.Web)!;
        if (!hasLook) operation = operation with { PayloadJson = JsonSerializer.Serialize(envelope with { Look = null }, JsonSerializerOptions.Web) };
        var garments = queued.Garments.ToDictionary(p => p.Key, p => p.Value);
        garments["W001"] = garments["W001"] with { Availability = Availability.Available, Laundry = null };
        var projected = LocalWardrobeState.ApplyRemote(queued with { WearSources = new Dictionary<string, WearSourceProvenance>(),
            Garments = garments, WearHistory = [], Outbox = [operation], WearLooks = [],
            WearLookVersions = new Dictionary<Guid, long>(), WearLookProjections = new Dictionary<Guid, WearLookProjection>() }, [], new(queued.Cursor, []));
        if (hasLook)
        {
            Assert.Empty(projected.WearHistory);
            Assert.Null(projected.Garments["W001"].Laundry);
            Assert.Equal(Availability.Available, projected.Garments["W001"].Availability);
        }
        else
        {
            Assert.Equal("W001", Assert.Single(projected.WearHistory).ItemId);
            Assert.Equal(operation.OperationId, projected.Garments["W001"].Laundry!.SourceWearOperationId);
            Assert.Equal(Availability.Laundry, projected.Garments["W001"].Availability);
            Assert.Empty(projected.WearLooks);
        }
        Assert.Empty(projected.WearSources);
        Assert.Equal(operation, Assert.Single(projected.Outbox));
    }

    [Fact]
    public async Task EveryNewMemberSharesOneImmutableLookAndRetryAddsNoHistory()
    {
        var (store, state) = await GarmentWearLookTests.Setup();
        var outfit = (await store.ReadAsync(default)).Outfits["O001"];
        var result = await state.RecordOutfitWearTodayAsync(["W002", "W001"], outfit, default);
        var saved = await store.ReadAsync(default);
        var envelopes = saved.Outbox.Select(o => JsonSerializer.Deserialize<WearWithLaundrySnapshot>(o.PayloadJson, JsonSerializerOptions.Web)!).ToArray();
        Assert.Equal(2, envelopes.Length);
        Assert.All(envelopes, e => {
            Assert.Equal(result.LookId, e.Look!.Id);
            Assert.Equal(new[] { "W002", "W001" }, e.Look.ItemIds);
            Assert.Equal(outfit.Name, e.Look.SourceOutfitName);
            Assert.Equal(2, e.GroupOperationIds.Count);
        });
        var retry = await state.RecordOutfitWearTodayAsync(["W002", "W001"], outfit, default);
        Assert.Null(retry.LookId);
        Assert.Empty(retry.Changes);
        Assert.Equal(2, retry.AlreadyRecorded);
        Assert.Single(state.GetWearLooks());
        var changed = saved.Outfits.ToDictionary(p => p.Key, p => p.Value);
        changed[outfit.Id] = outfit with { Name = "Renamed", ItemIds = ["W003"] };
        await store.SaveSnapshotAsync(saved with { Outfits = changed }, default);
        await state.LoadAsync(default);
        Assert.Equal(outfit.Name, Assert.Single(state.GetWearLooks()).SourceOutfitName);
        Assert.Equal(new[] { "W002", "W001" }, Assert.Single(state.GetWearLooks()).ItemIds);
    }

    [Fact]
    public async Task LegacyLooklessGroupCanSyncWithoutLookCapabilityAndCreatesNoHistory()
    {
        var (store, state) = await GarmentWearLookTests.Setup();
        await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        var saved = await store.ReadAsync(default);
        var op = saved.Outbox.Single();
        var envelope = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(op.PayloadJson, JsonSerializerOptions.Web)!;
        await store.SaveSnapshotAsync(saved with { WearLooks = [], WearLookProjections = new Dictionary<Guid, WearLookProjection>(),
            Outbox = [op with { PayloadJson = JsonSerializer.Serialize(envelope with { Look = null }, JsonSerializerOptions.Web) }] }, default);
        var api = new ScriptedWardrobeApiClient { Capabilities = new(1, 1) };
        Assert.Equal(SyncStatus.Synchronized, await new WebSyncClient(api, store).SynchronizeAsync(default));
        Assert.Empty((await store.ReadAsync(default)).WearLooks);
        Assert.Single(api.Requests);
    }

    [Fact]
    public async Task NormalizationRecoversPendingLookFromEnvelopeWithoutInventingSourceIds()
    {
        var (store, state) = await GarmentWearLookTests.Setup();
        await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        var saved = await store.ReadAsync(default);
        var normalized = (saved with { WearLooks = [], WearLookProjections = new Dictionary<Guid, WearLookProjection>(),
            WearLookVersions = new Dictionary<Guid, long>(), WearSources = new Dictionary<string, WearSourceProvenance>() }).Normalize();
        Assert.Equal("W001", Assert.Single(Assert.Single(normalized.WearLooks).ItemIds));
        Assert.Empty(normalized.WearSources);
        Assert.Equal(WearLookPhase.Pending, normalized.WearLookProjections.Values.Single().Phase);
        Assert.Equal(0, normalized.WearLookVersions[normalized.WearLooks.Single().Id]);
    }

    [Fact]
    public async Task RestartPersistsLookVersionsAndSourceForProtectedUndo()
    {
        var (store, state) = await GarmentWearLookTests.Setup();
        var result = await state.RecordOutfitWearTodayAsync(["W002", "W001"], null, default);
        var saved = await store.ReadAsync(default);
        var storage = new SerializedLocalStoreJavascript();
        await using (var writer = new IndexedDbWardrobeStore(storage)) await writer.SaveSnapshotAsync(saved, default);
        await using var reader = new IndexedDbWardrobeStore(storage);
        var reloaded = await reader.ReadAsync(default);
        Assert.Equal(new[] { "W002", "W001" }, Assert.Single(reloaded.WearLooks).ItemIds);
        Assert.Equal(result.Changes.Single(c => c.ItemId == "W001").OperationId, reloaded.WearSources["W001|2026-10-05"].OperationId);
        Assert.Equal(result.LookId, reloaded.WearSources["W001|2026-10-05"].LookId);
        Assert.Equal(WearLookPhase.Pending, reloaded.WearLookProjections[result.LookId!.Value].Phase);
    }

    [Fact]
    public async Task SequentialPendingUndosHideOnlyTheirCompletelyUndoneLook()
    {
        var (store, state) = await GarmentWearLookTests.Setup();
        await state.RecordOutfitWearTodayAsync(["W002", "W001"], null, default);
        Assert.Single(state.GetWearLooks());
        await state.RecordWearTodayAsync("W001", false, default);
        Assert.Single(state.GetWearLooks());
        await state.RecordWearTodayAsync("W002", false, default);
        Assert.Empty(state.GetWearLooks());
        Assert.Empty((await store.ReadAsync(default)).WearHistory);
    }

    [Fact]
    public async Task LaterRemoteWearPreventsOptimisticUndoEvenWhenOriginalIsPending()
    {
        var (store, state) = await GarmentWearLookTests.Setup();
        var result = await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        var operation = (await store.ReadAsync(default)).Outbox.Single();
        var remote = new WearSnapshot("W001", result.Date, false, 3);
        var current = await store.ReadAsync(default);
        var laterSource = Guid.NewGuid();
        var laterHold = new LaundryHold(laterSource, laterSource, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddHours(96));
        var laterGarment = current.Garments["W001"] with { Version = 4, Laundry = laterHold, Availability = Availability.Laundry };
        await store.ApplyRemoteAsync([], new(8, [new(8, SyncEntityKind.Wear, operation.EntityId,
            SyncOperationKind.Upsert, 3, DateTimeOffset.UtcNow, JsonSerializer.Serialize(remote, JsonSerializerOptions.Web)),
            new(7, SyncEntityKind.Garment, "W001", SyncOperationKind.Upsert, 4, DateTimeOffset.UtcNow,
                JsonSerializer.Serialize(laterGarment, JsonSerializerOptions.Web))]), default);
        await state.UndoOutfitWearAsync(result, default);
        var saved = await store.ReadAsync(default);
        Assert.Equal(3, Assert.Single(saved.WearHistory).Version);
        Assert.Single(saved.WearLooks);
        Assert.False(saved.WearLookProjections[result.LookId!.Value].Hidden);
        Assert.False(saved.WearSources[operation.EntityId].IsCurrent);
        Assert.Equal(laterHold, saved.Garments["W001"].Laundry);
        Assert.Equal(Availability.Laundry, saved.Garments["W001"].Availability);
    }

    [Fact]
    public async Task SameVersionConflictingLookCannotRewriteImmutableHistory()
    {
        var (store, state) = await GarmentWearLookTests.Setup();
        await state.RecordOutfitWearTodayAsync(["W002", "W001"], null, default);
        var look = (await store.ReadAsync(default)).WearLooks.Single();
        SyncChange Revision(WearLookSnapshot snapshot, long revision) => new(revision, SyncEntityKind.WearLook, look.Id.ToString("D"),
            SyncOperationKind.Upsert, 1, DateTimeOffset.UtcNow, JsonSerializer.Serialize(snapshot, JsonSerializerOptions.Web));
        await store.ApplyRemoteAsync([], new(1, [Revision(look, 1)]), default);
        var before = store.RawJson;
        var conflicting = new WearLookSnapshot(look.Id, look.Date, ["W001", "W002"], null, null, 1, false);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ApplyRemoteAsync([], new(2, [Revision(conflicting, 2)]), default));
        Assert.Equal(before, store.RawJson);
        await store.ApplyRemoteAsync([], new(2, [Revision(look, 2)]), default);
        Assert.Equal(new[] { "W002", "W001" }, (await store.ReadAsync(default)).WearLooks.Single().ItemIds);
    }

    [Theory]
    [InlineData(SyncOperationKind.Upsert)]
    [InlineData(SyncOperationKind.Delete)]
    [InlineData(SyncOperationKind.Restore)]
    public async Task LookHistoryCannotBeEnqueuedAsStandaloneOperation(SyncOperationKind kind)
    {
        var (store, state) = await GarmentWearLookTests.Setup();
        await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        var current = await store.ReadAsync(default);
        var look = current.WearLooks.Single();
        var operation = new SyncOperation(Guid.NewGuid(), current.DeviceId!.Value, SyncEntityKind.WearLook, look.Id.ToString("D"), kind,
            0, DateTimeOffset.UtcNow, JsonSerializer.Serialize(look, JsonSerializerOptions.Web));
        var before = store.RawJson;
        await Assert.ThrowsAsync<ArgumentException>(() => store.EnqueueAsync(operation, default));
        Assert.Equal(before, store.RawJson);
    }

    [Fact]
    public async Task AcceptedSourceSurvivesRestartButLaterRemoteVersionInvalidatesDirectUndo()
    {
        var (store, state) = await GarmentWearLookTests.Setup();
        var result = await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        var source = (await store.ReadAsync(default)).Outbox.Single();
        await store.ApplyRemoteAsync([new(source.OperationId, SyncApplyStatus.Applied, 1, null)],
            new(1, [WearChange(source, result.Date, 1, 1)]), default);
        await state.LoadAsync(default);
        await state.RecordWearTodayAsync("W001", false, default);
        Assert.Equal(source.OperationId, JsonSerializer.Deserialize<WearUndoSnapshot>((await store.ReadAsync(default)).Outbox.Single().PayloadJson, JsonSerializerOptions.Web)!.OriginalOperationId);
        await store.ApplyRemoteAsync([], new(2, [WearChange(source, result.Date, 3, 2)]), default);
        Assert.Equal(3, Assert.Single((await store.ReadAsync(default)).WearHistory).Version);
        var reopened = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store), clientDateProvider: new FakeClientDateProvider());
        var before = store.RawJson;
        await Assert.ThrowsAsync<InvalidOperationException>(() => reopened.RecordWearTodayAsync("W001", false, default));
        Assert.Equal(before, store.RawJson);
    }

    [Fact]
    public async Task RejectedSourceDiscardRemovesLookAndCannotEraseRemoteWearOnLateUndo()
    {
        var (store, state) = await GarmentWearLookTests.Setup();
        var result = await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        var source = (await store.ReadAsync(default)).Outbox.Single();
        await ((ILocalWardrobeStore)store).ApplyAuthoritativeRemoteAsync([new(source.OperationId, SyncApplyStatus.Rejected, 0, "conflict_lost")],
            new(2, [WearChange(source, result.Date, 2, 2)]), default);
        await state.LoadAsync(default);
        var rejected = Assert.Single(state.GetWearLookEntries());
        Assert.Equal(result.LookId, rejected.Snapshot.Id);
        Assert.Equal(WearLookPhase.NeedsReview, rejected.Phase);
        Assert.Equal(0, (await store.ReadAsync(default)).WearLookVersions[rejected.Snapshot.Id]);
        await state.DiscardReviewAsync(source.OperationId, default);
        Assert.Empty(state.GetWearLookEntries());
        Assert.Empty(state.GetWearLooks());
        var discarded = await store.ReadAsync(default);
        Assert.Empty(discarded.WearLooks);
        Assert.Empty(discarded.WearLookVersions);
        Assert.Empty(discarded.WearLookProjections);
        Assert.Empty(discarded.ChangeReviews);
        Assert.Empty(discarded.Outbox);
        Assert.Equal(new WearSnapshot("W001", result.Date, false, 2), Assert.Single(discarded.WearHistory));
        await state.UndoOutfitWearAsync(result, default);
        var saved = await store.ReadAsync(default);
        Assert.Equal(new WearSnapshot("W001", result.Date, false, 2), Assert.Single(saved.WearHistory));
        Assert.Empty(saved.ChangeReviews);
        var undo = Assert.Single(saved.Outbox);
        Assert.Equal(SyncOperationKind.UndoWear, undo.Kind);
        Assert.Equal(source.EntityId, undo.EntityId);
        Assert.Equal(source.OperationId, JsonSerializer.Deserialize<WearUndoSnapshot>(undo.PayloadJson, JsonSerializerOptions.Web)!.OriginalOperationId);
        await state.LoadAsync(default);
        Assert.Empty(state.GetWearLookEntries());
        Assert.Empty(state.GetWearLooks());
        Assert.Empty(saved.WearLooks);
        Assert.Empty(saved.WearLookVersions);
        Assert.Empty(saved.WearLookProjections);
    }

    [Fact]
    public async Task MissingCompanionAfterReceiptRemainsAwaitingRevisionUntilRemoteTombstone()
    {
        var (store, state) = await GarmentWearLookTests.Setup();
        var result = await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        var source = (await store.ReadAsync(default)).Outbox.Single();
        await store.ApplyRemoteAsync([new(source.OperationId, SyncApplyStatus.Applied, 1, null)], new(1, [WearChange(source, result.Date, 1, 1)]), default);
        await state.LoadAsync(default);
        Assert.Equal(WearLookPhase.AwaitingRevision, Assert.Single(state.GetWearLookEntries()).Phase);
        var look = Assert.Single(state.GetWearLooks());
        await store.ApplyRemoteAsync([], new(2, [new(2, SyncEntityKind.WearLook, look.Id.ToString("D"), SyncOperationKind.Upsert, 1,
            DateTimeOffset.UtcNow, JsonSerializer.Serialize(look, JsonSerializerOptions.Web))]), default);
        await state.LoadAsync(default);
        Assert.Equal(WearLookPhase.Accepted, Assert.Single(state.GetWearLookEntries()).Phase);
        await state.UndoOutfitWearAsync(result, default);
        Assert.Single(state.GetWearLooks()); // Accepted history waits for the server's validated group tombstone.
        await store.ApplyRemoteAsync([], new(3, [new(3, SyncEntityKind.WearLook, look.Id.ToString("D"), SyncOperationKind.Delete, 2,
            DateTimeOffset.UtcNow, JsonSerializer.Serialize(look, JsonSerializerOptions.Web))]), default);
        await state.LoadAsync(default);
        Assert.Empty(state.GetWearLooks());
        Assert.Equal(2, (await store.ReadAsync(default)).WearLookVersions[look.Id]);
    }

    [Fact]
    public async Task ServerWithoutLookCapabilityCannotReceiveAtomicCompanion()
    {
        var (store, state) = await GarmentWearLookTests.Setup();
        await state.RecordOutfitWearTodayAsync(["W001"], null, default);
        Assert.Equal(SyncStatus.CompatibilityRequired, await new WebSyncClient(new LaundryOnlyApi(), store).SynchronizeAsync(default));
        Assert.Single((await store.ReadAsync(default)).Outbox);
    }

    private sealed class LaundryOnlyApi : IWardrobeApiClient
    {
        public Task<SyncCapabilities> GetCapabilitiesAsync(CancellationToken ct) => Task.FromResult(new SyncCapabilities(1, 1));
        public Task<IReadOnlyList<SyncOperationReceipt>> PushAsync(SyncPushRequest request, CancellationToken ct) => throw new InvalidOperationException("Look capability must gate push.");
        public Task<SyncPullResponse> PullAsync(long cursor, CancellationToken ct) => Task.FromResult(new SyncPullResponse(cursor, []));
    }

    private static SyncChange WearChange(SyncOperation source, DateOnly date, long version, long revision) =>
        new(revision, SyncEntityKind.Wear, source.EntityId, SyncOperationKind.Upsert, version, DateTimeOffset.UtcNow,
            JsonSerializer.Serialize(new WearSnapshot("W001", date, false, version), JsonSerializerOptions.Web));

    [Fact]
    public async Task PartlyRecordedSelectionKeepsUserOrderAndCapturedOutfitInEveryEnvelope()
    {
        var (store, state) = await GarmentWearLookTests.Setup();
        await state.RecordWearTodayAsync("W001", true, default);
        var expected = (await store.ReadAsync(default)).Outfits["O001"];
        var result = await state.RecordOutfitWearTodayAsync(["W002", "W001"], expected, default);
        Assert.Equal(1, result.AlreadyRecorded);
        var op = (await store.ReadAsync(default)).Outbox.Single(o => o.EntityId.StartsWith("W002|"));
        using var document = JsonDocument.Parse(op.PayloadJson);
        var look = document.RootElement.GetProperty("look");
        Assert.Equal(new[] { "W002", "W001" }, look.GetProperty("itemIds").EnumerateArray().Select(v => v.GetString()));
        Assert.Equal(expected.Id, look.GetProperty("sourceOutfitId").GetString());
        Assert.Equal(expected.Name, look.GetProperty("sourceOutfitName").GetString());
        Assert.Single(document.RootElement.GetProperty("groupOperationIds").EnumerateArray());
    }

    [Fact]
    public async Task AlreadyWornDeletedIdentityStillRejectsWholeSelection()
    {
        var (store, state) = await GarmentWearLookTests.Setup();
        await state.RecordWearTodayAsync("W001", true, default);
        var saved = await store.ReadAsync(default);
        var garments = saved.Garments.ToDictionary(p => p.Key, p => p.Value);
        garments["W001"] = garments["W001"] with { IsDeleted = true };
        await store.SaveSnapshotAsync(saved with { Garments = garments }, default);
        var before = store.RawJson;
        await Assert.ThrowsAsync<InvalidOperationException>(() => state.RecordOutfitWearTodayAsync(["W002", "W001"], null, default));
        Assert.Equal(before, store.RawJson);
    }
}
