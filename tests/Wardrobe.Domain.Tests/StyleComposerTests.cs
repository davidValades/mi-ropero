using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class StyleComposerTests
{
    private static ClothingItem Item(string id, string category, GarmentStyleProfile profile, ColorFamily color = ColorFamily.White) => StyleFixtures.Item(id, category, profile, color);
    private static object Call(OutfitComposer draft, string method, params object[] values)
    {
        var member = typeof(OutfitComposer).GetMethod(method);
        Assert.NotNull(member);
        return member.Invoke(draft, values)!;
    }
    private static T Read<T>(OutfitComposer draft, string property)
    {
        var member = typeof(OutfitComposer).GetProperty(property);
        Assert.NotNull(member);
        return (T)member.GetValue(draft)!;
    }

    [Fact]
    public void TrainingShoesAreManualOnlyForSmartChinos()
    {
        var pants = Item("P", "Chino", GarmentStyleProfile.SmartCasual);
        var sport = Item("SPORT", "Zapatillas", GarmentStyleProfile.Training);
        var draft = new OutfitComposer([pants, sport], pants.Id);
        Assert.DoesNotContain(draft.RecommendedCandidates(CategoryGroup.Footwear), c => c.Item.Id == "SPORT");
        Assert.Contains((IReadOnlyList<ClothingItem>)Call(draft, "EligibleCandidates", CategoryGroup.Footwear), c => c.Id == "SPORT");
        draft.Choose(CategoryGroup.Footwear, sport.Id);
        Assert.Equal(sport.Id, draft.Selected(CategoryGroup.Footwear)!.Id);
        Assert.False(Read<OutfitStyleAssessment>(draft, "StyleAssessment").IsCompatible);
    }

    [Fact]
    public void StyleAffinityPrecedesPerfectColor()
    {
        var pants = Item("P", "Chino", GarmentStyleProfile.SmartCasual, ColorFamily.Green);
        var same = Item("SAME", "Zapatos", GarmentStyleProfile.SmartCasual, ColorFamily.Purple);
        var dress = Item("DRESS", "Zapatos", GarmentStyleProfile.Dress, ColorFamily.White);
        var draft = new OutfitComposer([pants, same, dress], pants.Id);
        Assert.Equal("SAME", draft.RecommendedCandidates(CategoryGroup.Footwear).First().Item.Id);
    }

    [Fact]
    public void StyleRefreshDoesNotRemoveManualChoice()
    {
        var pants = Item("P", "Chino", GarmentStyleProfile.SmartCasual);
        var shoes = Item("S", "Zapatillas", GarmentStyleProfile.Training);
        var draft = new OutfitComposer([pants, shoes], pants.Id);
        draft.Choose(CategoryGroup.Footwear, shoes.Id);
        shoes.SetStyleProfile(GarmentStyleProfile.Unknown);
        Assert.Equal(0, draft.RefreshWardrobe([pants, shoes]));
        Assert.Equal("S", draft.Selected(CategoryGroup.Footwear)!.Id);
    }

    [Fact]
    public void FirstManualBaseSetsDefaultOccasionUntilUserOverrides()
    {
        var pants = Item("P", "Chino", GarmentStyleProfile.SmartCasual);
        var shoes = Item("S", "Zapatillas", GarmentStyleProfile.Training);
        var draft = new OutfitComposer([pants, shoes], null);
        draft.Choose(CategoryGroup.Bottoms, pants.Id);
        Assert.Equal(OutfitOccasion.Smart, Read<OutfitOccasion>(draft, "Occasion"));
        Call(draft, "SetOccasion", OutfitOccasion.Daily);
        draft.Choose(CategoryGroup.Bottoms, null);
        draft.Choose(CategoryGroup.Footwear, shoes.Id);
        Assert.Equal(OutfitOccasion.Daily, Read<OutfitOccasion>(draft, "Occasion"));
    }

    [Fact]
    public void ContextEligibilityKeepsSwimwearAndAvailabilityRules()
    {
        var swim = Item("B", "Bañador", GarmentStyleProfile.Beach);
        var winter = Item("W", "Camisa", GarmentStyleProfile.Unknown); winter.Season = "Invierno";
        var unknown = Item("U", "Camiseta", GarmentStyleProfile.Unknown);
        var dirty = Item("D", "Camiseta", GarmentStyleProfile.Casual); dirty.Availability = Availability.Laundry;
        var draft = new OutfitComposer([swim, winter, unknown, dirty], swim.Id);
        Assert.Equal("U", Assert.Single((IReadOnlyList<ClothingItem>)Call(draft, "EligibleCandidates", CategoryGroup.Tops)).Id);
        Assert.Empty(draft.RecommendedCandidates(CategoryGroup.Tops));
    }

    [Fact]
    public void SinglePieceSuggestionsUseStyleBeforeColor()
    {
        var pants = Item("P", "Chino", GarmentStyleProfile.SmartCasual);
        var shoes = Item("S", "Zapatillas", GarmentStyleProfile.Training);
        Assert.Empty(OutfitRecommendationEngine.GetFor(pants, [pants, shoes]));
    }
}
