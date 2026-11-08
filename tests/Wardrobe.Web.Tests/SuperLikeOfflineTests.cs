using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class SuperLikeOfflineTests
{
    [Fact]
    public async Task SuperLikeFailedMigrationRefreshBlocksEditsUntilRetried()
    {
        var local=new FakeLocalWardrobeStore();var key=OutfitPreferenceKey.Create(["W001"]);
        var normal=new OutfitPreferenceSnapshot(key,["W001"],OutfitPreferenceValue.Like,false,4);
        await local.SaveSnapshotAsync(Ready() with{SuperLikeProtocol=0,SuperLikeCatalogInitialized=false,OutfitPreferencesInitialized=true,
            OutfitPreferences=new Dictionary<string,OutfitPreferenceSnapshot>{{key,normal}},CanonicalOutfitPreferences=new Dictionary<string,OutfitPreferenceSnapshot>{{key,normal}}},default);
        var failed=new ScriptedWardrobeApiClient{Capabilities=new(1,2){RecommendationProtocol=2,SuperLikeProtocol=1},OnPreferences=_=>throw new HttpRequestException("Offline fixture")};
        var client=new WebSyncClient(failed,local);await client.SynchronizeAsync(default);
        var state=new PwaWardrobeState(local,client);await state.LoadAsync(default);
        Assert.False(state.CanDiscoverVote);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>state.SetDiscoverPreferenceAsync(["W001"],OutfitPreferenceValue.Dislike,default));
        Assert.Empty((await local.ReadAsync(default)).Outbox);
        var repaired=new ScriptedWardrobeApiClient{Capabilities=new(1,2){RecommendationProtocol=2,SuperLikeProtocol=1},OnPreferences=_=>Task.FromResult(new OutfitPreferenceCatalogSnapshot(99,[normal with{IsSuperLike=true}]))};
        await new WebSyncClient(repaired,local).SynchronizeAsync(default);await state.LoadAsync(default);
        Assert.True(state.CanDiscoverVote);
        var receipt=(await state.SetDiscoverPreferenceAsync(["W001"],OutfitPreferenceValue.Dislike,default))!;
        await state.UndoDiscoverPreferenceAsync(receipt,default);
        Assert.True((await local.ReadAsync(default)).OutfitPreferences[key].IsSuperLike);
    }

    [Fact]
    public async Task SuperLikeUpgradeRefetchesEqualVersionCanonicalIntensityOnce()
    {
        var local=new FakeLocalWardrobeStore();var key=OutfitPreferenceKey.Create(["W001"]);
        var normal=new OutfitPreferenceSnapshot(key,["W001"],OutfitPreferenceValue.Like,false,4);
        await local.SaveSnapshotAsync(Ready() with{SuperLikeProtocol=0,SuperLikeCatalogInitialized=false,Cursor=99,OutfitPreferencesInitialized=true,OutfitPreferenceRevision=99,
            OutfitPreferences=new Dictionary<string,OutfitPreferenceSnapshot>{{key,normal}},CanonicalOutfitPreferences=new Dictionary<string,OutfitPreferenceSnapshot>{{key,normal}}},default);
        var calls=0;
        var api=new ScriptedWardrobeApiClient{Capabilities=new(1,2){RecommendationProtocol=2,SuperLikeProtocol=1},
            OnPreferences=_=>{calls++;return Task.FromResult(new OutfitPreferenceCatalogSnapshot(99,[normal with{IsSuperLike=true}]));}};
        var client=new WebSyncClient(api,local);
        Assert.Equal(SyncStatus.Synchronized,await client.SynchronizeAsync(default));
        Assert.True((await local.ReadAsync(default)).OutfitPreferences[key].IsSuperLike);
        Assert.Equal(99,(await local.ReadAsync(default)).Cursor);
        Assert.Equal(1,calls);
        await client.SynchronizeAsync(default);Assert.Equal(1,calls);
    }

    [Fact]
    public async Task SuperLikeCatalogRefreshPreservesPendingReaction()
    {
        var local=new FakeLocalWardrobeStore();var key=OutfitPreferenceKey.Create(["W001"]);
        var normal=new OutfitPreferenceSnapshot(key,["W001"],OutfitPreferenceValue.Like,false,4);
        var ready=Ready() with{SuperLikeProtocol=0,SuperLikeCatalogInitialized=false,OutfitPreferencesInitialized=true,
            OutfitPreferences=new Dictionary<string,OutfitPreferenceSnapshot>{{key,normal}},CanonicalOutfitPreferences=new Dictionary<string,OutfitPreferenceSnapshot>{{key,normal}}};
        await local.SaveSnapshotAsync(ready,default);
        var state=new PwaWardrobeState(local,new(new FakeWardrobeApiClient(),local));
        var edit=(await state.SetDiscoverPreferenceAsync(["W001"],OutfitPreferenceValue.Dislike,default))!;
        var api=new ScriptedWardrobeApiClient{Capabilities=new(1,2){RecommendationProtocol=2,SuperLikeProtocol=1},
            OnPreferences=_=>Task.FromResult(new OutfitPreferenceCatalogSnapshot(99,[normal with{IsSuperLike=true}])),
            OnPush=(_,_)=>throw new HttpRequestException("Offline test")};
        Assert.Equal(SyncStatus.OfflineWithPendingChanges,await new WebSyncClient(api,local).SynchronizeAsync(default));
        var saved=await local.ReadAsync(default);
        Assert.True(saved.CanonicalOutfitPreferences[key].IsSuperLike);
        Assert.Equal(OutfitPreferenceValue.Dislike,saved.OutfitPreferences[key].Value);Assert.False(saved.OutfitPreferences[key].IsSuperLike);
        Assert.Equal(edit.OperationId,Assert.Single(saved.Outbox).OperationId);
    }

    [Fact]
    public async Task SuperLikeSerializedStorePreservesCapabilityAndIntensity()
    {
        var javascript=new SerializedLocalStoreJavascript();
        await using var local=new IndexedDbWardrobeStore(javascript);
        var ready=Ready() with{SuperLikeCatalogInitialized=true};var key=OutfitPreferenceKey.Create(["W001"]);
        ready=ready with{OutfitPreferences=new Dictionary<string,OutfitPreferenceSnapshot>{{key,new(key,["W001"],OutfitPreferenceValue.Like,false,1){IsSuperLike=true}}}};
        await local.SaveSnapshotAsync(ready,default);
        await using var reopened=new IndexedDbWardrobeStore(javascript);
        var saved=await reopened.ReadAsync(default);
        Assert.Equal(1,saved.SuperLikeProtocol);
        Assert.True(saved.SuperLikeCatalogInitialized);
        Assert.True(saved.OutfitPreferences[key].IsSuperLike);
        Assert.Equal(saved.DeviceId,saved.RecommendationCapabilityDeviceId);
    }

    [Fact]
    public async Task SuperLikeCannotQueueWithoutCapabilityOrForAnotherDevice()
    {
        var local=new FakeLocalWardrobeStore();await local.SaveSnapshotAsync(Ready() with{SuperLikeProtocol=0},default);
        var state=new PwaWardrobeState(local,new(new FakeWardrobeApiClient(),local));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>state.SetDiscoverPreferenceAsync(["W001"],OutfitPreferenceValue.Like,default,true));
        await local.SaveSnapshotAsync(Ready() with{RecommendationCapabilityDeviceId=Guid.NewGuid()},default);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>state.SetDiscoverPreferenceAsync(["W001"],OutfitPreferenceValue.Like,default,true));
        Assert.Empty((await local.ReadAsync(default)).Outbox);
    }

    [Fact]
    public async Task SuperLikeUpgradeUndoAndDuplicateRetainSingleEvidenceAndPriorStrength()
    {
        var local=new FakeLocalWardrobeStore();await local.SaveSnapshotAsync(Ready(),default);
        var state=new PwaWardrobeState(local,new(new FakeWardrobeApiClient(),local));
        await state.SetDiscoverPreferenceAsync(["W001"],OutfitPreferenceValue.Like,default);
        var strong=(await state.SetDiscoverPreferenceAsync(["W001"],OutfitPreferenceValue.Like,default,true))!;
        Assert.NotNull(strong);
        Assert.Null(await state.SetDiscoverPreferenceAsync(["W001"],OutfitPreferenceValue.Like,default,true));
        var key=OutfitPreferenceKey.Create(["W001"]);
        Assert.True((await local.ReadAsync(default)).OutfitPreferences[key].IsSuperLike);
        await state.UndoDiscoverPreferenceAsync(strong,default);
        var restored=await local.ReadAsync(default);
        Assert.False(restored.OutfitPreferences[key].IsSuperLike);Assert.Equal(OutfitPreferenceValue.Like,restored.OutfitPreferences[key].Value);
        Assert.Equal(3,restored.Outbox.Count);
        var inverse=JsonSerializer.Deserialize<OutfitPreferenceSnapshot>(restored.Outbox[^1].PayloadJson,JsonSerializerOptions.Web)!;
        Assert.Equal(strong.OperationId,inverse.PreviousPreferenceOperationId);Assert.Equal(1,inverse.SuperLikeProtocol);
        var strongAgain=(await state.SetDiscoverPreferenceAsync(["W001"],OutfitPreferenceValue.Like,default,true))!;
        var disliked=(await state.SetDiscoverPreferenceAsync(["W001"],OutfitPreferenceValue.Dislike,default))!;
        await state.UndoDiscoverPreferenceAsync(disliked,default);
        Assert.True((await local.ReadAsync(default)).OutfitPreferences[key].IsSuperLike);
        Assert.Empty((await local.ReadAsync(default)).WearHistory);
    }

    [Fact]
    public async Task SuperLikeOldApiHoldsWholeIntensityChainAndSyncsOtherChanges()
    {
        var local=new FakeLocalWardrobeStore();await local.SaveSnapshotAsync(Ready(),default);
        var oldApi=new ScriptedWardrobeApiClient{Capabilities=new(1,2){RecommendationProtocol=2}};
        var client=new WebSyncClient(oldApi,local);var state=new PwaWardrobeState(local,client);
        var vote=(await state.SetDiscoverPreferenceAsync(["W001"],OutfitPreferenceValue.Like,default,true))!;
        await state.UndoDiscoverPreferenceAsync(vote,default);
        var current=await local.ReadAsync(default);
        var favorite=new SyncOperation(Guid.NewGuid(),current.DeviceId!.Value,SyncEntityKind.Favorite,"W001",SyncOperationKind.Upsert,0,DateTimeOffset.UtcNow,"{}");
        await local.EnqueueAsync(favorite,default);
        Assert.Equal(SyncStatus.CompatibilityRequired,await client.SynchronizeAsync(default));
        Assert.Equal(favorite.OperationId,Assert.Single(Assert.Single(oldApi.Requests).Operations).OperationId);
        var held=await local.ReadAsync(default);Assert.Equal(2,held.Outbox.Count);Assert.Equal(0,held.SuperLikeProtocol);
        var newApi=new ScriptedWardrobeApiClient{Capabilities=new(1,2){RecommendationProtocol=2,SuperLikeProtocol=1}};
        Assert.Equal(SyncStatus.Synchronized,await new WebSyncClient(newApi,local).SynchronizeAsync(default));
        Assert.Equal(2,Assert.Single(newApi.Requests).Operations.Count);
        Assert.Empty((await local.ReadAsync(default)).Outbox);
    }

    private static LocalWardrobeState Ready()
    {
        var ready=WebFixtures.OutfitReadyWardrobe();
        return ready with{RecommendationProtocol=2,SuperLikeProtocol=1,SuperLikeCatalogInitialized=true,RecommendationCapabilityDeviceId=ready.DeviceId};
    }
}
