using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class SelectiveVariationTests
{
    private static LocalWardrobeState Catalog(bool alternatives = true, bool coat = false)
    {
        var source = WebFixtures.EditingWardrobe();
        var garments = source.Garments.Where(p => p.Key is "W001" or "W002" or "W003" or "W007")
            .ToDictionary(p => p.Key, p => p.Value with { StyleProfile = GarmentStyleProfile.SmartCasual });
        garments["W001"] = garments["W001"] with { PrimaryColor = ColorFamily.Navy };
        garments["W002"] = garments["W002"] with { PrimaryColor = ColorFamily.LightBlue };
        garments["W003"] = garments["W003"] with { PrimaryColor = ColorFamily.Cream };
        garments["W007"] = garments["W007"] with { PrimaryColor = ColorFamily.Navy };
        if (alternatives)
        {
            garments["W009"] = garments["W002"] with { Id = "W009" };
            garments["W010"] = garments["W003"] with { Id = "W010" };
        }
        return source with { Garments = garments, Outfits = new Dictionary<string, OutfitSnapshot>
            { ["O001"] = source.Outfits["O001"] with { ItemIds = coat ? ["W001", "W002", "W003", "W007"] : ["W001", "W002", "W003"] } } };
    }

    // Reflection permits a compiling RED phase before the new draft API exists.
    private static T Read<T>(OutfitEditorSession session, string name)
    {
        var property = typeof(OutfitEditorSession).GetProperty(name);
        Assert.NotNull(property);
        return (T)property.GetValue(session)!;
    }
    private static object? Call(OutfitEditorSession session, string name, params object[] args)
    {
        var method = typeof(OutfitEditorSession).GetMethod(name);
        Assert.NotNull(method);
        return method.Invoke(session, args);
    }
    private static string[] Ids(OutfitEditorSession session) => session.IntendedIds.Order().ToArray();

    [Fact]
    public void ModeAndSelectionPrepareTheNextChangeWithoutEditingOutfit()
    {
        var session = OutfitEditorSession.Open(Catalog(), "O001", OutfitEditMode.Edit);
        Assert.Empty(Read<IReadOnlyCollection<OutfitSlot>>(session, "ChangeSlots"));
        Assert.Equal(0, Call(session, "ChangeSelected"));
        Call(session, "SelectVariationStyle", PaletteIntent.Related);
        Call(session, "SetChangeSelected", OutfitSlot.Bottoms, true);
        Assert.Equal(PaletteIntent.Related, Read<PaletteIntent>(session, "VariationStyle"));
        Assert.Equal(new[] { "W001", "W002", "W003" }, Ids(session));
        Assert.False(session.IsDirty);
        Assert.False(Read<bool>(session, "CanUndoVariation"));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void ChangingOnlyTrousersPreservesBaseFootwearAndOptionalCoat(bool coat)
    {
        var session = OutfitEditorSession.Open(Catalog(coat: coat), "O001", OutfitEditMode.Edit);
        Call(session, "SelectVariationStyle", PaletteIntent.Related);
        Call(session, "SetChangeSelected", OutfitSlot.Bottoms, true);
        Assert.Equal(1, Call(session, "ChangeSelected"));
        Assert.Equal("W009", session.Composer!.Selected(OutfitSlot.Bottoms)!.Id);
        Assert.Equal("W001", session.Composer.Selected(OutfitSlot.Base)!.Id);
        Assert.Equal("W003", session.Composer.Selected(OutfitSlot.Footwear)!.Id);
        Assert.Equal(coat ? "W007" : null, session.Composer.Selected(OutfitSlot.Outerwear)?.Id);
        Assert.Equal(PaletteIntent.Related, session.ActiveStyle);
        Assert.True(session.Composer.IsLocked(OutfitSlot.Base));
        Assert.False(session.Composer.IsLocked(OutfitSlot.Footwear));
        Assert.Equal(new[] { OutfitSlot.Bottoms }, Read<IReadOnlyCollection<OutfitSlot>>(session, "LastChangedSlots"));
        Assert.Equal(0, Call(session, "ChangeSelected"));
        session.RestartRecommendationAlternatives();
        Assert.Equal(1, Call(session, "ChangeSelected"));
        Assert.Equal("W002", session.Composer.Selected(OutfitSlot.Bottoms)!.Id);
    }

    [Fact]
    public void SelectAllExcludesBaseAndEmptyOptionalCoatAndCanBeCleared()
    {
        var session = OutfitEditorSession.Open(Catalog(), "O001", OutfitEditMode.Edit);
        Call(session, "SetChangeSelected", OutfitSlot.Base, true);
        Call(session, "SetChangeSelected", OutfitSlot.Outerwear, true);
        Assert.Empty(Read<IReadOnlyCollection<OutfitSlot>>(session, "ChangeSlots"));
        Call(session, "SelectAllChanges");
        Assert.Equal(new[] { OutfitSlot.Bottoms, OutfitSlot.Footwear }, Read<IReadOnlyCollection<OutfitSlot>>(session, "ChangeSlots").Order());
        Call(session, "SelectVariationStyle", PaletteIntent.Related);
        Assert.True((int)Call(session, "ChangeSelected")! > 0);
        Assert.Equal("W001", session.Composer!.Selected(OutfitSlot.Base)!.Id);
        Assert.Null(session.Composer.Selected(OutfitSlot.Outerwear));
        Call(session, "SetChangeSelected", OutfitSlot.Bottoms, false);
        Call(session, "SetChangeSelected", OutfitSlot.Footwear, false);
        Assert.Equal(0, Call(session, "ChangeSelected"));
    }

    [Fact]
    public void NoAlternativeNeverChangesModeOrPiecesOrCreatesUndo()
    {
        var session = OutfitEditorSession.Open(Catalog(alternatives: false), "O001", OutfitEditMode.Edit);
        Call(session, "SelectVariationStyle", PaletteIntent.Related);
        Call(session, "SetChangeSelected", OutfitSlot.Bottoms, true);
        var ids = Ids(session);
        Assert.Equal(0, Call(session, "ChangeSelected"));
        Assert.Equal(ids, Ids(session));
        Assert.Null(session.ActiveStyle);
        Assert.Equal(PaletteIntent.Related, Read<PaletteIntent>(session, "VariationStyle"));
        Assert.False(Read<bool>(session, "CanUndoVariation"));
        Assert.False(session.IsDirty);
    }

    [Fact]
    public void UndoRestoresLastSuccessfulPiecesButKeepsTypedNameAndPreparedMode()
    {
        var session = OutfitEditorSession.Open(Catalog(), "O001", OutfitEditMode.Edit);
        Call(session, "SelectVariationStyle", PaletteIntent.Related);
        Call(session, "SetChangeSelected", OutfitSlot.Footwear, true);
        Assert.Equal(1, Call(session, "ChangeSelected"));
        Assert.True(Read<bool>(session, "CanUndoVariation"));
        session.Name = "Nombre que estoy escribiendo";
        Call(session, "SelectVariationStyle", PaletteIntent.Accent);
        Assert.True((bool)Call(session, "UndoVariation")!);
        Assert.Equal(new[] { "W001", "W002", "W003" }, Ids(session));
        Assert.Equal("Nombre que estoy escribiendo", session.Name);
        Assert.Equal(PaletteIntent.Accent, Read<PaletteIntent>(session, "VariationStyle"));
        Assert.Null(session.ActiveStyle);
        Assert.False(Read<bool>(session, "CanUndoVariation"));
        Assert.False((bool)Call(session, "UndoVariation")!);
    }

    [Fact]
    public void RefreshRetainsControlsButCannotUndoAnUnavailablePiece()
    {
        var local = Catalog();
        var session = OutfitEditorSession.Open(local, "O001", OutfitEditMode.Edit);
        Call(session, "SelectVariationStyle", PaletteIntent.Related);
        Call(session, "SetChangeSelected", OutfitSlot.Footwear, true);
        Assert.Equal(1, Call(session, "ChangeSelected"));
        var garments = new Dictionary<string, GarmentSnapshot>(local.Garments);
        garments["W003"] = garments["W003"] with { Availability = Availability.Retired };
        session.Refresh(local with { Garments = garments });
        Assert.Equal(PaletteIntent.Related, Read<PaletteIntent>(session, "VariationStyle"));
        Assert.Equal(new[] { OutfitSlot.Footwear }, Read<IReadOnlyCollection<OutfitSlot>>(session, "ChangeSlots"));
        Assert.False(Read<bool>(session, "CanUndoVariation"));
        Assert.False((bool)Call(session, "UndoVariation")!);
        Assert.Equal("W010", session.Composer!.Selected(OutfitSlot.Footwear)!.Id);
    }

    [Fact]
    public void ManualChoiceInvalidatesUndoAndCopiesDoNotShareTransientControls()
    {
        var session = OutfitEditorSession.Open(Catalog(), "O001", OutfitEditMode.Edit);
        Call(session, "SelectVariationStyle", PaletteIntent.Related);
        Call(session, "SetChangeSelected", OutfitSlot.Bottoms, true);
        Assert.Equal(1, Call(session, "ChangeSelected"));
        session.Choose(OutfitSlot.Footwear, "W010");
        Assert.False(Read<bool>(session, "CanUndoVariation"));
        var copy = session.CopyDraft();
        Assert.Empty(Read<IReadOnlyCollection<OutfitSlot>>(copy, "ChangeSlots"));
        Assert.False(Read<bool>(copy, "CanUndoVariation"));
        Assert.Equal(Ids(session), Ids(session.CaptureForSave()));
        Assert.Equal(new[] { OutfitSlot.Bottoms }, Read<IReadOnlyCollection<OutfitSlot>>(session, "ChangeSlots"));
    }

    [Theory]
    [InlineData("Accesorio")] [InlineData("Camiseta")]
    public void UndoIsInvalidatedWhenPreviousGarmentChangesCategory(string category)
    {
        var local = Catalog();
        var session = OutfitEditorSession.Open(local, "O001", OutfitEditMode.Edit);
        Call(session, "SelectVariationStyle", PaletteIntent.Related);
        Call(session, "SetChangeSelected", OutfitSlot.Footwear, true);
        Assert.Equal(1, Call(session, "ChangeSelected"));
        var garments = new Dictionary<string, GarmentSnapshot>(local.Garments);
        garments["W003"] = garments["W003"] with { Category = category };
        session.Refresh(local with { Garments = garments });
        Assert.False(Read<bool>(session, "CanUndoVariation"));
        Assert.False((bool)Call(session, "UndoVariation")!);
        Assert.Equal(new[] { "W001", "W002", "W010" }, Ids(session));
        Assert.Empty(session.Issues);
    }

    [Fact]
    public void ChangingOnlyCoatCannotRemoveItWhenNoReplacementMatchesMode()
    {
        var local = Catalog(coat: true);
        var garments = new Dictionary<string, GarmentSnapshot>(local.Garments);
        garments["W007"] = garments["W007"] with { PrimaryColor = ColorFamily.Red };
        var session = OutfitEditorSession.Open(local with { Garments = garments }, "O001", OutfitEditMode.Edit);
        Call(session, "SelectVariationStyle", PaletteIntent.Related);
        Call(session, "SetChangeSelected", OutfitSlot.Outerwear, true);
        var before = Ids(session);
        Assert.Equal(0, Call(session, "ChangeSelected"));
        Assert.Equal(before, Ids(session));
        Assert.Equal("W007", session.Composer!.Selected(OutfitSlot.Outerwear)!.Id);
        Assert.Null(session.ActiveStyle);
        Assert.False(Read<bool>(session, "CanUndoVariation"));
        Assert.False(session.IsDirty);
    }
}
