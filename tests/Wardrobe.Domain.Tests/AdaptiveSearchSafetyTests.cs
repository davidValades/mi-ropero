using System.Collections;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class AdaptiveSearchSafetyTests
{
    private static readonly DateOnly Day=new(2026,11,9);
    private static readonly DateTimeOffset Now=new(2026,11,9,10,0,0,TimeSpan.Zero);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IncompatibleFixedAnchorStillChargesItsPreparationToTheSharedBudget(bool incompatibleStyle)
    {
        var request=Small(null);
        if(incompatibleStyle)request.Anchor.SetStyleProfile(GarmentStyleProfile.Training);
        request=request with {ProtectedEmptySlots=incompatibleStyle?[]:[OutfitSlot.Base],Context=request.Context with {LearningWardrobe=request.Wardrobe}};

        var result=await RecommendationSearch.FindAsync(request,new(1000,2),default);

        Assert.Empty(result.Candidates);
        Assert.Null(result.PartialOutfit);
        Assert.True(result.IsExhausted);
        Assert.False(result.IsPartial);
        Assert.Equal(request.Wardrobe.Count*2,result.VisitedNodes);
    }

    [Fact]
    public async Task LearningMetadataPreparationStopsAtTheSearchBudget()
    {
        var metadata=new ObservedMetadata(Enumerable.Range(0,1000).Select(i=>Item("M"+i,"Camisa")).ToArray());
        var result=await RecommendationSearch.FindAsync(Small(metadata),new(20,2),default);
        Assert.InRange(metadata.ReadCount,1,21);
        Assert.True(result.IsPartial);
        Assert.False(result.IsExhausted);
        Assert.InRange(result.VisitedNodes,1,20);
    }

    [Fact]
    public async Task CancellationDuringLearningPreparationDoesNotEnumerateTheRemainingCatalog()
    {
        using var cancellation=new CancellationTokenSource();
        var metadata=new ObservedMetadata(Enumerable.Range(0,1000).Select(i=>Item("M"+i,"Camisa")).ToArray(),
            read=>{if(read==10)cancellation.Cancel();});
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>RecommendationSearch.FindAsync(Small(metadata),new(10000,2),cancellation.Token));
        Assert.InRange(metadata.ReadCount,1,11);
    }

    [Fact]
    public async Task ContextRefreshDuringYieldedSearchCannotPublishOrCacheTheOldResult()
    {
        var clothes=new[]{Item("T","Camisa"),Item("S","Zapatos")}.Concat(Enumerable.Range(1,100).Select(i=>Item("P"+i,"Chino"))).ToArray();
        var context=new RecommendationContext(Day,Now,[],[]);
        var composer=new OutfitComposer(clothes,"T",OutfitOccasion.Smart,new Clock(),context,populateRecommendations:false);
        composer.Choose(OutfitSlot.Bottoms,"P1");composer.Choose(OutfitSlot.Footwear,"S");
        var change=composer.ChangeUnlockedAsync(PaletteIntent.Balanced,default);
        Assert.False(change.IsCompleted);
        composer.RefreshRecommendationContext(context with {WornLooks=[new(Guid.NewGuid(),Day.AddDays(-2),["T","P99","S"],null,null)]});
        Assert.Equal(0,await change);
        Assert.Equal("P1",composer.Selected(OutfitSlot.Bottoms)!.Id);
        Assert.True(composer.IsLocked(OutfitSlot.Base));
        Assert.Equal(1,await composer.ChangeUnlockedAsync(PaletteIntent.Balanced,default));
        Assert.Equal("P99",composer.Selected(OutfitSlot.Bottoms)!.Id);
    }

    [Fact]
    public void LearningAttributeChangeAloneInvalidatesCachedRanking()
    {
        var candidates=new[]{Item("T","Camisa"),Item("S","Zapatos"),Item("A","Chino",ColorFamily.Gray),
            Item("B","Chino",ColorFamily.Cream),Item("C","Chino",ColorFamily.Beige),Item("Z","Chino",ColorFamily.White)};
        var historical=Enumerable.Range(0,3).SelectMany(i=>new[]{Item("HT"+i,"Camisa"),Item("HP"+i,"Chino"),Item("HS"+i,"Zapatos")}).ToArray();
        var context=new RecommendationContext(Day,Now,[],[])
        {
            LearningWardrobe=candidates.Concat(historical).ToArray(),
            WornLooks=Enumerable.Range(0,3).Select(i=>new WearLookEntry(Guid.NewGuid(),Day.AddDays(-i-1),["HT"+i,"HP"+i,"HS"+i],null,null)).ToArray()
        };
        var composer=new OutfitComposer(candidates,"T",OutfitOccasion.Smart,new Clock(),context);
        Assert.Equal("Z",composer.Selected(OutfitSlot.Bottoms)!.Id);
        Assert.Equal(1,composer.ChangeUnlocked(PaletteIntent.Balanced));
        Assert.Equal("A",composer.Selected(OutfitSlot.Bottoms)!.Id);
        foreach(var item in historical.Where(i=>i.Category=="Chino"))item.PrimaryColor=ColorFamily.Beige;
        Assert.Equal(1,composer.ChangeUnlocked(PaletteIntent.Balanced));
        Assert.Equal("C",composer.Selected(OutfitSlot.Bottoms)!.Id);
    }

    [Fact]
    public async Task PersonalSignalsChangeExplanationButKeepTheSameOutfitQuality()
    {
        var request=Small(null);var ids=new[]{"T","P","S"};
        var baseline=Assert.Single((await RecommendationSearch.FindAsync(request,new(),default)).Candidates);
        foreach(var (reaction,superLike,wording) in new (OutfitPreferenceValue?,bool,string?)[]{
            (null,false,"Ya has utilizado este conjunto."),
            (OutfitPreferenceValue.Like,false,"Te ha gustado este conjunto."),
            (OutfitPreferenceValue.Like,true,"Lo marcaste con superlike."),
            (OutfitPreferenceValue.Dislike,false,null)})
        {
            var context=request.Context with
            {
                WornLooks=[new(Guid.NewGuid(),Day.AddDays(-1),ids,null,null)],
                Preferences=reaction.HasValue?[new(OutfitPreferenceKey.Create(ids),ids,reaction.Value){IsSuperLike=superLike}]:[]
            };
            var learned=Assert.Single((await RecommendationSearch.FindAsync(request with {Context=context},new(),default)).Candidates);
            Assert.Equal(baseline.Evaluation!.Tier,learned.Evaluation!.Tier);
            Assert.Equal(baseline.Evaluation.Reasons.Select(r=>(r.Code,r.Text)),learned.Evaluation.Reasons.Select(r=>(r.Code,r.Text)));
            Assert.Equal(baseline.Evaluation.UnevaluatedDimensions,learned.Evaluation.UnevaluatedDimensions);
            if(reaction==OutfitPreferenceValue.Dislike)Assert.Equal(baseline.Explanation,learned.Explanation);
            else Assert.EndsWith(wording!,learned.Explanation);
        }
    }

    private static RecommendationSearchRequest Small(IReadOnlyCollection<ClothingItem>? metadata)
    {
        var clothes=new[]{Item("T","Camisa"),Item("P","Chino"),Item("S","Zapatos")};
        return new(clothes[0],clothes,new(OutfitOccasion.Smart,PaletteIntent.Balanced,"T"),
            new(Day,Now,[],[]){LearningWardrobe=metadata},["T"],[],new HashSet<string>(),false,false);
    }
    private static ClothingItem Item(string id,string category,ColorFamily? color=null)=>StyleFixtures.Item(id,category,GarmentStyleProfile.SmartCasual,
        color??(category=="Camisa"?ColorFamily.Navy:ColorFamily.White));
    private sealed class Clock:TimeProvider{public override DateTimeOffset GetUtcNow()=>Now;}
    private sealed class ObservedMetadata(ClothingItem[] items,Action<int>? onRead=null):IReadOnlyCollection<ClothingItem>
    {
        public int ReadCount{get;private set;}
        public int Count=>items.Length;
        public IEnumerator<ClothingItem> GetEnumerator(){foreach(var item in items){ReadCount++;onRead?.Invoke(ReadCount);yield return item;}}
        IEnumerator IEnumerable.GetEnumerator()=>GetEnumerator();
    }
}
