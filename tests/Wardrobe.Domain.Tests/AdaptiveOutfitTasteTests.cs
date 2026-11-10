using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class AdaptiveOutfitTasteTests
{
    private static readonly DateOnly Day = new(2026,11,9);
    [Fact]
    public void ActualWearLearnsWithoutBecomingAnExplicitLike()
    {
        var clothes=Clothes();var ids=new[]{"T","P","S"};
        var worn=OutfitTasteProfile.Build(clothes,[],[Look(ids,Day)],Day);
        var liked=OutfitTasteProfile.Build(clothes,[Vote(ids)],[],Day);
        Assert.True(worn.Affinity(ids)>0);
        Assert.True(worn.Affinity(ids)<liked.Affinity(ids));
        Assert.Equal(1,worn.ExactRank(ids));
        Assert.Contains("utilizado",worn.Explain(ids));
        Assert.Null(OutfitTasteProfile.Build(clothes,[],[],Day).Explain(ids));
    }
    [Fact]
    public void ConfirmedWearIsFamiliarWhileRemainingNeutralInExplicitVoteRank()
    {
        var clothes=Clothes();var ids=new[]{"T","P","S"};
        var worn=OutfitTasteProfile.Build(clothes,[],[Look(ids,Day)],Day);
        Assert.True(worn.IsFamiliar(ids));
        Assert.Equal(1,worn.ExactRank(ids));
        Assert.True(OutfitTasteProfile.Build(clothes,[Vote(ids)],[],Day).IsFamiliar(ids));
        Assert.False(OutfitTasteProfile.Build(clothes,[],[],Day).IsFamiliar(ids));
        Assert.False(OutfitTasteProfile.Build(clothes,[Vote(ids) with {Value=OutfitPreferenceValue.Dislike}],[Look(ids,Day)],Day).IsFamiliar(ids));
    }
    [Fact]
    public void RepeatedDatesDeduplicateSaturateAndRemainWeakerThanALike()
    {
        var clothes=Clothes();var ids=new[]{"T","P","S"};var once=Look(ids,Day);
        var single=OutfitTasteProfile.Build(clothes,[],[once],Day);
        var duplicate=OutfitTasteProfile.Build(clothes,[],[once,Look(ids,Day)],Day);
        Assert.Equal(single.Affinity(ids),duplicate.Affinity(ids));
        var many=OutfitTasteProfile.Build(clothes,[],Enumerable.Range(0,100).Select(i=>Look(ids,Day.AddDays(-i))).ToArray(),Day);
        var several=OutfitTasteProfile.Build(clothes,[],Enumerable.Range(0,20).Select(i=>Look(ids,Day.AddDays(-i))).ToArray(),Day);
        Assert.True(many.Affinity(ids)>single.Affinity(ids));
        Assert.Equal(several.Affinity(ids),many.Affinity(ids));
        Assert.True(many.Affinity(ids)<OutfitTasteProfile.Build(clothes,[Vote(ids)],[],Day).Affinity(ids));
        Assert.Equal(1,many.IndependentLookCount);
    }
    [Fact]
    public void ExplicitDislikeOverridesWearWithoutBlamingThePieces()
    {
        var clothes=Clothes();var ids=new[]{"T","P","S"};
        var rejected=OutfitTasteProfile.Build(clothes,[Vote(ids) with {Value=OutfitPreferenceValue.Dislike}],
            [Look(ids,Day),Look(ids,Day.AddDays(-2))],Day);
        Assert.Equal(2,rejected.ExactRank(ids));
        Assert.Equal(0,rejected.Affinity(ids));
        Assert.Equal(0,rejected.GarmentAffinity("T"));
        Assert.Null(rejected.Explain(ids));
    }
    [Fact]
    public void WearAndLikeOfTheSameCoreDoNotDoubleCountSupport()
    {
        var clothes=Clothes();var ids=new[]{"T","P","S"};var vote=Vote(ids);
        var liked=OutfitTasteProfile.Build(clothes,[vote],[],Day);
        var both=OutfitTasteProfile.Build(clothes,[vote],[Look(ids,Day),Look(ids,Day.AddDays(-1))],Day);
        Assert.Equal(liked.Affinity(ids),both.Affinity(ids));
        Assert.Equal(liked.IndependentLookCount,both.IndependentLookCount);
        Assert.Equal(0,both.GarmentAffinity("T"));
    }
    [Fact]
    public void CoatOnlyVariantsCannotCreateIndependentCoreSupport()
    {
        var clothes=Clothes().Concat(new[]{"C1","C2","C3"}.Select(id=>Item(id,"Chaqueta",ColorFamily.Black))).ToArray();
        var one=OutfitTasteProfile.Build(clothes,[Vote(["T","P","S","C1"])],[],Day);
        var variants=OutfitTasteProfile.Build(clothes,new[]{"C1","C2","C3"}.Select(c=>Vote(["T","P","S",c])).ToArray(),[],Day);
        Assert.Equal(0,variants.GarmentAffinity("T"));
        Assert.Equal(one.Affinity(["T","P"]),variants.Affinity(["T","P"]));
        Assert.Equal(1,variants.IndependentLookCount);
    }
    [Fact]
    public void PositionalColorPatternsTransferWithoutTreatingReversedRolesAsTheSame()
    {
        var clothes=Enumerable.Range(0,4).SelectMany(i=>new[]{Item("T"+i,"Camisa",ColorFamily.Navy),Item("P"+i,"Chino",ColorFamily.Beige),Item("S"+i,"Zapatos",ColorFamily.White)})
            .Concat([Item("RT","Camisa",ColorFamily.Beige),Item("RP","Chino",ColorFamily.Navy)]).ToArray();
        var votes=Enumerable.Range(0,3).Select(i=>Vote(["T"+i,"P"+i,"S"+i])).ToArray();
        var profile=OutfitTasteProfile.Build(clothes,votes,[],Day);
        Assert.True(profile.Affinity(["T3","P3","S3"])>profile.Affinity(["RT","RP","S3"]));
        Assert.True(profile.Affinity(["T3","P3","S3"])>0);
        Assert.InRange(profile.Affinity(["T3","P3","S3"]),0,.1);
        Assert.NotNull(profile.Explain(["T3","P3","S3"]));
    }

    [Theory]
    [InlineData("fit",true)]
    [InlineData("fit",false)]
    [InlineData("pattern",true)]
    [InlineData("pattern",false)]
    [InlineData("style",true)]
    [InlineData("style",false)]
    public void RoleAttributesTransferWhenKnownWithoutInventingMissingMetadata(string dimension,bool known)
    {
        ClothingItem Piece(string id,string category,bool alternate,bool supplied)
        {
            var item=Item(id,category,ColorFamily.White);
            if(dimension=="style")item.SetStyleProfile(!supplied?GarmentStyleProfile.Unknown:
                alternate?GarmentStyleProfile.Casual:GarmentStyleProfile.SmartCasual);
            item.StyleAttributes=OutfitStyleAttributes.Unknown with
            {
                Fit=dimension=="fit"&&supplied?(alternate?GarmentFitProfile.Relaxed:GarmentFitProfile.Regular):GarmentFitProfile.Unknown,
                Pattern=dimension=="pattern"&&supplied?(alternate?GarmentPattern.Solid:GarmentPattern.Stripes):GarmentPattern.Unknown,
                PatternPresence=dimension=="pattern"&&supplied?PatternPresence.Subtle:PatternPresence.Unknown
            };
            return item;
        }
        var training=Enumerable.Range(0,3).SelectMany(i=>new[]{Piece("T"+i,"Camisa",false,known),
            Piece("P"+i,"Chino",true,known),Piece("S"+i,"Zapatos",false,known)}).ToArray();
        var candidates=new[]{Piece("T3","Camisa",false,true),Piece("P3","Chino",true,true),Piece("S3","Zapatos",false,true),
            Piece("RT","Camisa",true,true),Piece("RP","Chino",false,true)};
        var profile=OutfitTasteProfile.Build(training.Concat(candidates).ToArray(),[],
            Enumerable.Range(0,3).Select(i=>Look(["T"+i,"P"+i,"S"+i],Day)).ToArray(),Day);
        var matching=profile.Affinity(["T3","P3","S3"]);
        var reversed=profile.Affinity(["RT","RP","S3"]);

        if(known)Assert.True(matching>reversed);
        else Assert.Equal(matching,reversed);
        Assert.InRange(matching,0,.1);
    }

    [Fact]
    public void FutureAndInvalidLooksDoNotLearnAndRemovingWearRebuildsTheProfile()
    {
        var clothes=Clothes();var ids=new[]{"T","P","S"};
        var ignored=OutfitTasteProfile.Build(clothes,[],[Look(ids,Day.AddDays(1)),Look(["T","missing"],Day),Look([],Day)],Day);
        Assert.Equal(0,ignored.Affinity(ids));
        Assert.Equal(0,ignored.IndependentLookCount);
        Assert.True(OutfitTasteProfile.Build(clothes,[],[Look(ids,Day)],Day).Affinity(ids)>0);
        Assert.Equal(0,OutfitTasteProfile.Build(clothes,[],[],Day).Affinity(ids));
    }
    [Fact]
    public void CoatOnlyEntriesKeepExactVotesButCannotCreateCoreOrPatternSupport()
    {
        var coats=new[]{"C1","C2","C3"}.Select(id=>Item(id,"Chaqueta",ColorFamily.Navy)).ToArray();
        var clothes=coats.Append(Item("T","Camisa",ColorFamily.Navy)).ToArray();
        var profile=OutfitTasteProfile.Build(clothes,coats.Select(c=>Vote([c.Id])).ToArray(),
            coats.Select(c=>Look([c.Id],Day)).ToArray(),Day);
        Assert.Equal(0,profile.IndependentLookCount);
        Assert.Equal(0,profile.Affinity(["T"]));
        Assert.Equal(0,profile.GarmentAffinity("C1"));
        Assert.Equal(0,profile.ExactRank(["C1"]));
    }
    [Theory]
    [InlineData("identity")]
    [InlineData("date")]
    [InlineData("duplicate-items")]
    public void InvalidConfirmedLookMetadataCannotBecomeImplicitTaste(string invalid)
    {
        var ids=invalid=="duplicate-items"?new[]{"T","T","P","S"}:new[]{"T","P","S"};
        var look=new WearLookEntry(invalid=="identity"?Guid.Empty:Guid.NewGuid(),invalid=="date"?DateOnly.MinValue:Day,ids,null,null);
        var profile=OutfitTasteProfile.Build(Clothes(),[],[look],Day);
        Assert.Equal(0,profile.IndependentLookCount);
        Assert.Equal(0,profile.Affinity(["T","P","S"]));
    }
    private static ClothingItem[] Clothes()=>[Item("T","Camisa",ColorFamily.Navy),Item("P","Chino",ColorFamily.Beige),Item("S","Zapatos",ColorFamily.White)];
    private static ClothingItem Item(string id,string category,ColorFamily color)=>StyleFixtures.Item(id,category,GarmentStyleProfile.SmartCasual,color);
    private static OutfitPreference Vote(string[] ids)=>new(OutfitPreferenceKey.Create(ids),ids,OutfitPreferenceValue.Like);
    private static WearLookEntry Look(string[] ids,DateOnly day)=>new(Guid.NewGuid(),day,ids,null,null);
}
