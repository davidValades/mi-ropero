using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class DiscoverPreferenceSyncTests
{
    [Fact]
    public async Task DeviceReplacementBetweenBatchesStopsBeforeSendingAnotherOldIdentityOperation()
    {
        var store=new FakeLocalWardrobeStore(); var operations=Enumerable.Range(0,205).Select(_=>WebFixtures.SavedOutfitOperation() with{OperationId=Guid.NewGuid()}).ToArray();
        await store.SaveSnapshotAsync(WebFixtures.OutfitReadyWardrobe() with{Outbox=operations},default);
        var api=new ScriptedWardrobeApiClient{OnPush=async(request,ct)=>{
            var current=await store.ReadAsync(ct);
            await store.SaveSnapshotAsync(current with{DeviceId=Guid.NewGuid()},ct);
            return request.Operations.Select(o=>new SyncOperationReceipt(o.OperationId,SyncApplyStatus.Applied,1,null)).ToArray();
        }};
        Assert.Equal(SyncStatus.AuthenticationRequired,await new WebSyncClient(api,store).SynchronizeAsync(default));
        Assert.Single(api.Requests);Assert.Equal(100,api.Requests[0].Operations.Count);
        Assert.Equal(205,(await store.ReadAsync(default)).Outbox.Count);
    }
    [Fact]
    public async Task LongQueueUsesBoundedBatchesAndKeepsAllOperationIdentities()
    {
        var store = new FakeLocalWardrobeStore(); var now = DateTimeOffset.UtcNow;
        var operations = Enumerable.Range(0,205).Select(i => WebFixtures.SavedOutfitOperation() with { OperationId=Guid.NewGuid(),ClientChangedAtUtc=now.AddMilliseconds(i) }).ToArray();
        await store.SaveSnapshotAsync(WebFixtures.OutfitReadyWardrobe() with { Outbox=operations },default);
        var api = new ScriptedWardrobeApiClient();
        Assert.Equal(SyncStatus.Synchronized,await new WebSyncClient(api,store).SynchronizeAsync(default));
        Assert.Equal(new[]{100,100,5},api.Requests.Select(r=>r.Operations.Count));
        Assert.Equal(operations.Select(o=>o.OperationId),api.Requests.SelectMany(r=>r.Operations).Select(o=>o.OperationId));
        Assert.Empty((await store.ReadAsync(default)).Outbox);
    }

    [Fact]
    public void BatchingNeverSplitsAnAtomicLaundryGroup()
    {
        var operations=Enumerable.Range(0,99).Select(_=>WebFixtures.SavedOutfitOperation() with {OperationId=Guid.NewGuid()}).ToList();
        var ids=new[]{Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid()};var group=Guid.NewGuid();var now=DateTimeOffset.UtcNow;
        for(var i=0;i<ids.Length;i++) operations.Add(new(ids[i],Guid.NewGuid(),SyncEntityKind.Wear,"W"+i,SyncOperationKind.WearWithLaundry,0,now,
            JsonSerializer.Serialize(new WearWithLaundrySnapshot(new("W"+i,new(2026,11,8),false,0),group,ids,0,now,now.AddDays(4)),JsonSerializerOptions.Web)));
        var batches=SyncPushBatching.Create(operations);
        Assert.Equal(new[]{99,3},batches.Select(b=>b.Count));
        Assert.Equal(ids,batches[1].Select(o=>o.OperationId));
    }

    [Fact]
    public async Task DiscardingRejectedPreferenceClearsItsDependentReviewsAndAllowsANewVote()
    {
        var store=new FakeLocalWardrobeStore();await store.SaveSnapshotAsync(Ready(),default);
        var state=new PwaWardrobeState(store,new(new FakeWardrobeApiClient(),store));
        var receipt=(await state.SetDiscoverPreferenceAsync(["W001"],OutfitPreferenceValue.Like,default))!;
        await state.UndoDiscoverPreferenceAsync(receipt,default);
        var before=await store.ReadAsync(default);
        var remote=new OutfitPreferenceSnapshot(receipt.Key,["W001"],OutfitPreferenceValue.Dislike,false,1);
        var after=LocalWardrobeState.ApplyRemote(before,[new(receipt.OperationId,SyncApplyStatus.Rejected,0,"conflict_lost")],
            new(8,[new(8,SyncEntityKind.OutfitPreference,receipt.Key,SyncOperationKind.Upsert,1,DateTimeOffset.UtcNow,JsonSerializer.Serialize(remote,JsonSerializerOptions.Web))]),true);
        await store.SaveSnapshotAsync(after,default);
        await state.DiscardReviewAsync(receipt.OperationId,default);
        Assert.Empty(state.Local.ChangeReviews);Assert.Equal(OutfitPreferenceValue.Dislike,state.Local.OutfitPreferences[receipt.Key].Value);
        Assert.NotNull(await state.SetDiscoverPreferenceAsync(["W001"],OutfitPreferenceValue.Like,default));
    }
    [Fact]
    public async Task RealSerializedStorePreservesCapabilitiesAndCausalOrderAcrossReopen()
    {
        var javascript = new SerializedLocalStoreJavascript();
        await using var local = new IndexedDbWardrobeStore(javascript);
        var ready = Ready();
        await local.SaveSnapshotAsync(ready, default);
        await using var reopened = new IndexedDbWardrobeStore(javascript);
        var saved = await reopened.ReadAsync(default);
        Assert.Equal(2, saved.RecommendationProtocol); Assert.Equal(saved.DeviceId, saved.RecommendationCapabilityDeviceId);
        var edits = new FakeLocalWardrobeStore(); await edits.SaveSnapshotAsync(saved, default);
        var state = new PwaWardrobeState(edits, new(new FakeWardrobeApiClient(), edits));
        var receipt = (await state.SetDiscoverPreferenceAsync(["W001"], OutfitPreferenceValue.Like, default))!;
        await state.UndoDiscoverPreferenceAsync(receipt, default);
        var reverse = (await edits.ReadAsync(default)).Outbox.Reverse().ToArray();
        var normalized = ((await edits.ReadAsync(default)) with { Outbox = reverse }).Normalize();
        Assert.Equal(receipt.OperationId, normalized.Outbox[0].OperationId);
        Assert.True(normalized.Outbox[0].ClientChangedAtUtc < normalized.Outbox[1].ClientChangedAtUtc);
    }
    [Fact]
    public async Task UnknownCapabilityCannotQueueVoteAndDuplicateVoteDoesNotAccumulate()
    {
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(WebFixtures.OutfitReadyWardrobe(), default);
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store));
        await Assert.ThrowsAsync<InvalidOperationException>(() => state.SetDiscoverPreferenceAsync(["W001"], OutfitPreferenceValue.Like, default));
        await store.SaveSnapshotAsync((await store.ReadAsync(default)) with { RecommendationProtocol = 2, RecommendationCapabilityDeviceId = WebFixtures.OutfitReadyWardrobe().DeviceId }, default);
        var receipt = await state.SetDiscoverPreferenceAsync(["W001"], OutfitPreferenceValue.Like, default);
        Assert.NotNull(receipt);
        Assert.Null(await state.SetDiscoverPreferenceAsync(["W001"], OutfitPreferenceValue.Like, default));
        Assert.Single(state.Local.Outbox); Assert.Empty(state.Local.WearHistory);
    }

    [Fact]
    public async Task UndoDependsOnItsExactPendingVoteAndRejectRemovesDescendants()
    {
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(Ready(), default);
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store));
        var receipt = (await state.SetDiscoverPreferenceAsync(["W001"], OutfitPreferenceValue.Like, default))!;
        await state.UndoDiscoverPreferenceAsync(receipt, default);
        var before = await store.ReadAsync(default);
        Assert.Equal(2, before.Outbox.Count);
        var inverse = JsonSerializer.Deserialize<OutfitPreferenceSnapshot>(before.Outbox[1].PayloadJson, JsonSerializerOptions.Web)!;
        Assert.Equal(receipt.OperationId, inverse.PreviousPreferenceOperationId);
        var remote = new OutfitPreferenceSnapshot(receipt.Key, ["W001"], OutfitPreferenceValue.Dislike, false, 1);
        var after = LocalWardrobeState.ApplyRemote(before, [new(receipt.OperationId, SyncApplyStatus.Rejected, 0, "conflict_lost")],
            new(5, [new(5, SyncEntityKind.OutfitPreference, receipt.Key, SyncOperationKind.Upsert, 1,
                DateTimeOffset.UtcNow, JsonSerializer.Serialize(remote, JsonSerializerOptions.Web))]), true);
        Assert.Empty(after.Outbox); Assert.Equal(2, after.ChangeReviews.Count);
        Assert.Equal(OutfitPreferenceValue.Dislike, after.OutfitPreferences[receipt.Key].Value);
    }

    [Fact]
    public async Task UndoRefusesToReplaceAnotherLocalReaction()
    {
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(Ready(), default);
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store));
        var receipt = (await state.SetDiscoverPreferenceAsync(["W001"], OutfitPreferenceValue.Like, default))!;
        await state.SetDiscoverPreferenceAsync(["W001"], OutfitPreferenceValue.Dislike, default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => state.UndoDiscoverPreferenceAsync(receipt, default));
        Assert.Equal(2, (await store.ReadAsync(default)).Outbox.Count);
    }

    [Fact]
    public async Task OldServerRetainsConditionalVotesButSynchronizesOtherChanges()
    {
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(Ready(), default);
        var api = new ScriptedWardrobeApiClient { Capabilities = new(1, 2) { RecommendationProtocol = 1 } };
        var client = new WebSyncClient(api, store);
        var state = new PwaWardrobeState(store, client);
        await state.SetDiscoverPreferenceAsync(["W001"], OutfitPreferenceValue.Like, default);
        var current = await store.ReadAsync(default);
        var favorite = new SyncOperation(Guid.NewGuid(), current.DeviceId!.Value, SyncEntityKind.Favorite,
            "W001", SyncOperationKind.Upsert, 0, DateTimeOffset.UtcNow, "{}");
        await store.EnqueueAsync(favorite, default);
        Assert.Equal(SyncStatus.CompatibilityRequired, await client.SynchronizeAsync(default));
        Assert.Equal(favorite.OperationId, Assert.Single(Assert.Single(api.Requests).Operations).OperationId);
        var saved = await store.ReadAsync(default);
        Assert.Equal(SyncEntityKind.OutfitPreference, Assert.Single(saved.Outbox).EntityKind);
        Assert.Equal(1, saved.RecommendationProtocol);
    }
    private static LocalWardrobeState Ready() { var state = WebFixtures.OutfitReadyWardrobe(); return state with { RecommendationProtocol = 2, RecommendationCapabilityDeviceId = state.DeviceId }; }
}
