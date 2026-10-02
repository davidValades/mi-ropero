using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class OutfitStyleRulesTests
{
    public static IEnumerable<object[]> Matrix()
    {
        foreach (var occasion in Enum.GetValues<OutfitOccasion>())
        foreach (var first in Enum.GetValues<GarmentStyleProfile>())
        foreach (var second in Enum.GetValues<GarmentStyleProfile>())
        {
            var known = first != GarmentStyleProfile.Unknown && second != GarmentStyleProfile.Unknown;
            bool Allowed(GarmentStyleProfile p) => occasion switch
            {
                OutfitOccasion.Smart => p is GarmentStyleProfile.SmartCasual or GarmentStyleProfile.Dress,
                OutfitOccasion.Sport => p == GarmentStyleProfile.Training,
                _ => p != GarmentStyleProfile.Unknown
            };
            var denied = first == GarmentStyleProfile.Training && second is GarmentStyleProfile.SmartCasual or GarmentStyleProfile.Dress ||
                second == GarmentStyleProfile.Training && first is GarmentStyleProfile.SmartCasual or GarmentStyleProfile.Dress ||
                first == GarmentStyleProfile.Beach && second == GarmentStyleProfile.Dress ||
                second == GarmentStyleProfile.Beach && first == GarmentStyleProfile.Dress;
            yield return [occasion, first, second, known && Allowed(first) && Allowed(second) && !denied];
        }
    }

    [Theory, MemberData(nameof(Matrix))]
    public void MatrixIsSymmetricAndIndependentOfBrand(OutfitOccasion occasion,
        GarmentStyleProfile first, GarmentStyleProfile second, bool compatible)
    {
        var a = StyleFixtures.Item("A", "Camisa", first);
        var b = StyleFixtures.Item("B", "Zapatillas", second);
        Assert.Equal(compatible, OutfitStyleRules.Assess(occasion, a, [b]).IsCompatible);
        Assert.Equal(compatible, OutfitStyleRules.Assess(occasion, b, [a]).IsCompatible);
        b.Brand = "Adidas";
        Assert.Equal(compatible, OutfitStyleRules.Assess(occasion, a, [b]).IsCompatible);
        Assert.Equal(first == GarmentStyleProfile.Unknown || second == GarmentStyleProfile.Unknown,
            OutfitStyleRules.Assess(occasion, a, [b]).RequiresReview);
    }

    [Fact]
    public void UnknownIsReviewRequiredNotConfirmedCompatible()
    {
        var item = StyleFixtures.Item("A", "Camisa", GarmentStyleProfile.Unknown);
        var result = OutfitStyleRules.Assess(OutfitOccasion.Daily, item, [item]);
        Assert.False(result.IsCompatible); Assert.True(result.RequiresReview);
    }

    [Theory]
    [InlineData(OutfitOccasion.Daily)] [InlineData(OutfitOccasion.Smart)]
    public void SmartChinoAndTrainingShoeNeverAutomaticallyPair(OutfitOccasion occasion)
    {
        Assert.False(OutfitStyleRules.Assess(occasion,
            StyleFixtures.Item("A", "Chino", GarmentStyleProfile.SmartCasual),
            [StyleFixtures.Item("B", "Zapatillas", GarmentStyleProfile.Training)]).IsCompatible);
    }

    [Theory]
    [InlineData(GarmentStyleProfile.Training, OutfitOccasion.Sport)]
    [InlineData(GarmentStyleProfile.SmartCasual, OutfitOccasion.Smart)]
    [InlineData(GarmentStyleProfile.Dress, OutfitOccasion.Smart)]
    [InlineData(GarmentStyleProfile.Casual, OutfitOccasion.Daily)]
    [InlineData(GarmentStyleProfile.Beach, OutfitOccasion.Daily)]
    [InlineData(GarmentStyleProfile.Unknown, OutfitOccasion.Daily)]
    public void DefaultOccasionMatchesApprovedProfiles(GarmentStyleProfile profile, OutfitOccasion expected) =>
        Assert.Equal(expected, OutfitStyleRules.DefaultOccasion(profile));

    [Fact]
    public void ThreePiecesRejectAnIncompatibleNonAnchorPair()
    {
        var anchor = StyleFixtures.Item("A", "Camiseta", GarmentStyleProfile.Casual);
        Assert.False(OutfitStyleRules.Assess(OutfitOccasion.Daily, anchor,
            [anchor, StyleFixtures.Item("B", "Chino", GarmentStyleProfile.SmartCasual),
                StyleFixtures.Item("C", "Zapatillas", GarmentStyleProfile.Training)]).IsCompatible);
    }

    [Fact]
    public void AffinityUsesStyleOnlyAndValidatesOccasion()
    {
        var anchor = StyleFixtures.Item("A", "Camiseta", GarmentStyleProfile.Casual);
        var same = StyleFixtures.Item("B", "Vaquero", GarmentStyleProfile.Casual);
        var smart = StyleFixtures.Item("C", "Zapatos", GarmentStyleProfile.SmartCasual);
        Assert.Equal(1, OutfitStyleRules.Assess(OutfitOccasion.Daily, anchor, [same, smart]).AffinityPenalty);
        Assert.Throws<ArgumentOutOfRangeException>(() => OutfitStyleRules.Assess((OutfitOccasion)99, anchor, []));
    }
}
