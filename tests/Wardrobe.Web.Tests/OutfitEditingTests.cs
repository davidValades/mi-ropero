using System.Text.Json;
using Wardrobe.Domain;
using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class OutfitEditingTests
{
    [Fact]
    public async Task EditKeepsIdAndQueuesKnownBaseVersion()
    {
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(WebFixtures.EditingWardrobe(), CancellationToken.None);
        var state = State(store);
        var session = OutfitEditorSession.Open(await store.ReadAsync(CancellationToken.None), "O001", OutfitEditMode.Edit);
        session.Name = "Editado";
        var saved = await state.SaveOutfitAsync(session, CancellationToken.None);
        var local = await store.ReadAsync(CancellationToken.None);
        Assert.Equal("O001", saved.Id);
        Assert.Single(local.Outfits);
        Assert.Equal("Editado", local.Outfits["O001"].Name);
        Assert.Equal(7, Assert.Single(local.Outbox).BaseVersion);
        Assert.False(session.IsDirty);
    }

    [Fact]
    public async Task DuplicateDoesNotPersistUntilSave()
    {
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(WebFixtures.EditingWardrobe(), CancellationToken.None);
        var session = OutfitEditorSession.Open(await store.ReadAsync(CancellationToken.None), "O001", OutfitEditMode.Duplicate);
        Assert.Single((await store.ReadAsync(CancellationToken.None)).Outfits);
        Assert.Empty((await store.ReadAsync(CancellationToken.None)).Outbox);
        var copy = await State(store).SaveOutfitAsync(session, CancellationToken.None);
        var local = await store.ReadAsync(CancellationToken.None);
        Assert.NotEqual("O001", copy.Id);
        Assert.Equal("Mi conjunto — copia", copy.Name);
        Assert.Equal("Mi conjunto", local.Outfits["O001"].Name);
        Assert.Equal(2, local.Outfits.Count);
        Assert.Equal(0, Assert.Single(local.Outbox).BaseVersion);
    }

    [Fact]
    public async Task FixedOrBackwardClockProducesIncreasingEditTimes()
    {
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(WebFixtures.EditingWardrobe(), CancellationToken.None);
        var state = State(store);
        var session = OutfitEditorSession.Open(await store.ReadAsync(CancellationToken.None), "O001", OutfitEditMode.Edit);
        session.Name = "Primera";
        await state.SaveOutfitAsync(session, CancellationToken.None);
        session.Name = "Última";
        await state.SaveOutfitAsync(session, CancellationToken.None);
        var operations = (await store.ReadAsync(CancellationToken.None)).Outbox;
        Assert.Equal(2, operations.Count);
        Assert.True(operations[1].ClientChangedAtUtc > operations[0].ClientChangedAtUtc);
        Assert.NotEqual(operations[0].OperationId, operations[1].OperationId);
        Assert.All(operations, operation => Assert.Equal(7, operation.BaseVersion));
        using var payload = JsonDocument.Parse(operations[1].PayloadJson);
        Assert.Equal("Última", payload.RootElement.GetProperty("name").GetString());
    }

    [Fact]
    public async Task StaleLocalEditRequiresReloadOrCopy()
    {
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(WebFixtures.EditingWardrobe(), CancellationToken.None);
        var state = State(store);
        var local = await store.ReadAsync(CancellationToken.None);
        var first = OutfitEditorSession.Open(local, "O001", OutfitEditMode.Edit);
        var stale = OutfitEditorSession.Open(local, "O001", OutfitEditMode.Edit);
        first.Name = "Otro guardado";
        await state.SaveOutfitAsync(first, CancellationToken.None);
        stale.Name = "Mi borrador";
        await Assert.ThrowsAsync<OutfitChangedException>(() => state.SaveOutfitAsync(stale, CancellationToken.None));
        Assert.Equal("Mi borrador", stale.Name);
        Assert.Single((await store.ReadAsync(CancellationToken.None)).Outbox);
        var copy = await state.SaveOutfitAsync(stale.CopyDraft(), CancellationToken.None);
        Assert.NotEqual("O001", copy.Id);
        Assert.Equal("Mi borrador — copia", copy.Name);
        Assert.Equal("Otro guardado", (await store.ReadAsync(CancellationToken.None)).Outfits["O001"].Name);
        stale.Reload(await store.ReadAsync(CancellationToken.None));
        Assert.Equal("Otro guardado", stale.Name);
        Assert.False(stale.IsDirty);
    }

    [Fact]
    public async Task SavingTwiceAfterCreationUpdatesSameOutfit()
    {
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(WebFixtures.OutfitReadyWardrobe(), CancellationToken.None);
        var state = State(store);
        var session = OutfitEditorSession.Create(await store.ReadAsync(CancellationToken.None), "W001");
        session.Choose(CategoryGroup.Bottoms, "W002");
        session.Choose(CategoryGroup.Footwear, "W003");
        session.Name = "Nuevo";
        var first = await state.SaveOutfitAsync(session, CancellationToken.None);
        session.Name = "Nuevo editado";
        var second = await state.SaveOutfitAsync(session, CancellationToken.None);
        Assert.Equal(first.Id, second.Id);
        Assert.Single((await store.ReadAsync(CancellationToken.None)).Outfits);
        Assert.Equal(OutfitEditMode.Edit, session.Mode);
    }

    [Fact]
    public async Task UnavailableSelectedCoatIsNotDroppedOnSave()
    {
        var store = new FakeLocalWardrobeStore();
        var local = WebFixtures.EditingWardrobe();
        await store.SaveSnapshotAsync(local, CancellationToken.None);
        var session = OutfitEditorSession.Open(local, "O001", OutfitEditMode.Edit);
        session.Choose(CategoryGroup.Outerwear, "W007");
        session.Name = "Con abrigo";
        var garments = new Dictionary<string, Wardrobe.Contracts.GarmentSnapshot>(local.Garments);
        garments["W007"] = garments["W007"] with { Availability = Availability.Laundry };
        var latest = local with { Garments = garments };
        await store.SaveSnapshotAsync(latest, CancellationToken.None);
        session.Refresh(latest);
        await Assert.ThrowsAsync<InvalidOperationException>(() => State(store).SaveOutfitAsync(session, CancellationToken.None));
        Assert.Empty((await store.ReadAsync(CancellationToken.None)).Outbox);
        session.Choose(CategoryGroup.Outerwear, null);
        await State(store).SaveOutfitAsync(session, CancellationToken.None);
        Assert.DoesNotContain("W007", (await store.ReadAsync(CancellationToken.None)).Outfits["O001"].ItemIds);
    }

    private static PwaWardrobeState State(FakeLocalWardrobeStore store) => new(store,
        new WebSyncClient(new FakeWardrobeApiClient(), store), new BackwardClock());

    private sealed class BackwardClock : TimeProvider
    {
        private int _calls;
        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 10, 2, 12, 0, 0, TimeSpan.Zero).AddSeconds(-_calls++);
    }
}
