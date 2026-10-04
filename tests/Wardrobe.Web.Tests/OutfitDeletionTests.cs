using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class OutfitDeletionTests
{
    [Fact]
    public async Task DeleteOutfitPersistsTombstoneAndOutboxAtomically()
    {
        var store = new FakeLocalWardrobeStore();
        var before = WebFixtures.EditingWardrobe();
        await store.SaveSnapshotAsync(before, CancellationToken.None);
        var state = State(store);
        await state.DeleteOutfitAsync(before.Outfits["O001"], CancellationToken.None);
        var after = await store.ReadAsync(CancellationToken.None);
        Assert.True(after.Outfits["O001"].IsDeleted);
        var operation = Assert.Single(after.Outbox);
        Assert.Equal(SyncOperationKind.Delete, operation.Kind);
        Assert.Equal(7, operation.BaseVersion);
        Assert.Equal("O001", operation.EntityId);
        Assert.True(JsonSerializer.Deserialize<OutfitSnapshot>(operation.PayloadJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.IsDeleted);
        Assert.Equal(before.Garments, after.Garments);
        Assert.Empty(state.FilterOutfits(null));
        await State(store).LoadAsync(CancellationToken.None);
        Assert.True((await store.ReadAsync(CancellationToken.None)).Outfits["O001"].IsDeleted);
    }

    [Fact]
    public async Task DeleteOutfitRejectsChangedVersion()
    {
        var store = new FakeLocalWardrobeStore();
        var before = WebFixtures.EditingWardrobe();
        var outfits = new Dictionary<string, OutfitSnapshot>(before.Outfits) { ["O001"] = before.Outfits["O001"] with { Name = "Otro nombre" } };
        await store.SaveSnapshotAsync(before with { Outfits = outfits }, CancellationToken.None);
        await Assert.ThrowsAsync<OutfitChangedException>(() => State(store).DeleteOutfitAsync(before.Outfits["O001"], CancellationToken.None));
        Assert.Empty((await store.ReadAsync(CancellationToken.None)).Outbox);
        Assert.False((await store.ReadAsync(CancellationToken.None)).Outfits["O001"].IsDeleted);
    }

    [Fact]
    public async Task RepeatedDeleteIsIdempotent()
    {
        var store = new FakeLocalWardrobeStore();
        var before = WebFixtures.EditingWardrobe();
        await store.SaveSnapshotAsync(before, CancellationToken.None);
        var state = State(store);
        await state.DeleteOutfitAsync(before.Outfits["O001"], CancellationToken.None);
        await state.DeleteOutfitAsync(before.Outfits["O001"], CancellationToken.None);
        Assert.Single((await store.ReadAsync(CancellationToken.None)).Outbox);
    }

    [Fact]
    public async Task PersistenceFailureLeavesOutfitVisible()
    {
        var store = new FakeLocalWardrobeStore();
        var before = WebFixtures.EditingWardrobe();
        await store.SaveSnapshotAsync(before, CancellationToken.None);
        var state = State(store);
        await state.LoadAsync(CancellationToken.None);
        store.FailWrites = true;
        await Assert.ThrowsAsync<IOException>(() => state.DeleteOutfitAsync(before.Outfits["O001"], CancellationToken.None));
        Assert.Single(state.FilterOutfits(null));
        Assert.Empty((await store.ReadAsync(CancellationToken.None)).Outbox);
        Assert.False((await store.ReadAsync(CancellationToken.None)).Outfits["O001"].IsDeleted);
    }

    private static PwaWardrobeState State(FakeLocalWardrobeStore store) => new(store, new WebSyncClient(new FakeWardrobeApiClient(), store));
}
