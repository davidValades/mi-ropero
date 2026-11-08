using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class SuperLikeRecommendationSearchTests
{
    private static readonly DateOnly Day = new(2026, 11, 8);
    private static readonly DateTimeOffset Now = new(2026, 11, 8, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ExactStrongLikeDominatesNormalLikeEvenWithGreaterInferredAffinityAndRecentWear()
    {
        var clothes = new[] { Item("T", "Camisa"), Item("A", "Chino"), Item("B", "Chino"), Item("C", "Chino"),
            Item("Z", "Chino"), Item("S", "Zapatos"), Item("X1", "Camisa"), Item("X2", "Camisa"), Item("X3", "Camisa"), Item("X4", "Camisa") };
        var votes = new[] { Vote(["T", "Z", "S"], true), Vote(["T", "A", "S"]),
            Vote(["T", "C", "S"]) with { Value = OutfitPreferenceValue.Dislike },
            Vote(["X1", "A", "S"]), Vote(["X2", "A", "S"]), Vote(["X3", "A", "S"]), Vote(["X4", "A", "S"]) };
        var taste = OutfitTasteProfile.Build(clothes, votes);
        Assert.True(taste.Affinity(["T", "A", "S"]) > taste.Affinity(["T", "Z", "S"]));
        var history = new[] { new WearEntry("Z", Day) };
        var result = await RecommendationSearch.FindAsync(Request(clothes, votes) with { Context = new(Day, Now, history, votes) }, new(), default);

        Assert.Equal(new[] { "Z", "A", "B", "C" }, result.Candidates.Select(c => c.Outfit.Items.Single(i => i.Category == "Chino").Id));
        Assert.Single(history);
        Assert.All(clothes, c => Assert.Equal(Availability.Available, c.Availability));
    }

    [Fact]
    public async Task StrongLikeCannotOverrideCompatibilityOrLaundry()
    {
        var good = Item("Z", "Zapatillas"); good.StyleAttributes = OutfitStyleAttributes.Unknown with { Footwear = FootwearProfile.Minimalist };
        var training = Item("A", "Zapatillas"); training.StyleAttributes = OutfitStyleAttributes.Unknown with { Footwear = FootwearProfile.Training };
        var unavailable = Item("L", "Zapatillas"); unavailable.Availability = Availability.Laundry;
        var clothes = new[] { Item("T", "Camisa"), Item("P", "Chino"), training, good, unavailable };
        var result = await RecommendationSearch.FindAsync(Request(clothes, [Vote(["T", "P", "A"], true), Vote(["T", "P", "L"], true)]), new(), default);

        Assert.Contains(result.Candidates[0].Outfit.Items, i => i.Id == "Z");
        Assert.Equal(RecommendationTier.Compatible, result.Candidates[0].Evaluation!.Tier);
        Assert.All(result.Candidates, c => Assert.DoesNotContain(c.Outfit.Items, i => i.Id == "L"));
        Assert.Equal(Availability.Laundry, unavailable.Availability);
    }

    private static ClothingItem Item(string id, string category) => StyleFixtures.Item(id, category, GarmentStyleProfile.SmartCasual,
        category == "Camisa" ? ColorFamily.Navy : ColorFamily.White);
    private static OutfitPreference Vote(string[] ids, bool strong = false)
        => new(OutfitPreferenceKey.Create(ids), ids, OutfitPreferenceValue.Like) { IsSuperLike = strong };
    private static RecommendationSearchRequest Request(ClothingItem[] clothes, OutfitPreference[] votes) => new(clothes[0], clothes,
        new(OutfitOccasion.Smart, null, clothes[0].Id), new(Day, Now, [], votes), [clothes[0].Id], [], new HashSet<string>(), false, false);
}
