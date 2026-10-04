using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class LayeredOutfitSessionTests
{
    private static LocalWardrobeState Catalog(params string[] ids)
    {
        var local = WebFixtures.EditingWardrobe(ids);
        return local with { Garments = new Dictionary<string, GarmentSnapshot>(local.Garments)
        { ["W003"] = local.Garments["W003"] with { PrimaryColor = ColorFamily.White, Colors = "White" },
          ["J1"] = local.Garments["W004"] with { Id = "J1", Category = "Jersey" },
          ["J2"] = local.Garments["W004"] with { Id = "J2", Category = "Sudadera" } } };
    }

    [Fact]
    public async Task FiveLayerOutfitReopensAndSavesWithoutLosingIds()
    {
        var catalog = Catalog("W001", "J1", "W002", "W003", "W007");
        var session = OutfitEditorSession.Open(catalog, "O001", OutfitEditMode.Edit);
        Assert.True(session.CanEdit);
        Assert.Equal("J1", session.Composer!.Selected(OutfitSlot.MidLayer)!.Id);
        var store = new FakeLocalWardrobeStore(); await store.SaveSnapshotAsync(catalog, CancellationToken.None);
        var saved = await new PwaWardrobeState(store, new WebSyncClient(new FakeWardrobeApiClient(), store)).SaveOutfitAsync(session, CancellationToken.None);
        Assert.Equal(new[] { "J1", "W001", "W002", "W003", "W007" }, saved.ItemIds.Order());
    }

    [Fact]
    public void ChangeOnlySweaterAndUndoPreserveAllOtherPieces()
    {
        var session = OutfitEditorSession.Open(Catalog("W004", "J1", "W002", "W003"), "O001", OutfitEditMode.Edit);
        session.SelectVariationStyle(PaletteIntent.Related);
        session.SetChangeSelected(OutfitSlot.MidLayer, true);
        Assert.Equal(1, session.ChangeSelected());
        Assert.Equal("J2", session.Composer!.Selected(OutfitSlot.MidLayer)!.Id);
        Assert.Equal(new[] { "J2", "W002", "W003", "W004" }, session.IntendedIds.Order());
        Assert.True(session.UndoVariation());
        Assert.Equal(new[] { "J1", "W002", "W003", "W004" }, session.IntendedIds.Order());
    }

    [Fact]
    public void DuplicateMidLayerIsBlockedWithoutDiscardingIds()
    {
        var session = OutfitEditorSession.Open(Catalog("W004", "J1", "J2", "W002", "W003"), "O001", OutfitEditMode.Edit);
        Assert.False(session.CanEdit);
        Assert.Equal(5, session.IntendedIds.Count);
    }

    [Fact]
    public async Task ExplicitDraftSavePreservesIncompleteSelection()
    {
        var catalog = Catalog("W004", "J1");
        var session = OutfitEditorSession.Open(catalog, "O001", OutfitEditMode.Edit);
        var store = new FakeLocalWardrobeStore(); await store.SaveSnapshotAsync(catalog, CancellationToken.None);
        var state = new PwaWardrobeState(store, new WebSyncClient(new FakeWardrobeApiClient(), store));
        await Assert.ThrowsAsync<InvalidOperationException>(() => state.SaveOutfitAsync(session, CancellationToken.None));
        var saved = await state.SaveDraftAsync(session, CancellationToken.None);
        Assert.Equal(new[] { "J1", "W004" }, saved.ItemIds.Order());
        Assert.False(OutfitEditorSession.Open(await store.ReadAsync(CancellationToken.None), "O001", OutfitEditMode.Edit).Composer!.Build().IsComplete);
    }
}
