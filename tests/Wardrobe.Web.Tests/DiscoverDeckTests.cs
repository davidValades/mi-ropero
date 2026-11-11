using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Discover;
using Wardrobe.Web.Offline;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class DiscoverDeckTests
{
    [Fact]
    public async Task FullBatchCanBeRenewedInsteadOfClaimingExhaustion()
    {
        var state=WebFixtures.OutfitReadyWardrobe();
        var garments=new Dictionary<string,GarmentSnapshot>{{"W001",state.Garments["W001"]}};
        foreach(var i in Enumerable.Range(1,25)) garments["P"+i]=state.Garments["W002"] with {Id="P"+i};
        foreach(var i in Enumerable.Range(1,3)) garments["S"+i]=state.Garments["W003"] with {Id="S"+i};
        state=state with{Garments=garments};
        var preview = await DiscoverDeckBuilder.BuildAsync(state, OutfitOccasion.Daily, new HashSet<string>(), default, preview: true);
        Assert.InRange(preview.Cards.Count, 1, 12);
        Assert.True(preview.IsPartial);
        var shown = preview.Cards.Select(card => card.Key).ToHashSet();
        var afterPreview = await DiscoverDeckBuilder.BuildAsync(state, OutfitOccasion.Daily, shown, default, turn: shown.Count);
        Assert.NotEmpty(afterPreview.Cards);
        Assert.DoesNotContain(afterPreview.Cards, card => shown.Contains(card.Key));

        var batch=await DiscoverDeckBuilder.BuildAsync(state,OutfitOccasion.Daily,new HashSet<string>(),default);
        Assert.Equal(72,batch.Cards.Count);Assert.True(batch.IsPartial);
        var next=await DiscoverDeckBuilder.BuildAsync(state,OutfitOccasion.Daily,batch.Cards.Select(c=>c.Key).ToHashSet(),default);
        Assert.NotEmpty(next.Cards);Assert.DoesNotContain(next.Cards,c=>batch.Cards.Any(b=>b.Key==c.Key));
    }
    [Fact]
    public async Task SameLookIsOneCardAcrossWornSavedAndGeneratedWithoutWritingAnything()
    {
        var state = WebFixtures.EditingWardrobe("W001", "W002", "W003") with {
            WearLooks = [new(Guid.NewGuid(), new(2026,11,1), ["W003", "W002", "W001"], "O001", "Mi conjunto", 1, false)] };
        var before = JsonSerializer.Serialize(state);
        var batch = await DiscoverDeckBuilder.BuildAsync(state, OutfitOccasion.Daily, new HashSet<string>(), default);
        var same = Assert.Single(batch.Cards, c => c.Key == OutfitPreferenceKey.Create(["W001", "W002", "W003"]));
        Assert.Equal(DiscoverOrigin.Worn, same.Origin);
        Assert.Equal(batch.Cards.Count, batch.Cards.Select(c => c.Key).Distinct().Count());
        Assert.Equal(before, JsonSerializer.Serialize(state));
    }

    [Fact]
    public async Task ValuedLooksRequireReviewAndIndividualWearHistoryDoesNotInventAnOutfit()
    {
        var state = WebFixtures.OutfitReadyWardrobe(); var ids = new[] { "W001", "W002", "W003" };
        var key = OutfitPreferenceKey.Create(ids);
        state = state with { OutfitPreferences = new Dictionary<string, OutfitPreferenceSnapshot> {
            [key] = new(key, ids, OutfitPreferenceValue.Like, false, 1) } };
        Assert.Empty((await DiscoverDeckBuilder.BuildAsync(state, OutfitOccasion.Daily, new HashSet<string>(), default)).Cards);
        var review = await DiscoverDeckBuilder.BuildAsync(state, OutfitOccasion.Daily, new HashSet<string>(), default, reviewing:true);
        Assert.Equal(DiscoverOrigin.Generated, Assert.Single(review.Cards).Origin);
    }

    [Fact]
    public async Task LaundryMayBeExploredButDeletedOrRetiredGarmentsCannotBeProposed()
    {
        var state = WebFixtures.OutfitReadyWardrobe();
        var garments = new Dictionary<string, GarmentSnapshot>(state.Garments) { ["W001"] = state.Garments["W001"] with { Availability = Availability.Laundry } };
        state = state with { Garments = garments };
        Assert.NotEmpty((await DiscoverDeckBuilder.BuildAsync(state, OutfitOccasion.Daily, new HashSet<string>(), default)).Cards);
        Assert.Equal(Availability.Laundry, state.Garments["W001"].Availability);
        garments["W001"] = garments["W001"] with { IsDeleted = true };
        Assert.Empty((await DiscoverDeckBuilder.BuildAsync(state, OutfitOccasion.Daily, new HashSet<string>(), default)).Cards);
    }
}
