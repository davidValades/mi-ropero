using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class AdaptiveRecommendationSearchTests
{
    private static readonly DateOnly Day=new(2026,11,9);
    private static readonly DateTimeOffset Now=new(2026,11,9,10,0,0,TimeSpan.Zero);

    [Fact]
    public async Task ConfirmedWornLookImprovesSearchWithoutInventingALike()
    {
        var clothes=Clothes();var ids=new[]{"T","P4","S"};
        var context=new RecommendationContext(Day,Now,[],[]){WornLooks=[new(Guid.NewGuid(),Day.AddDays(-3),ids,null,null)]};
        var search=await RecommendationSearch.FindAsync(new(clothes[0],clothes,new(OutfitOccasion.Smart,PaletteIntent.Balanced,"T"),
            context,["T"],[],new HashSet<string>(),false,false),new(),default);
        Assert.Contains(search.Candidates[0].Outfit.Items,i=>i.Id=="P4");
        Assert.Contains("utilizado",search.Candidates[0].Explanation);
        Assert.Empty(context.Preferences);
        Assert.Empty(context.History);
    }

    [Fact]
    public void SlotCandidatesUseTheSameConfirmedWearLearning()
    {
        var clothes=Clothes();var context=new RecommendationContext(Day,Now,[],[]){WornLooks=[new(Guid.NewGuid(),Day.AddDays(-3),["T","P4","S"],null,null)]};
        var composer=new OutfitComposer(clothes,"T",OutfitOccasion.Smart,new FixedClock(),context,populateRecommendations:false);
        composer.Choose(OutfitSlot.Footwear,"S");
        Assert.Equal("P4",composer.RecommendedCandidates(OutfitSlot.Bottoms)[0].Item.Id);
        Assert.True(composer.IsLocked(OutfitSlot.Base));
    }

    [Fact]
    public void NewConfirmedWearAndItsRemovalInvalidateCachedAlternatives()
    {
        var looks=new List<WearLookEntry>();var context=new RecommendationContext(Day,Now,[],[]){WornLooks=looks};
        var composer=new OutfitComposer(Clothes(),"T",OutfitOccasion.Smart,new FixedClock(),context);
        Assert.Equal("P1",composer.Selected(OutfitSlot.Bottoms)!.Id);
        Assert.Equal(1,composer.ChangeUnlocked(PaletteIntent.Balanced));
        Assert.Equal("P2",composer.Selected(OutfitSlot.Bottoms)!.Id);
        looks.Add(new(Guid.NewGuid(),Day.AddDays(-3),["T","P4","S"],null,null));
        Assert.Equal(1,composer.ChangeUnlocked(PaletteIntent.Balanced));
        Assert.Equal("P4",composer.Selected(OutfitSlot.Bottoms)!.Id);
        looks.Clear();
        Assert.Equal(1,composer.ChangeUnlocked(PaletteIntent.Balanced));
        Assert.Equal("P1",composer.Selected(OutfitSlot.Bottoms)!.Id);
        Assert.Empty(context.Preferences);
        Assert.Equal("T",composer.Selected(OutfitSlot.Base)!.Id);
    }

    [Theory]
    [InlineData(Availability.Laundry)]
    [InlineData(Availability.Available)]
    public async Task LearningCatalogRetainsUnavailableEvidenceWithoutMakingThosePiecesCandidates(Availability historicalAvailability)
    {
        ClothingItem Item(string id,string category,ColorFamily color)=>StyleFixtures.Item(id,category,GarmentStyleProfile.SmartCasual,color);
        var candidates=new[]{Item("T","Camisa",ColorFamily.Navy),Item("A","Chino",ColorFamily.Beige),Item("Z","Chino",ColorFamily.White),Item("S","Zapatos",ColorFamily.White)};
        var historical=Enumerable.Range(0,3).SelectMany(i=>new[]{Item("HT"+i,"Camisa",ColorFamily.Navy),Item("HP"+i,"Chino",ColorFamily.White),Item("HS"+i,"Zapatos",ColorFamily.White)}).ToArray();
        foreach(var item in historical)item.Availability=historicalAvailability;
        var context=new RecommendationContext(Day,Now,[],[])
        {
            LearningWardrobe=candidates.Concat(historical).ToArray(),
            WornLooks=Enumerable.Range(0,3).Select(i=>new WearLookEntry(Guid.NewGuid(),Day.AddDays(-i-1),["HT"+i,"HP"+i,"HS"+i],null,null)).ToArray()
        };
        var result=await RecommendationSearch.FindAsync(new(candidates[0],candidates,new(OutfitOccasion.Smart,PaletteIntent.Balanced,"T"),context,
            ["T"],[],new HashSet<string>(),false,false),new(),default);
        Assert.Equal(2,result.Candidates.Count);
        Assert.Contains(result.Candidates[0].Outfit.Items,i=>i.Id=="Z");
        Assert.All(result.Candidates.SelectMany(c=>c.Outfit.Items),item=>Assert.Contains(item.Id,candidates.Select(i=>i.Id)));
        Assert.All(historical,item=>Assert.Equal(historicalAvailability,item.Availability));
        var composer=new OutfitComposer(candidates,"T",OutfitOccasion.Smart,new FixedClock(),context,populateRecommendations:false);
        composer.Choose(OutfitSlot.Footwear,"S");
        Assert.All(composer.RecommendedCandidates(OutfitSlot.Bottoms),candidate=>Assert.Contains(candidate.Item.Id,new[]{"A","Z"}));
    }

    [Fact]
    public void ReplacingRecommendationContextRefreshesAnOpenComposerWithoutChangingItsLocks()
    {
        var context=new RecommendationContext(Day,Now,[],[]);
        var composer=new OutfitComposer(Clothes(),"T",OutfitOccasion.Smart,new FixedClock(),context);
        Assert.Equal(1,composer.ChangeUnlocked(PaletteIntent.Balanced));
        Assert.Equal("P2",composer.Selected(OutfitSlot.Bottoms)!.Id);
        composer.RefreshRecommendationContext(context with { WornLooks=[new(Guid.NewGuid(),Day.AddDays(-2),["T","P4","S"],null,null)] });
        Assert.Equal("P2",composer.Selected(OutfitSlot.Bottoms)!.Id);
        Assert.True(composer.IsLocked(OutfitSlot.Base));
        Assert.Equal(1,composer.ChangeUnlocked(PaletteIntent.Balanced));
        Assert.Equal("P4",composer.Selected(OutfitSlot.Bottoms)!.Id);
        composer.RefreshRecommendationContext(context);
        Assert.Equal(1,composer.ChangeUnlocked(PaletteIntent.Balanced));
        Assert.Equal("P1",composer.Selected(OutfitSlot.Bottoms)!.Id);
        Assert.True(composer.IsLocked(OutfitSlot.Base));
    }

    private static ClothingItem[] Clothes()=>new[]{("T","Camisa"),("P1","Chino"),("P2","Chino"),("P3","Chino"),("P4","Chino"),("S","Zapatos")}
        .Select(p=>StyleFixtures.Item(p.Item1,p.Item2,GarmentStyleProfile.SmartCasual,p.Item1=="T"?ColorFamily.Navy:ColorFamily.White)).ToArray();
    private sealed class FixedClock:TimeProvider{public override DateTimeOffset GetUtcNow()=>Now;}
}
