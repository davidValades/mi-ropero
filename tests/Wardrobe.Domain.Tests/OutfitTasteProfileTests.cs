using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class OutfitTasteProfileTests
{
    [Fact]
    public async Task APreferredPairImprovesAnUnseenOutfitWithoutChangingItsAnchor()
    {
        var clothes = new[] { ("T1","Camisa",ColorFamily.Navy),("T2","Camisa",ColorFamily.Navy),
            ("P1","Chino",ColorFamily.White),("P2","Chino",ColorFamily.White),("S1","Zapatos",ColorFamily.White) }
            .Select(x => StyleFixtures.Item(x.Item1,x.Item2,GarmentStyleProfile.SmartCasual,x.Item3)).ToArray();
        var day=new DateOnly(2026,11,8); var now=DateTimeOffset.UtcNow;
        RecommendationSearchRequest Request(IReadOnlyList<OutfitPreference> likes) => new(clothes[1],clothes,new(OutfitOccasion.Smart,null,"T2"),
            new(day,now,[],likes),["T2"],[],new HashSet<string>(),false,false);
        var baseline=await RecommendationSearch.FindAsync(Request([]),new(),default);
        Assert.Contains(baseline.Candidates[0].Outfit.Items,i=>i.Id=="P1");
        var learned=await RecommendationSearch.FindAsync(Request([Preference(["T1","P2","S1"])]),new(),default);
        Assert.Contains(learned.Candidates[0].Outfit.Items,i=>i.Id=="P2");
        Assert.Contains(learned.Candidates[0].Outfit.Items,i=>i.Id=="T2");
    }
    [Fact]
    public void RejectionHasNoIndirectPenaltyAndDuplicateVotesAreOneObservation()
    {
        var clothes = Clothes(); var vote = Preference(["T", "P1", "S1"], OutfitPreferenceValue.Like);
        var once = OutfitTasteProfile.Build(clothes, [vote]);
        var twice = OutfitTasteProfile.Build(clothes, [vote, vote]);
        Assert.Equal(once.Affinity(["T", "P1", "S2"]), twice.Affinity(["T", "P1", "S2"]));
        var rejected = OutfitTasteProfile.Build(clothes, [vote with { Value = OutfitPreferenceValue.Dislike }]);
        Assert.Equal(2, rejected.ExactRank(vote.ItemIds));
        Assert.Equal(0, rejected.Affinity(["T", "P1", "S2"]));
    }

    [Fact]
    public void IndividualAffinityNeedsDifferentSupportingOutfitsAndRemovalRebuildsIt()
    {
        var clothes = Clothes();
        var likes = new[] { Preference(["T", "P1", "S1"]), Preference(["T", "P2", "S2"]), Preference(["T", "P3", "S3"]) };
        Assert.Equal(0, OutfitTasteProfile.Build(clothes, likes.Take(2).ToArray()).GarmentAffinity("T"));
        Assert.True(OutfitTasteProfile.Build(clothes, likes).GarmentAffinity("T") > 0);
        Assert.Equal(0, OutfitTasteProfile.Build(clothes, []).Affinity(["T", "P1", "S1"]));
        Assert.Equal(0, OutfitTasteProfile.Build(clothes.Where(c => c.Id != "T").ToArray(), likes).GarmentAffinity("T"));
    }

    [Fact]
    public void ExactRanksRemainSeparateFromBoundedInferredAffinity()
    {
        var profile = OutfitTasteProfile.Build(Clothes(), [Preference(["T", "P1", "S1"]), Preference(["T", "P2", "S2"], OutfitPreferenceValue.Dislike)]);
        Assert.Equal(0, profile.ExactRank(["S1", "T", "P1"]));
        Assert.Equal(1, profile.ExactRank(["T", "P3", "S3"]));
        Assert.Equal(2, profile.ExactRank(["T", "P2", "S2"]));
        Assert.InRange(profile.Affinity(["T", "P1", "S2"]), 0, 1);
    }

    private static OutfitPreference Preference(string[] ids, OutfitPreferenceValue value = OutfitPreferenceValue.Like)
        => new(OutfitPreferenceKey.Create(ids), ids, value);
    private static ClothingItem[] Clothes() => new[] { "T", "P1", "P2", "P3", "S1", "S2", "S3" }
        .Select(id => ClothingItem.Create(id, id == "T" ? "Camisa" : id.StartsWith('P') ? "Chino" : "Zapatos")).ToArray();
}
