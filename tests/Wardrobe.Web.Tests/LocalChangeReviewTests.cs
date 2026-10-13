using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public class LocalChangeReviewTests
{
    [Fact]
    public async Task DiscardRejectedWearLookGroupRemovesOnlyItsReviewProjectionAndPreservesLaterWear()
    {
        var initial = WebFixtures.OutfitReadyWardrobe();
        var day = new DateOnly(2026, 10, 12);
        var groupId = Guid.NewGuid();
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var rejectedLook = new WearLookSnapshot(groupId, day, ["W001", "W002", "W003"], "O001", "Rechazado", 0, false);
        var reviews = rejectedLook.ItemIds.Select((itemId, index) => RejectedGroupReview(itemId, day, groupId, ids, rejectedLook, index)).ToArray();
        var laterLook = new WearLookSnapshot(Guid.NewGuid(), day, ["W001"], null, "Uso posterior", 1, false);
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(initial with
        {
            ChangeReviews = reviews,
            WearLooks = [rejectedLook, laterLook],
            WearLookVersions = new Dictionary<Guid, long> { [groupId] = 0, [laterLook.Id] = 1 },
            WearLookProjections = new Dictionary<Guid, WearLookProjection> { [groupId] = new(WearLookPhase.NeedsReview, ids) },
            WearHistory = [new("W001", day, false, 2)]
        }, default);
        var state = new Wardrobe.Web.State.PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store));

        await state.DiscardReviewAsync(reviews[1].OperationId, default);

        var saved = await store.ReadAsync(default);
        Assert.Empty(saved.ChangeReviews);
        Assert.DoesNotContain(saved.WearLooks, look => look.Id == groupId);
        Assert.DoesNotContain(groupId, saved.WearLookProjections.Keys);
        Assert.DoesNotContain(groupId, saved.WearLookVersions.Keys);
        Assert.Equal(laterLook, Assert.Single(saved.WearLooks));
        Assert.Equal(new WearSnapshot("W001", day, false, 2), Assert.Single(saved.WearHistory));
    }

    [Fact]
    public void RejectedUsageGroupRetainsCapturedIdentifiersWhenSourceAndGarmentAreGone()
    {
        var state = WebFixtures.OutfitReadyWardrobe();
        var day = new DateOnly(2026, 10, 12);
        var groupId = Guid.NewGuid();
        var ids = new[] { Guid.NewGuid() };
        var look = new WearLookSnapshot(groupId, day, ["W001", "gone"], "O001", "Nombre capturado", 0, false);
        var review = RejectedGroupReview("W001", day, groupId, ids, look, 0);
        var outfits = state.Outfits.ToDictionary(pair => pair.Key, pair => pair.Value);
        outfits["O001"] = new OutfitSnapshot("O001", "Editado después", ["W001"], true, 2);

        var card = Assert.Single(PendingChangePresentation.Create(state with { Outfits = outfits, ChangeReviews = [review] }));

        Assert.Equal("Nombre capturado", card.Title);
        Assert.False(card.SourceOutfitAvailable);
        Assert.Equal(new[] { "W001 · Prueba", "gone · Prenda no disponible" }, card.CapturedItems);
    }

    [Fact]
    public void RejectedLookBearingWearGroupIsOneImmutableReviewCard()
    {
        var state = WebFixtures.OutfitReadyWardrobe();
        var day = new DateOnly(2026, 10, 12);
        var groupId = Guid.NewGuid();
        var operationIds = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var look = new WearLookSnapshot(groupId, day, ["W001", "W002", "W003"], "O001", "Uso capturado", 0, false);
        var reviews = look.ItemIds.Select((itemId, index) =>
        {
            var wear = new WearSnapshot(itemId, day, false, 0);
            var payload = new WearWithLaundrySnapshot(wear, groupId, operationIds, 1, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(4)) { Look = look };
            var operation = new SyncOperation(operationIds[index], Guid.NewGuid(), SyncEntityKind.Wear, itemId + "|" + day.ToString("yyyy-MM-dd"),
                SyncOperationKind.WearWithLaundry, 0, DateTimeOffset.UtcNow, JsonSerializer.Serialize(payload, GarmentPendingSyncTests.Json));
            return new LocalChangeReview(operation.OperationId, operation, "conflict_lost", null, null, 0) { RemoteAbsenceConfirmed = true };
        }).ToArray();

        var card = Assert.Single(PendingChangePresentation.Create(state with { ChangeReviews = reviews }));

        Assert.Equal("Uso y lavado rechazados", card.Action);
        Assert.Equal("Uso capturado", card.Title);
        Assert.Equal("12/10/2026 · 3 prendas", card.Detail);
        Assert.True(card.NeedsReview);
        Assert.True(card.RequiresGroupReconfirmation);
        Assert.NotEmpty(card.Photos);
    }

    [Fact]
    public async Task DelayedFullPullCannotEraseFavoriteAcceptedByAnotherSync()
    {
        var initial = WebFixtures.OutfitReadyWardrobe();
        var attempted = GarmentPendingSyncTests.Operation(initial, SyncEntityKind.Favorite, "W001", new FavoriteSnapshot("W001", true, 0));
        var review = new LocalChangeReview(attempted.OperationId, attempted, "conflict_lost", null, null, 0);
        ILocalWardrobeStore store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(initial with { ChangeReviews = [review] }, default);
        var delayedResponse = new SyncPullResponse(0, []);

        // A different sync commits after this response was fetched, before its CAS read.
        await store.ApplyRemoteAsync([], new(2, [new(2, SyncEntityKind.Favorite, "W001", SyncOperationKind.Upsert, 1,
            attempted.ClientChangedAtUtc, JsonSerializer.Serialize(new FavoriteSnapshot("W001", true, 1), GarmentPendingSyncTests.Json))]), default);
        await store.ApplyAuthoritativeRemoteAsync([], delayedResponse, default);

        var saved = await store.ReadAsync(default);
        Assert.Contains("W001", saved.FavoriteItemIds);
        Assert.Equal(2, saved.Cursor);
        var retained = Assert.Single(saved.ChangeReviews);
        Assert.False(retained.RemoteAbsenceConfirmed);
        Assert.Equal(1, retained.RemoteVersion);
        Assert.True(JsonSerializer.Deserialize<FavoriteSnapshot>(retained.RemotePayloadJson!, GarmentPendingSyncTests.Json)!.IsFavorite);
    }

    [Fact]
    public void StaleFavoriteSnapshotLeavesUnknownReviewUntilFreshPull()
    {
        var initial = WebFixtures.OutfitReadyWardrobe();
        var attempted = GarmentPendingSyncTests.Operation(initial, SyncEntityKind.Favorite, "W001", new FavoriteSnapshot("W001", true, 0));
        var review = new LocalChangeReview(attempted.OperationId, attempted, "conflict_lost", null, null, 0);
        var current = initial with { Cursor = 2, ChangeReviews = [review] };
        var oldFavorite = new SyncChange(1, SyncEntityKind.Favorite, "W001", SyncOperationKind.Upsert, 1,
            attempted.ClientChangedAtUtc, JsonSerializer.Serialize(new FavoriteSnapshot("W001", true, 1), GarmentPendingSyncTests.Json));
        var stale = LocalWardrobeState.ApplyRemote(current, [], new(1, [oldFavorite]), authoritativeFullPull: true);
        Assert.DoesNotContain("W001", stale.FavoriteItemIds);
        Assert.Null(stale.ChangeReviews.Single().RemotePayloadJson);
        Assert.False(stale.ChangeReviews.Single().RemoteAbsenceConfirmed);

        var deletion = oldFavorite with { ServerRevision = 2, Kind = SyncOperationKind.Delete, EntityVersion = 2 };
        var fresh = LocalWardrobeState.ApplyRemote(stale, [], new(2, [oldFavorite, deletion]), authoritativeFullPull: true);
        Assert.DoesNotContain("W001", fresh.FavoriteItemIds);
        Assert.NotNull(fresh.ChangeReviews.Single().RemotePayloadJson);
        Assert.Equal(2, fresh.ChangeReviews.Single().RemoteVersion);
    }

    [Fact]
    public void CurrentFullPullMayConfirmFavoriteAbsenceWithoutRemovingOtherFavorite()
    {
        var initial = WebFixtures.OutfitReadyWardrobe();
        var attempted = GarmentPendingSyncTests.Operation(initial, SyncEntityKind.Favorite, "W001", new FavoriteSnapshot("W001", true, 0));
        var review = new LocalChangeReview(attempted.OperationId, attempted, "conflict_lost", null, null, 0);
        var current = initial with { Cursor = 2, FavoriteItemIds = new HashSet<string> { "W001", "W002" }, ChangeReviews = [review] };
        var other = new SyncChange(2, SyncEntityKind.Favorite, "W002", SyncOperationKind.Upsert, 1,
            attempted.ClientChangedAtUtc, JsonSerializer.Serialize(new FavoriteSnapshot("W002", true, 1), GarmentPendingSyncTests.Json));
        var fresh = LocalWardrobeState.ApplyRemote(current, [], new(2, [other]), authoritativeFullPull: true);
        Assert.DoesNotContain("W001", fresh.FavoriteItemIds);
        Assert.Contains("W002", fresh.FavoriteItemIds);
        Assert.True(fresh.ChangeReviews.Single().RemoteAbsenceConfirmed);
    }

    [Theory]
    [InlineData(SyncEntityKind.Wear)]
    [InlineData(SyncEntityKind.Outfit)]
    public void StaleFullPullDoesNotConfirmAbsentVersionedEntity(SyncEntityKind kind)
    {
        var initial = WebFixtures.OutfitReadyWardrobe();
        var day = new DateOnly(2026, 10, 5);
        var outfit = new OutfitSnapshot("LOOK", "Aceptado", ["W001", "W002", "W003"], false, 2);
        var wear = new WearSnapshot("W001", day, false, 2);
        var id = kind == SyncEntityKind.Wear ? "W001|2026-10-05" : "LOOK";
        object payload = kind == SyncEntityKind.Wear ? wear with { Version = 0 } : outfit with { Version = 0 };
        var attempted = GarmentPendingSyncTests.Operation(initial, kind, id, payload);
        var review = new LocalChangeReview(attempted.OperationId, attempted, "conflict_lost", null, null, 0);
        var current = initial with
        {
            Cursor = 2, ChangeReviews = [review], WearHistory = [wear],
            WearVersions = new Dictionary<string, long> { ["W001|2026-10-05"] = 2 },
            Outfits = new Dictionary<string, OutfitSnapshot> { ["LOOK"] = outfit }
        };
        var stale = LocalWardrobeState.ApplyRemote(current, [], new(1, []), authoritativeFullPull: true);
        Assert.False(stale.ChangeReviews.Single().RemoteAbsenceConfirmed);
        Assert.Null(stale.ChangeReviews.Single().RemotePayloadJson);
        Assert.Equal(2, stale.WearVersions["W001|2026-10-05"]);
        Assert.Single(stale.WearHistory);
        Assert.Equal("Aceptado", stale.Outfits["LOOK"].Name);
    }

    [Fact]
    public void FullPullBelowCursorRepairsOldOptimisticPhotoProjection()
    {
        var state=WebFixtures.OutfitReadyWardrobe(); var source=state.Garments["W001"];
        var op=GarmentPendingSyncTests.Operation(state,SyncEntityKind.Garment,source.Id,source with {Size="XL"});
        var garments=state.Garments.ToDictionary(x=>x.Key,x=>x.Value); garments[source.Id]=source with {Size="XL",Version=2};
        var remote=source with {Photos=source.Photos.Select(p=>p with {RelativePath="W001/updated.webp"}).ToArray()};
        var merged=LocalWardrobeState.ApplyRemote(state with {Cursor=2,Garments=garments,Outbox=[op]},[],new(2,[new(2,SyncEntityKind.Garment,source.Id,SyncOperationKind.Upsert,2,op.ClientChangedAtUtc,JsonSerializer.Serialize(remote,GarmentPendingSyncTests.Json))]),authoritativeFullPull:true);
        Assert.Equal(remote.Photos,merged.Garments[source.Id].Photos); Assert.Single(merged.ChangeReviews); Assert.Empty(merged.Outbox);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PendingMetadataCannotReplaceRemotePhotosOrReviveDeletedGarment(bool deleted)
    {
        var state = WebFixtures.OutfitReadyWardrobe(); var garment = state.Garments["W001"];
        var op = GarmentPendingSyncTests.Operation(state, SyncEntityKind.Garment, garment.Id, garment with { Size = "XL" });
        var remote = garment with { Photos = garment.Photos.Select(p => p with { RelativePath = "W001/new-studio.webp" }).ToArray() };
        var merged = LocalWardrobeState.ApplyRemote(state with { Outbox = [op] }, [], new(2,
            [new(2, SyncEntityKind.Garment, garment.Id, deleted ? SyncOperationKind.Delete : SyncOperationKind.Upsert, 2, op.ClientChangedAtUtc, JsonSerializer.Serialize(remote, GarmentPendingSyncTests.Json))]));
        Assert.Equal(remote.Photos, merged.Garments[garment.Id].Photos); Assert.Equal(deleted, merged.Garments[garment.Id].IsDeleted);
        Assert.Empty(merged.Outbox); Assert.Single(merged.ChangeReviews);
        Assert.Contains("XL", merged.ChangeReviews.Single().Attempted.PayloadJson);
    }

    [Fact]
    public async Task RejectedFirstWearRestoresConfirmedAbsenceAndCanBeDiscarded()
    {
        var source = WebFixtures.OutfitReadyWardrobe(); var store = new FakeLocalWardrobeStore(); await store.SaveSnapshotAsync(source, default);
        var state = new Wardrobe.Web.State.PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store), clientDateProvider: new FakeClientDateProvider());
        await state.RecordWearTodayAsync("W001", true, default);
        var op = (await store.ReadAsync(default)).Outbox.Single();
        var api = new ScriptedWardrobeApiClient { OnPush = (_, _) => Task.FromResult<IReadOnlyList<SyncOperationReceipt>>([new(op.OperationId, SyncApplyStatus.Rejected, 0, "invalid_payload")]) };
        await new WebSyncClient(api, store).SynchronizeAsync(default);
        var rejected = await store.ReadAsync(default);
        Assert.Empty(rejected.WearHistory); Assert.True(rejected.ChangeReviews.Single().RemoteAbsenceConfirmed);
        await state.DiscardReviewAsync(op.OperationId, default);
        Assert.Empty((await store.ReadAsync(default)).ChangeReviews); Assert.Empty((await store.ReadAsync(default)).WearHistory);
    }

    [Fact]
    public void RejectingFirstWearDoesNotRemoveLaterPendingUseOrAnotherDay()
    {
        var state = WebFixtures.OutfitReadyWardrobe(); var first = GarmentPendingSyncTests.Operation(state, SyncEntityKind.Wear, "W001|2026-10-05", new WearSnapshot("W001",new(2026,10,5),false,0));
        var later = first with { OperationId = Guid.NewGuid(), ClientChangedAtUtc = first.ClientChangedAtUtc.AddSeconds(1) };
        var merged = LocalWardrobeState.ApplyRemote(state with { Outbox = [first,later], WearHistory = [new("W001",new(2026,10,4),false,1)] },
            [new(first.OperationId,SyncApplyStatus.Rejected,0,"invalid_payload")],new(0,[]),authoritativeFullPull:true);
        Assert.Equal(2,merged.WearHistory.Count); Assert.Single(merged.Outbox); Assert.Single(merged.ChangeReviews);
    }
    [Fact]
    public void ReviewRemotePayloadReflectsDeletionNotStaleSnapshotFlag()
    {
        var state = WebFixtures.OutfitReadyWardrobe(); var garment = state.Garments["W001"];
        var op = GarmentPendingSyncTests.Operation(state, SyncEntityKind.Garment, garment.Id, garment);
        var merged = LocalWardrobeState.ApplyRemote(state with { Outbox = [op] }, [new(op.OperationId, SyncApplyStatus.Rejected, 2, "conflict_lost")],
            new(2, [new(2, SyncEntityKind.Garment, garment.Id, SyncOperationKind.Delete, 2, op.ClientChangedAtUtc, JsonSerializer.Serialize(garment, GarmentPendingSyncTests.Json))]));
        var remote = JsonSerializer.Deserialize<GarmentSnapshot>(merged.ChangeReviews.Single().RemotePayloadJson!, GarmentPendingSyncTests.Json)!;
        Assert.True(remote.IsDeleted); Assert.Equal(2, remote.Version);
    }
    [Fact]
    public async Task TerminalRejectionIsRetainedButNeverResent()
    {
        var state = WebFixtures.OutfitReadyWardrobe(); var garment = state.Garments["W001"];
        var edit = GarmentPendingSyncTests.Operation(state, SyncEntityKind.Garment, "W001", garment with { Size = "XL" });
        var store = new FakeLocalWardrobeStore(); await store.SaveSnapshotAsync(state with { Outbox = [edit] }, default);
        var api = new ScriptedWardrobeApiClient
        {
            OnPush = (r, _) => Task.FromResult<IReadOnlyList<SyncOperationReceipt>>([new(edit.OperationId, SyncApplyStatus.Rejected, 2, "conflict_lost")]),
            OnPull = (_, _) => Task.FromResult(new SyncPullResponse(2,
                [new(2, SyncEntityKind.Garment, "W001", SyncOperationKind.Upsert, 2, edit.ClientChangedAtUtc, JsonSerializer.Serialize(garment with { Size = "M" }, GarmentPendingSyncTests.Json))]))
        };
        var sync = new WebSyncClient(api, store);
        Assert.Equal(SyncStatus.PendingChanges, await sync.SynchronizeAsync(default));
        Assert.Equal(SyncStatus.PendingChanges, await sync.SynchronizeAsync(default));
        var saved = await store.ReadAsync(default);
        Assert.Empty(saved.Outbox); Assert.Single(saved.ChangeReviews);
        Assert.Contains("XL", saved.ChangeReviews[0].Attempted.PayloadJson);
        Assert.Equal("M", saved.Garments["W001"].Size);
        Assert.Single(api.Requests);
    }

    [Fact]
    public void OlderRejectedEditCannotReplaceLaterAcceptedEdit()
    {
        var state = WebFixtures.OutfitReadyWardrobe(); var garment = state.Garments["W001"];
        var first = GarmentPendingSyncTests.Operation(state, SyncEntityKind.Garment, "W001", garment with { Size = "XL" });
        var last = GarmentPendingSyncTests.Operation(state, SyncEntityKind.Garment, "W001", garment with { Size = "S" }, seconds: 1);
        var merged = LocalWardrobeState.ApplyRemote(state with { Outbox = [first, last] },
            [new(first.OperationId, SyncApplyStatus.Rejected, 2, "conflict_lost"), new(last.OperationId, SyncApplyStatus.Applied, 3, null)],
            new(3, [new(3, SyncEntityKind.Garment, "W001", SyncOperationKind.Upsert, 3, last.ClientChangedAtUtc, JsonSerializer.Serialize(garment with { Size = "S" }, GarmentPendingSyncTests.Json))]));
        Assert.Equal("S", merged.Garments["W001"].Size); Assert.Empty(merged.Outbox); Assert.Single(merged.ChangeReviews);
    }

    [Fact]
    public async Task LostReceiptCanBeRecovered()
    {
        var state = WebFixtures.OutfitReadyWardrobe(); var garment = state.Garments["W001"];
        var op = GarmentPendingSyncTests.Operation(state, SyncEntityKind.Garment, "W001", garment);
        var store = new FakeLocalWardrobeStore(); await store.SaveSnapshotAsync(state with { Outbox = [op] }, default);
        var first = true;
        var api = new ScriptedWardrobeApiClient { OnPush = (r, _) =>
        {
            if (first) { first = false; throw new HttpRequestException("Receipt lost"); }
            return Task.FromResult<IReadOnlyList<SyncOperationReceipt>>([new(op.OperationId, SyncApplyStatus.AlreadyApplied, 1, null)]);
        }};
        var sync = new WebSyncClient(api, store);
        Assert.Equal(SyncStatus.OfflineWithPendingChanges, await sync.SynchronizeAsync(default));
        Assert.Equal(SyncStatus.Synchronized, await sync.SynchronizeAsync(default));
        Assert.Equal(op.OperationId, api.Requests[1].Operations.Single().OperationId);
        Assert.Empty((await store.ReadAsync(default)).Outbox);
    }

    private static LocalChangeReview RejectedGroupReview(string itemId, DateOnly day, Guid groupId, IReadOnlyList<Guid> ids,
        WearLookSnapshot look, int index)
    {
        var payload = new WearWithLaundrySnapshot(new WearSnapshot(itemId, day, false, 0), groupId, ids, 1,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddHours(96)) { Look = look };
        var operation = new SyncOperation(ids[index], Guid.NewGuid(), SyncEntityKind.Wear, itemId + "|" + day.ToString("yyyy-MM-dd"),
            SyncOperationKind.WearWithLaundry, 0, DateTimeOffset.UtcNow, JsonSerializer.Serialize(payload, GarmentPendingSyncTests.Json));
        return new LocalChangeReview(operation.OperationId, operation, "conflict_lost", null, null, 0) { RemoteAbsenceConfirmed = true };
    }
}
