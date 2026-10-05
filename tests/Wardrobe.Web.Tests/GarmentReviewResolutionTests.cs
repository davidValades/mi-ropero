using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;
public class GarmentReviewResolutionTests
{
    [Fact]
    public async Task OutfitRejectionCanBeDiscardedWithoutDeletingRemoteOutfit()
    {
        var initial = WebFixtures.OutfitReadyWardrobe();
        var outfit = new OutfitSnapshot("LOOK", "Remoto", ["W001","W002","W003"],false,2);
        var op = GarmentPendingSyncTests.Operation(initial,SyncEntityKind.Outfit,"LOOK",outfit with { Name="Mi intento" });
        var merged = LocalWardrobeState.ApplyRemote(initial with { Outbox=[op] }, [new(op.OperationId,SyncApplyStatus.Rejected,2,"conflict_lost")],
            new(2,[new(2,SyncEntityKind.Outfit,"LOOK",SyncOperationKind.Upsert,2,op.ClientChangedAtUtc,JsonSerializer.Serialize(outfit,GarmentPendingSyncTests.Json))]));
        var store=new FakeLocalWardrobeStore(); await store.SaveSnapshotAsync(merged,default);
        var state=new PwaWardrobeState(store,new(new FakeWardrobeApiClient(),store)); await state.DiscardReviewAsync(op.OperationId,default);
        Assert.Equal("Remoto",(await store.ReadAsync(default)).Outfits["LOOK"].Name); Assert.Empty((await store.ReadAsync(default)).ChangeReviews);
    }

    [Fact]
    public async Task ConfirmedAbsentWearCanBeExplicitlyResentWithNewIdentity()
    {
        var initial=WebFixtures.OutfitReadyWardrobe(); var wear=new WearSnapshot("W001",new(2026,10,5),false,0);
        var op=GarmentPendingSyncTests.Operation(initial,SyncEntityKind.Wear,"W001|2026-10-05",wear);
        var rejected=LocalWardrobeState.ApplyRemote(initial with {Outbox=[op]},[new(op.OperationId,SyncApplyStatus.Rejected,0,"invalid_payload")],new(0,[]),authoritativeFullPull:true);
        var store=new FakeLocalWardrobeStore(); await store.SaveSnapshotAsync(rejected,default);
        var state=new PwaWardrobeState(store,new(new FakeWardrobeApiClient(),store),clientDateProvider:new FakeClientDateProvider());
        await state.ResendReviewAsync(op.OperationId,null,default);
        var next=await store.ReadAsync(default); Assert.Single(next.WearHistory); Assert.Empty(next.ChangeReviews);
        Assert.NotEqual(op.OperationId,next.Outbox.Single().OperationId); Assert.Equal(0,next.Outbox.Single().BaseVersion);
    }
    [Fact]
    public async Task ResendRequiresReviewedRemoteAndGetsNewOperationIdentity()
    {
        var (store, oldId) = await RejectedGarmentAsync(false);
        var persisted = await store.ReadAsync(default); var remote = persisted.Garments["W001"];
        var session = GarmentEditorSession.Open(remote); session.Update(session.Values with { Size = "XXL" });
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store), clientDateProvider: new FakeClientDateProvider());
        await state.ResendReviewAsync(oldId, session, default);
        var next = await store.ReadAsync(default); var op = Assert.Single(next.Outbox);
        Assert.NotEqual(oldId, op.OperationId); Assert.Equal(2, op.BaseVersion); Assert.Empty(next.ChangeReviews);
        Assert.Equal("XXL", next.Garments["W001"].Size); Assert.Equal(remote.Photos, next.Garments["W001"].Photos);
        Assert.False(session.IsDirty); Assert.Contains(op.OperationId, next.PendingBasePayloads.Keys);
    }

    [Fact]
    public async Task DeletedRemoteCannotBeResent()
    {
        var (store, id) = await RejectedGarmentAsync(true);
        var remote = (await store.ReadAsync(default)).Garments["W001"];
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store), clientDateProvider: new FakeClientDateProvider());
        await Assert.ThrowsAsync<GarmentChangedException>(() => state.ResendReviewAsync(id, GarmentEditorSession.Open(remote), default));
        Assert.Single((await store.ReadAsync(default)).ChangeReviews); Assert.Empty((await store.ReadAsync(default)).Outbox);
    }

    [Fact]
    public async Task DiscardDoesNotOverwriteLaterLocalSave()
    {
        var (store, id) = await RejectedGarmentAsync(false); var current = await store.ReadAsync(default);
        var garments = current.Garments.ToDictionary(x => x.Key, x => x.Value);
        garments["W001"] = garments["W001"] with { Size = "S", Version = 3 };
        await store.SaveSnapshotAsync(current with { Garments = garments }, default);
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store));
        await state.DiscardReviewAsync(id, default);
        Assert.Equal("S", (await store.ReadAsync(default)).Garments["W001"].Size);
        Assert.Empty((await store.ReadAsync(default)).ChangeReviews);
    }

    [Fact]
    public async Task UnknownRemoteCannotBePresentedAsRestored()
    {
        var (store, id) = await RejectedGarmentAsync(false); var current = await store.ReadAsync(default);
        await store.SaveSnapshotAsync(current with { ChangeReviews = [current.ChangeReviews[0] with { RemotePayloadJson = null }] }, default);
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store));
        await Assert.ThrowsAsync<InvalidOperationException>(() => state.DiscardReviewAsync(id, default));
        Assert.Single((await store.ReadAsync(default)).ChangeReviews);
    }

    private static async Task<(FakeLocalWardrobeStore, Guid)> RejectedGarmentAsync(bool deleted)
    {
        var initial = WebFixtures.OutfitReadyWardrobe(); var source = initial.Garments["W001"];
        var op = GarmentPendingSyncTests.Operation(initial, SyncEntityKind.Garment, source.Id, source with { Size = "XL" });
        var next = LocalWardrobeState.ApplyRemote(initial with { Outbox = [op], PendingBasePayloads = new Dictionary<Guid, string> { [op.OperationId] = JsonSerializer.Serialize(source, GarmentPendingSyncTests.Json) } },
            [new(op.OperationId, SyncApplyStatus.Rejected, 2, "conflict_lost")], new(2, [new(2, SyncEntityKind.Garment, source.Id,
                deleted ? SyncOperationKind.Delete : SyncOperationKind.Upsert, 2, op.ClientChangedAtUtc, JsonSerializer.Serialize(source with { Size = "M" }, GarmentPendingSyncTests.Json))]));
        var store = new FakeLocalWardrobeStore(); await store.SaveSnapshotAsync(next, default); return (store, op.OperationId);
    }
}
