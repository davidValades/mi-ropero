using Wardrobe.Domain;
using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Tests.Fakes;
using Wardrobe.Contracts;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class QuickWearDraftTests
{
    [Theory]
    [InlineData("Jersey")]
    [InlineData("Sudadera")]
    public async Task UnsavedWearKeepsLayersAndFootwearOutOfAutomaticLaundry(string category)
    {
        var original = WebFixtures.EditingWardrobe();
        var garments = original.Garments.ToDictionary();
        garments["W004"] = garments["W004"] with { Category = category };
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(original with { Garments = garments }, default);
        var state = new PwaWardrobeState(store, new WebSyncClient(new FakeWardrobeApiClient(), store));
        await state.LoadAsync(default);
        await state.RecordOutfitWearTodayAsync(["W001", "W002", "W003", "W004"], null, default);
        var saved = await store.ReadAsync(default);
        Assert.Equal(new[] { "W001", "W002", "W003", "W004" }, saved.WearHistory.Select(w=>w.ItemId).Order());
        Assert.NotNull(saved.Garments["W001"].Laundry);
        Assert.Null(saved.Garments["W002"].Laundry);
        Assert.Null(saved.Garments["W003"].Laundry);
        Assert.Null(saved.Garments["W004"].Laundry);
        Assert.Equal(Availability.Available, saved.Garments["W004"].Availability);
        Assert.Equal(original.Outfits["O001"], saved.Outfits["O001"]);
        Assert.Equal(SyncEntityKind.Wear, Assert.Single(saved.Outbox.Select(o=>o.EntityKind).Distinct()));
    }

    [Fact]
    public void WornUnnamedDraftCanLeaveAndFurtherChangesStillRequireSaving()
    {
        var draft = OutfitEditorSession.FromProposal(WebFixtures.EditingWardrobe(), "W001", ["W001", "W002", "W003"], OutfitOccasion.Daily);
        draft.Choose(OutfitSlot.Base, "W004");
        Assert.True(draft.IsDirty);
        draft.AcknowledgeWornDraft(draft.IntendedIds.ToArray());
        Assert.False(draft.IsDirty);
        Assert.Equal("", draft.Name);
        draft.Choose(OutfitSlot.Base, "W001");
        Assert.True(draft.IsDirty);
    }

    [Theory]
    [InlineData("named")]
    [InlineData("saved-edit")]
    [InlineData("partial")]
    public void WearingDoesNotDiscardNamedEditedOrPartiallyUsedDraft(string kind)
    {
        var catalog = WebFixtures.EditingWardrobe();
        var draft = kind == "saved-edit" ? OutfitEditorSession.Open(catalog, "O001", OutfitEditMode.Edit)
            : OutfitEditorSession.FromProposal(catalog, "W001", ["W001", "W002", "W003"], OutfitOccasion.Daily);
        if (kind == "saved-edit") draft.Name = "";
        else draft.Choose(OutfitSlot.Base, "W004");
        if (kind == "named") draft.Name = "Para guardar después";
        draft.AcknowledgeWornDraft(kind == "partial" ? ["W004"] : draft.IntendedIds.ToArray());
        Assert.True(draft.IsDirty);
        Assert.Equal(new[] { "W001", "W002", "W003" }, catalog.Outfits["O001"].ItemIds);
    }
}
