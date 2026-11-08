using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class SuperLikeTasteProfileTests
{
    [Fact]
    public void PairContributionDoublesBeforeSmoothingRatherThanAfterIt()
    {
        var clothes = Unknown("A", "B", "C");
        var normal = OutfitTasteProfile.Build(clothes, [Vote(["A", "B", "C"], false)]);
        var strong = OutfitTasteProfile.Build(clothes, [Vote(["A", "B", "C"])]);

        // Three pairs share raw mass 1 or 2; each pair is smoothed with prior 3.
        Assert.Equal(.065, normal.Affinity(["A", "B"]), 12);
        Assert.Equal(.65 * 2 / 11, strong.Affinity(["A", "B"]), 12);
        Assert.NotEqual(2 * normal.Affinity(["A", "B"]), strong.Affinity(["A", "B"]));
    }

    [Fact]
    public void ItemAndFeatureNumeratorsDoubleWithUnchangedSupportAnd652510Weights()
    {
        var clothes = Known("A", "B", "C", "D", "E");
        var votes = new[] { Vote(["A", "B"]), Vote(["A", "C"]), Vote(["A", "D"]) };
        var strong = OutfitTasteProfile.Build(clothes, votes);
        var normal = OutfitTasteProfile.Build(clothes, votes.Select(v => v with { IsSuperLike = false }).ToArray());

        Assert.Equal(.25, normal.GarmentAffinity("A"), 12);
        Assert.Equal(.5, strong.GarmentAffinity("A"), 12); // raw 3 / (support 3 + prior 3)
        Assert.Equal(.025, normal.Affinity(["E"]), 12);
        Assert.Equal(.05, strong.Affinity(["E"]), 12); // only the two known shared features
        Assert.Equal(.3725, strong.Affinity(["A", "B"]), 12); // .65*.4 + .25*.25 + .10*.5
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void StrongVotesAndDuplicateRowsCannotReachThreeIndependentLooks(int combinations)
    {
        var clothes = Known("A", "B", "C", "D");
        var votes = new[] { Vote(["A", "B", "A"]), Vote(["C", "A"]) }.Take(combinations)
            .SelectMany(v => Enumerable.Repeat(v, 6)).ToArray();
        var profile = OutfitTasteProfile.Build(clothes, votes);

        Assert.Equal(0, profile.GarmentAffinity("A"));
        Assert.Equal(0, profile.Affinity(["D"]));
    }

    [Fact]
    public void DowngradeReplacementDeduplicatesRawEvidenceAndLatestVoteWins()
    {
        var clothes = Unknown("A", "B", "C");
        var strong = Vote(["A", "B", "C"]);
        var normal = strong with { IsSuperLike = false, ItemIds = ["C", "A", "B", "A"] };
        var downgraded = OutfitTasteProfile.Build(clothes, [strong, strong, normal]);
        var upgraded = OutfitTasteProfile.Build(clothes, [normal, strong, strong]);

        Assert.Equal(.065, downgraded.Affinity(["A", "B"]), 12);
        Assert.Equal(0, downgraded.ExactRank(strong.Key));
        Assert.Equal(.65 * 2 / 11, upgraded.Affinity(["A", "B"]), 12);
        Assert.Equal(-1, upgraded.ExactRank(strong.ItemIds));
    }

    [Fact]
    public void RemovingAUniqueSupportingLookRebuildsSupportAndRemovingAllClearsExactRank()
    {
        var clothes = Known("A", "B", "C", "D", "E");
        var votes = new[] { Vote(["A", "B"]), Vote(["A", "C"]), Vote(["A", "D"]) };
        var before = OutfitTasteProfile.Build(clothes, votes);
        var after = OutfitTasteProfile.Build(clothes, votes[..2]);
        var empty = OutfitTasteProfile.Build(clothes, []);

        Assert.Equal(.5, before.GarmentAffinity("A"), 12);
        Assert.Equal(0, after.GarmentAffinity("A"));
        Assert.Equal(0, after.Affinity(["E"]));
        Assert.Equal(1, empty.ExactRank(votes[0].Key));
        Assert.Equal(0, empty.Affinity(["A", "B"]));
    }

    [Fact]
    public void KnownFeatureContributionStaysCappedAtTenPercent()
    {
        var clothes = Unknown("A", "B", "C", "D", "E", "F", "G");
        foreach (var item in clothes) item.PrimaryColor = ColorFamily.Navy;
        var profile = OutfitTasteProfile.Build(clothes, clothes[..6].Select(i => Vote([i.Id])).ToArray());

        // Raw color evidence 12 / (6 + 3) exceeds 1; a feature-only candidate is still capped.
        Assert.Equal(.1, profile.Affinity(["G"]), 12);
        Assert.InRange(profile.Affinity(clothes.Select(i => i.Id).ToArray()), 0, 1);
    }

    [Fact]
    public void UnknownFeaturesDoNotReceiveOrRedistributeTheFeatureShare()
    {
        var profile = OutfitTasteProfile.Build(Unknown("A", "B", "C", "D", "E"),
            [Vote(["A", "B"]), Vote(["A", "C"]), Vote(["A", "D"])]);

        Assert.Equal(.125, profile.Affinity(["A"]), 12);
        Assert.Equal(.3225, profile.Affinity(["A", "B"]), 12);
        Assert.Equal(0, profile.Affinity(["E"]));
    }

    [Theory]
    [InlineData(OutfitPreferenceValue.Dislike, 2)]
    [InlineData((OutfitPreferenceValue)99, 1)]
    public void InvalidStrongFlagOnNonLikeReplacesPositiveEvidenceWithoutInferringIt(OutfitPreferenceValue value, int rank)
    {
        var vote = Vote(["A", "B", "C"]);
        var profile = OutfitTasteProfile.Build(Known("A", "B", "C", "D"),
            [vote, vote with { Value = value }, Vote(["A", "B"]) with { Value = value }, Vote(["A", "C"]) with { Value = value }]);

        Assert.Equal(rank, profile.ExactRank(vote.Key));
        Assert.Equal(0, profile.GarmentAffinity("A"));
        Assert.Equal(0, profile.Affinity(["A", "B"]));
        Assert.Equal(0, profile.Affinity(["D"]));
    }

    [Fact]
    public void MalformedOrUnknownGarmentStrongVotesDoNotContributeEvidence()
    {
        var vote = Vote(["A", "B"]);
        var profile = OutfitTasteProfile.Build(Known("A", "B", "C"),
            [vote with { Key = "invalid" }, Vote(["A", "missing"]) ]);

        Assert.Equal(1, profile.ExactRank(vote.Key));
        Assert.Equal(0, profile.Affinity(["A", "B"]));
        Assert.Equal(0, profile.Affinity(["C"]));
    }

    [Fact]
    public void ExactRanksPreserveLegacyLikeNeutralDislikeAndPrioritizeStrongLike()
    {
        var normal = new OutfitPreference(OutfitPreferenceKey.Create(["B"]), ["B"], OutfitPreferenceValue.Like);
        var votes = new[] { Vote(["A"]), normal, Vote(["D"]) with { Value = OutfitPreferenceValue.Dislike } };
        var profile = OutfitTasteProfile.Build(Unknown("A", "B", "C", "D"), votes);

        Assert.False(normal.IsSuperLike);
        foreach (var (ids, rank) in new[] { (new[] { "A" }, -1), (["B"], 0), (["C"], 1), (["D"], 2) })
        {
            Assert.Equal(rank, profile.ExactRank(ids));
            Assert.Equal(rank, profile.ExactRank(OutfitPreferenceKey.Create(ids)));
        }
    }

    private static OutfitPreference Vote(string[] ids, bool strong = true)
        => new(OutfitPreferenceKey.Create(ids), ids, OutfitPreferenceValue.Like) { IsSuperLike = strong };

    private static ClothingItem[] Unknown(params string[] ids) => ids.Select(id => ClothingItem.Create(id, "Camisa")).ToArray();

    private static ClothingItem[] Known(params string[] ids) => ids.Select(id =>
        StyleFixtures.Item(id, "Camisa", GarmentStyleProfile.SmartCasual, ColorFamily.Navy)).ToArray();
}
