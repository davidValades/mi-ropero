using System.Text.Json;
using Wardrobe.Api.Application;
using Wardrobe.Api.Storage;
using Wardrobe.Api.Tests.Fakes;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Wardrobe.Postgres.Tests;

public sealed class DiscoverPreferencePostgresTests
{
    [Fact]
    public async Task FailedPredecessorDoesNotAuthorizeUndoOfAnotherDeviceWinningReaction()
    {
        await using var fixture = await PostgresLaundryFixture.CreateAsync();
        var key = OutfitPreferenceKey.Create(["W1"]);
        await using (var db = fixture.CreateContext())
        {
            var garment = new GarmentSnapshot("W1","Camisa",null,null,null,"L",null,null,null,null,null,null,null,null,null,
                Condition.New,Availability.Available,SleeveLength.Long,null,false,null,1,[]);
            db.EntityStates.Add(new(){OwnerId=fixture.OwnerId,EntityKind=SyncEntityKind.Garment,EntityId="W1",Version=1,PayloadJson=JsonSerializer.Serialize(garment)});
            await db.SaveChangesAsync();
        }
        SyncOperation Vote(OutfitPreferenceValue? value,long version=0,Guid? previous=null) => new(Guid.NewGuid(),fixture.DeviceId,SyncEntityKind.OutfitPreference,
            key,value is null?SyncOperationKind.Delete:SyncOperationKind.Upsert,version,PostgresLaundryFixture.Now,
            JsonSerializer.Serialize(new OutfitPreferenceSnapshot(key,["W1"],value,value is null,version){PreferenceProtocol=2,PreviousPreferenceOperationId=previous},JsonSerializerOptions.Web));
        async Task<IReadOnlyList<SyncOperationReceipt>> Push(params SyncOperation[] operations)
        {
            await using var db=fixture.CreateContext();
            return await new SyncApplicationService(db,new FixedLaundryClock(),new InMemoryBlobStore())
                .PushAsync(fixture.OwnerId,fixture.DeviceId,new(operations){RecommendationProtocol=2},default);
        }
        var winner=Vote(OutfitPreferenceValue.Dislike);
        Assert.Equal(SyncApplyStatus.Applied,Assert.Single(await Push(winner)).Status);
        var stale=Vote(OutfitPreferenceValue.Like);
        var undo=Vote(null,1,stale.OperationId);
        var result=await Push(stale,undo);
        Assert.All(result,r=>Assert.Equal(SyncApplyStatus.Rejected,r.Status));
        Assert.Equal("preference_dependency_changed",result[1].Detail);
        await using var check=fixture.CreateContext();
        var stored=JsonSerializer.Deserialize<OutfitPreferenceSnapshot>((await check.OutfitPreferences.SingleAsync()).PayloadJson,JsonSerializerOptions.Web)!;
        Assert.Equal(OutfitPreferenceValue.Dislike,stored.Value); Assert.Equal(1,stored.Version); Assert.False(stored.IsDeleted);
    }
}
