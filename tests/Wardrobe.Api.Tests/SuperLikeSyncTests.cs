using System.Text.Json;
using Wardrobe.Api.Tests.Fakes;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class SuperLikeSyncTests
{
    [Theory]
    [InlineData(OutfitPreferenceValue.Dislike, false)]
    [InlineData(null, true)]
    public async Task SuperLikeRejectsStrengthOnDislikeOrTombstone(OutfitPreferenceValue? value, bool deleted)
    {
        await using var h = await Seed();
        var operation = Vote(h, value, true) with { Kind=deleted ? SyncOperationKind.Delete : SyncOperationKind.Upsert };
        var receipt = Assert.Single(await h.Service.PushAsync(h.OwnerId,h.DeviceId,new([operation]) { RecommendationProtocol=2 },default));
        Assert.Equal(SyncApplyStatus.Rejected,receipt.Status);
        Assert.Equal("invalid_payload",receipt.Detail);
        Assert.Empty((await h.Service.GetOutfitPreferencesAsync(h.OwnerId,default)).Preferences);
    }

    [Fact]
    public async Task SuperLikeRoundTripsReplaysAndKeepsLegacyLikeValue()
    {
        await using var h = await Seed();
        var vote=Vote(h,OutfitPreferenceValue.Like,true);
        var request=new SyncPushRequest([vote]) {RecommendationProtocol=2};
        Assert.Equal(SyncApplyStatus.Applied,Assert.Single(await h.Service.PushAsync(h.OwnerId,h.DeviceId,request,default)).Status);
        Assert.Equal(SyncApplyStatus.Applied,Assert.Single(await h.Service.PushAsync(h.OwnerId,h.DeviceId,request,default)).Status);
        var saved=Assert.Single((await h.Service.GetOutfitPreferencesAsync(h.OwnerId,default)).Preferences);
        Assert.True(saved.IsSuperLike); Assert.Equal(OutfitPreferenceValue.Like,saved.Value);
        Assert.Equal(1,saved.Version); Assert.Equal(0,saved.SuperLikeProtocol);
        var legacy=JsonSerializer.Deserialize<LegacyPreference>(JsonSerializer.Serialize(saved,JsonSerializerOptions.Web),JsonSerializerOptions.Web)!;
        Assert.Equal(OutfitPreferenceValue.Like,legacy.Value);
        var changed=vote with{PayloadJson=JsonSerializer.Serialize(JsonSerializer.Deserialize<OutfitPreferenceSnapshot>(vote.PayloadJson,JsonSerializerOptions.Web)! with{IsSuperLike=false},JsonSerializerOptions.Web)};
        Assert.Equal("preference_replay_mismatch",Assert.Single(await h.Service.PushAsync(h.OwnerId,h.DeviceId,new([changed]){RecommendationProtocol=2},default)).Detail);
    }

    [Fact]
    public async Task SuperLikeConditionalUndoRestoresNormalLikeAndProtectsWinner()
    {
        await using var h=await Seed();
        var normal=Vote(h,OutfitPreferenceValue.Like,false);
        var strong=Vote(h,OutfitPreferenceValue.Like,true,1,normal.OperationId);
        var undo=Vote(h,OutfitPreferenceValue.Like,false,2,strong.OperationId);
        var receipts=await h.Service.PushAsync(h.OwnerId,h.DeviceId,new([normal,strong,undo]){RecommendationProtocol=2},default);
        Assert.All(receipts,r=>Assert.Equal(SyncApplyStatus.Applied,r.Status));
        var restored=Assert.Single((await h.Service.GetOutfitPreferencesAsync(h.OwnerId,default)).Preferences);
        Assert.False(restored.IsSuperLike);Assert.Equal(OutfitPreferenceValue.Like,restored.Value);Assert.Equal(3,restored.Version);
        var winner=Vote(h,OutfitPreferenceValue.Like,true,3);
        await h.Service.PushAsync(h.OwnerId,h.DeviceId,new([winner]){RecommendationProtocol=2},default);
        var stale=Vote(h,null,false,4,strong.OperationId);
        Assert.Equal("preference_dependency_changed",Assert.Single(await h.Service.PushAsync(h.OwnerId,h.DeviceId,new([stale]){RecommendationProtocol=2},default)).Detail);
        Assert.True(Assert.Single((await h.Service.GetOutfitPreferencesAsync(h.OwnerId,default)).Preferences).IsSuperLike);
    }

    [Fact]
    public async Task SuperLikeRequiresDeclaredStrengthProtocolAndConditionalProtocol()
    {
        await using var h=await Seed();
        var vote=Vote(h,OutfitPreferenceValue.Like,true);
        var value=JsonSerializer.Deserialize<OutfitPreferenceSnapshot>(vote.PayloadJson,JsonSerializerOptions.Web)!;
        foreach(var invalid in new[]{value with{SuperLikeProtocol=0},value with{SuperLikeProtocol=9},value with{PreferenceProtocol=0}})
        {
            var changed=vote with{OperationId=Guid.NewGuid(),PayloadJson=JsonSerializer.Serialize(invalid,JsonSerializerOptions.Web)};
            Assert.Equal(SyncApplyStatus.Rejected,Assert.Single(await h.Service.PushAsync(h.OwnerId,h.DeviceId,new([changed]){RecommendationProtocol=2},default)).Status);
        }
    }

    private sealed record LegacyPreference(string Key,IReadOnlyList<string> ItemIds,OutfitPreferenceValue? Value,bool IsDeleted,long Version);
    private static async Task<GarmentSyncHarness> Seed()
    {
        var h=await GarmentSyncHarness.CreateAsync(DateTimeOffset.Parse("2026-11-08T12:00:00Z"));
        await h.Service.PushAsync(h.OwnerId,h.DeviceId,new([SyncFixtures.GarmentOperation(h.DeviceId,Guid.NewGuid(),changedAt:h.Clock.UtcNow)]),default);
        return h;
    }
    private static SyncOperation Vote(GarmentSyncHarness h,OutfitPreferenceValue? value,bool strong,long version=0,Guid? previous=null)
    {
        var id=h.Db.EntityStates.First(s=>s.EntityKind==SyncEntityKind.Garment).EntityId;
        var key=OutfitPreferenceKey.Create([id]);
        var snapshot=new OutfitPreferenceSnapshot(key,[id],value,value is null,version){IsSuperLike=strong,SuperLikeProtocol=1,PreferenceProtocol=2,PreviousPreferenceOperationId=previous};
        return new(Guid.NewGuid(),h.DeviceId,SyncEntityKind.OutfitPreference,key,value is null?SyncOperationKind.Delete:SyncOperationKind.Upsert,version,h.Clock.UtcNow,JsonSerializer.Serialize(snapshot,JsonSerializerOptions.Web));
    }
}
