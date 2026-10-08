using Wardrobe.Domain;
using Wardrobe.Today;
using Wardrobe.Today.Models;
using Wardrobe.Web.State;
using Xunit;

namespace Wardrobe.Web.Tests;
public sealed class OutfitFeedbackContextTests
{
    [Fact]
    public void SavingNewDraftRetainsItsInMemoryFeedbackContextWithoutBackfillingSavedData()
    {
        var catalog=WebFixtures.EditingWardrobe();var session=OutfitEditorSession.Create(catalog,"W001");session.Name="Nuevo";
        var mode=session.FeedbackMode;var occasion=session.FeedbackOccasion;var submitted=session.CaptureForSave();
        session.MarkSaved(new("NEW","Nuevo",session.IntendedIds,false,1),submitted);
        Assert.Equal(mode,session.FeedbackMode);Assert.Equal(occasion,session.FeedbackOccasion);
        Assert.Equal(mode,session.CopyDraft().FeedbackMode);
    }
    [Theory]
    [InlineData(OutfitEditMode.Edit)]
    [InlineData(OutfitEditMode.Duplicate)]
    public void EditingOldSavedOutfitDoesNotInventScoringObjectives(OutfitEditMode mode)
    {
        var catalog=WebFixtures.EditingWardrobe();var garments=catalog.Garments.ToDictionary();
        garments["W001"]=garments["W001"] with {StyleProfile=GarmentStyleProfile.SmartCasual};catalog=catalog with {Garments=garments};
        var session=OutfitEditorSession.Open(catalog,"O001",mode);
        Assert.Null(session.FeedbackOccasion);Assert.Null(session.FeedbackMode);
        var items=WebCatalogMapper.ToDomain(session.IntendedIds.Select(id=>catalog.Garments[id])).ToArray();
        var feedback=OutfitFeedbackService.Evaluate(items,session.Composer!.Reference,session.FeedbackOccasion,session.FeedbackMode,TodayClimateContext.Empty,DateTimeOffset.UtcNow);
        Assert.Equal(100,Assert.Single(feedback.Dimensions,d=>d.Area==OutfitFeedbackArea.Style).Score);
        session.SelectVariationStyle(PaletteIntent.Related);session.SetOccasion(OutfitOccasion.Smart);
        foreach(var draft in new[]{session,session.CopyDraft(),session.CaptureForSave()})
        {Assert.Equal(PaletteIntent.Related,draft.FeedbackMode);Assert.Equal(OutfitOccasion.Smart,draft.FeedbackOccasion);}
    }
}
