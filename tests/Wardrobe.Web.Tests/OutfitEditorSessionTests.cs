using Wardrobe.Domain;
using Wardrobe.Web.State;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class OutfitEditorSessionTests
{
    [Fact]
    public void MissingReferenceCanBeExplicitlyReplacedInEmptySlot()
    {
        var session = OutfitEditorSession.Open(WebFixtures.EditingWardrobe("W001", "LOST", "W003"), "O001", OutfitEditMode.Edit);
        Assert.True(session.CanEdit);
        session.Choose(CategoryGroup.Bottoms, "W002");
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
        session.Choose(CategoryGroup.Outerwear, "W007");
        session.Refresh(local);
        Assert.Equal("Borrador", session.Name);
        Assert.Equal("W007", session.Composer!.Selected(CategoryGroup.Outerwear)!.Id);
    }
    [Fact]
    public void EditLoadsExactPiecesWithoutAutofill()
    {
        var local = WebFixtures.EditingWardrobe("W001", "W003");
        var session = OutfitEditorSession.Open(local, "O001", OutfitEditMode.Edit);
        Assert.Equal(["W001", "W003"], session.Composer!.Build().Items.Select(item => item.Id).Order());
        Assert.Equal([CategoryGroup.Bottoms], session.Composer.Build().MissingGroups);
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
        Assert.Equal(CategoryGroup.Swimwear, session.RequiredRepairGroup);
        Assert.Throws<ArgumentException>(() => session.RepairBase("W002"));
        session.RepairBase("W006");
        Assert.Equal([CategoryGroup.Tops, CategoryGroup.Swimwear, CategoryGroup.Footwear], session.Composer!.ActiveSlots);
        Assert.Equal(["W003", "W004", "W006"], session.Composer.Build().Items.Select(item => item.Id).Order());
    }

    [Fact]
    public void CopyDraftRetainsUnsavedSelectionWithoutMutatingOtherSessions()
    {
        var local = WebFixtures.EditingWardrobe();
        var first = OutfitEditorSession.Create(local, "W002");
        first.Name = "Personalizado";
        first.Choose(CategoryGroup.Tops, "W004");
        var copy = first.CopyDraft();
        Assert.Equal(OutfitEditMode.Duplicate, copy.Mode);
        Assert.Equal("Personalizado — copia", copy.Name);
        Assert.Equal("W004", copy.Composer!.Selected(CategoryGroup.Tops)!.Id);
        copy.Choose(CategoryGroup.Tops, "W001");
        Assert.Equal("W004", first.Composer!.Selected(CategoryGroup.Tops)!.Id);
        Assert.True(first.IsDirty);
    }
}
