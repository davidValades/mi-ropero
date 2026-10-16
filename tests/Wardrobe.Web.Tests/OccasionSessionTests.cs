using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class OccasionSessionTests
{
    private static LocalWardrobeState Reviewed(bool mixed = false)
    {
        var local = WebFixtures.EditingWardrobe();
        return local with { Garments = local.Garments.ToDictionary(p => p.Key, p => p.Value with
            { StyleProfile = mixed && p.Key == "W003" ? GarmentStyleProfile.Training : GarmentStyleProfile.SmartCasual }) };
    }
    private static void Set(OutfitEditorSession session, OutfitOccasion occasion)
    {
        var method = typeof(OutfitEditorSession).GetMethod("SetOccasion"); Assert.NotNull(method);
        method.Invoke(session, [occasion]);
    }
    private static T Read<T>(OutfitEditorSession session, string property)
    {
        var member = typeof(OutfitEditorSession).GetProperty(property); Assert.NotNull(member);
        return (T)member.GetValue(session)!;
    }

    [Fact]
    public void ChangingOccasionDoesNotChangeSelectionOrDirtyState()
    {
        var session = OutfitEditorSession.Open(Reviewed(), "O001", OutfitEditMode.Edit);
        var before = session.IntendedIds.ToArray();
        Set(session, OutfitOccasion.Sport);
        Assert.Equal(before, session.IntendedIds); Assert.False(session.IsDirty);
        Assert.Equal(before.Order(), session.Composer!.Build().Items.Select(i => i.Id).Order());
        Assert.Empty(session.Issues);
        Assert.False(Read<OutfitStyleAssessment>(session, "StyleAssessment").IsCompatible);
    }

    [Theory]
    [InlineData(OutfitEditMode.Edit)] [InlineData(OutfitEditMode.Duplicate)]
    public void LegacyMixedStyleOutfitOpensEditsAndDuplicatesWithoutReplacement(OutfitEditMode mode)
    {
        var session = OutfitEditorSession.Open(Reviewed(true), "O001", mode);
        Assert.Equal(new[] { "W001", "W002", "W003" }, session.Composer!.Build().Items.Select(i => i.Id).Order());
        Assert.Empty(session.Issues); Assert.True(session.Composer.Build().IsComplete);
        session.Choose(OutfitSlot.Outerwear, "W007");
        Assert.Equal("W003", session.Composer.Selected(OutfitSlot.Footwear)!.Id);
    }

    [Fact]
    public void RemoteStyleCorrectionKeepsDraftOccasionAndManualIds()
    {
        var local = Reviewed(true); var session = OutfitEditorSession.Open(local, "O001", OutfitEditMode.Edit);
        Set(session, OutfitOccasion.Daily); session.Name = "Mi borrador";
        var garments = local.Garments.ToDictionary(p => p.Key, p => p.Value with { StyleProfile = GarmentStyleProfile.Unknown });
        session.Refresh(local with { Garments = garments });
        Assert.Equal(OutfitOccasion.Daily, Read<OutfitOccasion>(session, "Occasion"));
        Assert.Equal("Mi borrador", session.Name);
        Assert.Equal(new[] { "W001", "W002", "W003" }, session.Composer!.Build().Items.Select(i => i.Id).Order());
        Assert.True(Read<OutfitStyleAssessment>(session, "StyleAssessment").RequiresReview);
    }

    [Fact]
    public void CaptureAndCopyKeepOccasionDuringPendingSave()
    {
        var local = Reviewed(); var session = OutfitEditorSession.Open(local, "O001", OutfitEditMode.Edit);
        Set(session, OutfitOccasion.Daily);
        Assert.Equal(OutfitOccasion.Daily, Read<OutfitOccasion>(session.CaptureForSave(), "Occasion"));
        Assert.Equal(OutfitOccasion.Daily, Read<OutfitOccasion>(session.CopyDraft(), "Occasion"));
        session.Reload(local);
        Assert.Equal(OutfitOccasion.Daily, Read<OutfitOccasion>(session, "Occasion"));
        Assert.False(session.IsDirty);
    }

    [Fact]
    public void RepeatedProposalReadReusesCacheUntilRelevantChange()
    {
        var local = Reviewed(); var session = OutfitEditorSession.Create(local, "W002");
        var before = session.Proposals;
        session.Name = "Otro nombre";
        Assert.Same(before, session.Proposals);
        Set(session, OutfitOccasion.Sport);
        Assert.NotSame(before, session.Proposals);
        var second = session.Proposals; session.Refresh(local);
        Assert.NotSame(second, session.Proposals);
    }

    [Theory]
    [InlineData(PaletteIntent.Balanced, ColorFamily.Beige)]
    [InlineData(PaletteIntent.Related, ColorFamily.LightBlue)]
    [InlineData(PaletteIntent.Accent, ColorFamily.Mustard)]
    public void AnotherCombinationKeepsActiveStyleAndOnlyChangesAvailablePiece(PaletteIntent intent, ColorFamily color)
    {
        var local = Reviewed(); var garments = new Dictionary<string, GarmentSnapshot>(local.Garments);
        garments["W001"] = garments["W001"] with { PrimaryColor = ColorFamily.Navy };
        garments["W002"] = garments["W002"] with { PrimaryColor = color };
        garments["W003"] = garments["W003"] with { PrimaryColor = ColorFamily.Cream };
        garments["W009"] = garments["W002"] with { Id = "W009" };
        var session = OutfitEditorSession.Create(local with { Garments = garments }, "W001");
        Assert.True(session.ApplyStyle(intent));
        Assert.Equal(1, session.ChangeUnlocked());
        Assert.Equal(intent, session.ActiveStyle);
        Assert.Equal(new[] { "W001", "W003", "W009" }, session.IntendedIds.Order());
        Assert.Equal(0, session.ChangeUnlocked());
        session.RestartRecommendationAlternatives();
        Assert.Equal(1, session.ChangeUnlocked());
        Assert.Equal(intent, session.ActiveStyle);
        Assert.Equal(new[] { "W001", "W002", "W003" }, session.IntendedIds.Order());
    }

    [Fact]
    public void NoTonalAlternativeKeepsSelectionAndActiveStyle()
    {
        var local = Reviewed(); var garments = new Dictionary<string, GarmentSnapshot>(local.Garments);
        garments["W001"] = garments["W001"] with { PrimaryColor = ColorFamily.Navy };
        garments["W002"] = garments["W002"] with { PrimaryColor = ColorFamily.LightBlue };
        garments["W003"] = garments["W003"] with { PrimaryColor = ColorFamily.Cream };
        garments["W009"] = garments["W002"] with { Id = "W009", PrimaryColor = ColorFamily.Mustard };
        var session = OutfitEditorSession.Create(local with { Garments = garments }, "W001");
        Assert.True(session.ApplyStyle(PaletteIntent.Related)); var ids = session.IntendedIds.ToArray();
        Assert.Equal(0, session.ChangeUnlocked());
        Assert.Equal(ids, session.IntendedIds); Assert.Equal(PaletteIntent.Related, session.ActiveStyle);
    }
}
