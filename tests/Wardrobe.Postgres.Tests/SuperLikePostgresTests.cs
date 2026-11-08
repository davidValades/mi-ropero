using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Wardrobe.Api.Application;
using Wardrobe.Api.Tests.Fakes;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Postgres.Tests;

public sealed class SuperLikePostgresTests
{
    [Fact]
    public async Task SuperLikePersistsAcrossConnectionsAndStaleUndoCannotReplaceWinner()
    {
        await using var fixture=await PostgresLaundryFixture.CreateAsync();
        await using(var db=fixture.CreateContext())
        {
            var garment=new GarmentSnapshot("W1","Camisa",null,null,null,"L",null,null,null,null,null,null,null,null,null,
                Condition.New,Availability.Available,SleeveLength.Long,null,false,null,1,[]);
            db.EntityStates.Add(new(){OwnerId=fixture.OwnerId,EntityKind=SyncEntityKind.Garment,EntityId="W1",Version=1,PayloadJson=JsonSerializer.Serialize(garment,JsonSerializerOptions.Web)});
            await db.SaveChangesAsync();
        }
        var key=OutfitPreferenceKey.Create(["W1"]);
        SyncOperation Vote(bool strong,long version,Guid? previous=null)=>new(Guid.NewGuid(),fixture.DeviceId,SyncEntityKind.OutfitPreference,key,SyncOperationKind.Upsert,version,PostgresLaundryFixture.Now,
            JsonSerializer.Serialize(new OutfitPreferenceSnapshot(key,["W1"],OutfitPreferenceValue.Like,false,version){IsSuperLike=strong,SuperLikeProtocol=1,PreferenceProtocol=2,PreviousPreferenceOperationId=previous},JsonSerializerOptions.Web));
        async Task<IReadOnlyList<SyncOperationReceipt>> Push(params SyncOperation[] operations)
        {
            await using var db=fixture.CreateContext();
            return await new SyncApplicationService(db,new FixedLaundryClock(),new InMemoryBlobStore()).PushAsync(fixture.OwnerId,fixture.DeviceId,new(operations){RecommendationProtocol=2},default);
        }
        var normal=Vote(false,0);var strong=Vote(true,1,normal.OperationId);var undo=Vote(false,2,strong.OperationId);
        Assert.All(await Push(normal,strong),r=>Assert.Equal(SyncApplyStatus.Applied,r.Status));
        await using(var db=fixture.CreateContext())
            Assert.True(JsonSerializer.Deserialize<OutfitPreferenceSnapshot>((await db.OutfitPreferences.SingleAsync()).PayloadJson,JsonSerializerOptions.Web)!.IsSuperLike);
        Assert.Equal(SyncApplyStatus.Applied,Assert.Single(await Push(undo)).Status);
        var winner=Vote(true,3);Assert.Equal(SyncApplyStatus.Applied,Assert.Single(await Push(winner)).Status);
        Assert.Equal(SyncApplyStatus.Applied,Assert.Single(await Push(winner)).Status);
        var stale=Vote(false,4,strong.OperationId);
        Assert.Equal("preference_dependency_changed",Assert.Single(await Push(stale)).Detail);
        await using var check=fixture.CreateContext();
        var saved=JsonSerializer.Deserialize<OutfitPreferenceSnapshot>((await check.OutfitPreferences.SingleAsync()).PayloadJson,JsonSerializerOptions.Web)!;
        Assert.True(saved.IsSuperLike);Assert.Equal(4,saved.Version);Assert.Equal(0,saved.SuperLikeProtocol);
    }
}
