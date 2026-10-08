using Wardrobe.Domain;
using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Today;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class OutfitEditorSessionTests
{
    [Fact]
    public async Task TodaySaveAfterReferenceReplacementPersistsExactDraftWithoutChangingOriginalOutfit()
    {
        var store = new FakeLocalWardrobeStore();
        var catalog = WebFixtures.EditingWardrobe();
        await store.SaveSnapshotAsync(catalog,default);
        var state = new PwaWardrobeState(store,new WebSyncClient(new FakeWardrobeApiClient(),store),new TodayClock());
        var session = OutfitEditorSession.FromProposal(catalog,"W001",["W001","W002","W003"],OutfitOccasion.Daily);
        session.Choose(OutfitSlot.Base,"W004");
        session.SetPieceLocked(OutfitSlot.Footwear,true);
        session.Name="Idea adaptada";
        var saved=await state.SaveOutfitAsync(session,default);
        var persisted=await store.ReadAsync(default);
        Assert.Equal(new[]{"W002","W003","W004"},saved.ItemIds.Order());
        Assert.Equal(saved,persisted.Outfits[saved.Id]);
        var payload=System.Text.Json.JsonSerializer.Deserialize<Wardrobe.Contracts.OutfitSnapshot>(Assert.Single(persisted.Outbox).PayloadJson,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
        Assert.Equal(new[]{"W002","W003","W004"},payload.ItemIds.Order());
        Assert.Equal(catalog.Outfits["O001"],persisted.Outfits["O001"]);
        Assert.Equal(catalog.Garments.OrderBy(p=>p.Key),persisted.Garments.OrderBy(p=>p.Key));
        Assert.True(session.Composer!.IsLocked(OutfitSlot.Footwear));
        Assert.False(session.IsDirty);
    }

    [Fact]
    public async Task TodayProposalSavesAsNewOfflineOutfitWithoutWeatherOrSourceMutation()
    {
        var store = new FakeLocalWardrobeStore();
        var catalog = WebFixtures.EditingWardrobe();
        await store.SaveSnapshotAsync(catalog, default);
        var state = new PwaWardrobeState(store, new WebSyncClient(new FakeWardrobeApiClient(), store), new TodayClock());
        var session = OutfitEditorSession.FromProposal(catalog, "W001", ["W001", "W002", "W003"], OutfitOccasion.Daily);
        Assert.Empty((await store.ReadAsync(default)).Outbox);
        session.Name = "Para hoy";
        var saved = await state.SaveOutfitAsync(session, default);
        var persisted = await store.ReadAsync(default);
        Assert.NotEqual("O001", saved.Id);
        Assert.Equal(catalog.Outfits["O001"], persisted.Outfits["O001"]);
        Assert.Equal(2, persisted.Outfits.Count);
        Assert.Equal(0, Assert.Single(persisted.Outbox).BaseVersion);
        Assert.DoesNotContain("weather", persisted.Outbox[0].PayloadJson, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(persisted.WearHistory);
        Assert.False(session.IsDirty);
    }
    [Fact]
    public void MissingReferenceCanBeExplicitlyReplacedInEmptySlot()
    {
        var session = OutfitEditorSession.Open(WebFixtures.EditingWardrobe("W001", "LOST", "W003"), "O001", OutfitEditMode.Edit);
        Assert.True(session.CanEdit);
        session.Choose(OutfitSlot.Bottoms, "W002");
        Assert.DoesNotContain("LOST", session.IntendedIds);
        Assert.Empty(session.Issues);
    }

    [Fact]
    public void RefreshPreservesDraftAndDoesNotMarkCleanSessionDirty()
    {
        var local = WebFixtures.EditingWardrobe();
        var session = OutfitEditorSession.Open(local, "O001", OutfitEditMode.Edit);
        session.Refresh(local);
        Assert.False(session.IsDirty);
        session.Name = "Borrador";
        session.Choose(OutfitSlot.Outerwear, "W007");
        session.Refresh(local);
        Assert.Equal("Borrador", session.Name);
        Assert.Equal("W007", session.Composer!.Selected(OutfitSlot.Outerwear)!.Id);
    }
    [Fact]
    public void EditLoadsExactPiecesWithoutAutofill()
    {
        var local = WebFixtures.EditingWardrobe("W001", "W003");
        var session = OutfitEditorSession.Open(local, "O001", OutfitEditMode.Edit);
        Assert.Equal(["W001", "W003"], session.Composer!.Build().Items.Select(item => item.Id).Order());
        Assert.Equal([OutfitSlot.Bottoms], session.Composer.Build().MissingGroups);
        Assert.Equal("Mi conjunto", session.Name);
        Assert.False(session.IsDirty);
        Assert.Null(session.ActiveStyle);
    }

    [Theory]
    [InlineData("W001", "W004", "W003")]
    [InlineData("W001", "W002", "W008")]
    public void UnknownOrDuplicateSlotsBlockEditingWithoutDroppingIds(string first, string second, string third)
    {
        var local = WebFixtures.EditingWardrobe(first, second, third);
        var session = OutfitEditorSession.Open(local, "O001", OutfitEditMode.Edit);
        Assert.False(session.CanEdit);
        Assert.Equal([first, second, third], session.Source!.ItemIds);
        Assert.NotEmpty(session.Issues);
        Assert.False(session.IsDirty);
    }

    [Fact]
    public void MissingBaseRequiresExplicitRepair()
    {
        var local = WebFixtures.EditingWardrobe();
        var garments = new Dictionary<string, Wardrobe.Contracts.GarmentSnapshot>(local.Garments);
        garments["W001"] = garments["W001"] with { IsDeleted = true };
        local = local with { Garments = garments };
        var session = OutfitEditorSession.Open(local, "O001", OutfitEditMode.Edit);
        Assert.True(session.RequiresBaseRepair);
        Assert.Null(session.Composer);
        session.RepairBase("W004");
        Assert.False(session.RequiresBaseRepair);
        Assert.True(session.IsDirty);
        Assert.Equal(["W002", "W003", "W004"], session.Composer!.Build().Items.Select(item => item.Id).Order());
    }

    [Fact]
    public void SwimwearRepairDoesNotTurnIntoTrouserOutfit()
    {
        var local = WebFixtures.EditingWardrobe("W004", "W005", "W003");
        var garments = new Dictionary<string, Wardrobe.Contracts.GarmentSnapshot>(local.Garments);
        garments["W005"] = garments["W005"] with { Availability = Availability.Laundry };
        var session = OutfitEditorSession.Open(local with { Garments = garments }, "O001", OutfitEditMode.Edit);
        Assert.Equal(OutfitSlot.Swimwear, session.RequiredRepairGroup);
        Assert.Throws<ArgumentException>(() => session.RepairBase("W002"));
        session.RepairBase("W006");
        Assert.Equal([OutfitSlot.Base, OutfitSlot.Swimwear, OutfitSlot.Footwear], session.Composer!.ActiveSlots);
        Assert.Equal(["W003", "W004", "W006"], session.Composer.Build().Items.Select(item => item.Id).Order());
    }

    [Fact]
    public void CopyDraftRetainsUnsavedSelectionWithoutMutatingOtherSessions()
    {
        var local = WebFixtures.EditingWardrobe();
        var first = OutfitEditorSession.Create(local, "W002");
        first.Name = "Personalizado";
        first.Choose(OutfitSlot.Base, "W004");
        var copy = first.CopyDraft();
        Assert.Equal(OutfitEditMode.Duplicate, copy.Mode);
        Assert.Equal("Personalizado — copia", copy.Name);
        Assert.Equal("W004", copy.Composer!.Selected(OutfitSlot.Base)!.Id);
        copy.Choose(OutfitSlot.Base, "W001");
        Assert.Equal("W004", first.Composer!.Selected(OutfitSlot.Base)!.Id);
        Assert.True(first.IsDirty);
    }
}
