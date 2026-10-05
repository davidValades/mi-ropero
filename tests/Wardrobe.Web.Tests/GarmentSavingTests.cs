using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;
public class GarmentSavingTests
{
    [Fact]
    public async Task ContentionStopsAfterFiveAttemptsWithStableOperationId()
    {
        var source = WebFixtures.OutfitReadyWardrobe(); var inner = new FakeLocalWardrobeStore(); await inner.SaveSnapshotAsync(source, default);
        var store = new ContendedLocalWardrobeStore(inner); var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store));
        var session = GarmentEditorSession.Open(source.Garments["W001"]); session.Update(session.Values with { Size = "XL" });
        await Assert.ThrowsAsync<Wardrobe.Web.Offline.LocalStoreContentionException>(() => state.SaveGarmentAsync(session, default));
        Assert.Equal(5, store.Attempts.Count); Assert.Single(store.Attempts.Select(s => s.Outbox.Single().OperationId).Distinct());
        Assert.True(session.IsDirty); Assert.Empty((await inner.ReadAsync(default)).Outbox);
    }
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task MissingDeviceOrDeletedGarmentCannotSave(bool missingDevice, bool deleted)
    {
        var source = WebFixtures.OutfitReadyWardrobe(); var garments = source.Garments.ToDictionary(x => x.Key, x => x.Value);
        garments["W001"] = garments["W001"] with { IsDeleted = deleted };
        source = source with { Garments = garments, DeviceId = missingDevice ? null : source.DeviceId };
        var store = new FakeLocalWardrobeStore(); await store.SaveSnapshotAsync(source, default);
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store));
        var session = GarmentEditorSession.Open(garments["W001"]); session.Update(session.Values with { Size = "XL" });
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => state.SaveGarmentAsync(session, default));
        Assert.Empty((await store.ReadAsync(default)).Outbox); Assert.True(session.IsDirty);
    }
    [Fact]
    public async Task MetadataAndOperationAreSavedTogether()
    {
        var store = new FakeLocalWardrobeStore(); var source = WebFixtures.OutfitReadyWardrobe();
        await store.SaveSnapshotAsync(source, default);
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store));
        var session = GarmentEditorSession.Open(source.Garments["W001"]); session.Update(session.Values with { Size = "XL" });
        var saved = await state.SaveGarmentAsync(session, default); var persisted = await store.ReadAsync(default);
        Assert.Equal("XL", persisted.Garments["W001"].Size); Assert.Equal(saved, persisted.Garments["W001"]);
        Assert.Single(persisted.Outbox); Assert.Single(persisted.PendingBasePayloads); Assert.False(session.IsDirty);
        Assert.Equal(source.Garments["W001"].Photos, saved.Photos);
    }
    [Fact]
    public async Task StorageFailurePreservesDirtyDraft()
    {
        var store = new FakeLocalWardrobeStore(); var source = WebFixtures.OutfitReadyWardrobe(); await store.SaveSnapshotAsync(source, default);
        store.FailWrites = true; var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store));
        var session = GarmentEditorSession.Open(source.Garments["W001"]); session.Update(session.Values with { Size = "XL" });
        await Assert.ThrowsAsync<IOException>(() => state.SaveGarmentAsync(session, default));
        Assert.True(session.IsDirty); Assert.Empty((await store.ReadAsync(default)).Outbox);
        Assert.Equal("L", (await store.ReadAsync(default)).Garments["W001"].Size);
    }
    [Fact]
    public async Task SameVersionLocalEditCannotBeOverwritten()
    {
        var store = new FakeLocalWardrobeStore(); var source = WebFixtures.OutfitReadyWardrobe(); await store.SaveSnapshotAsync(source, default);
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store));
        var first = GarmentEditorSession.Open(source.Garments["W001"]); var second = GarmentEditorSession.Open(source.Garments["W001"]);
        first.Update(first.Values with { Size = "XL" }); second.Update(second.Values with { Size = "S" });
        var secondTab = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store)); await secondTab.LoadAsync(default);
        await state.SaveGarmentAsync(first, default);
        await Assert.ThrowsAsync<GarmentChangedException>(() => secondTab.SaveGarmentAsync(second, default));
        Assert.Equal("XL",secondTab.Local.Garments["W001"].Size); Assert.Equal("S",second.Values.Size);
        Assert.Equal("XL", (await store.ReadAsync(default)).Garments["W001"].Size);
    }
}
