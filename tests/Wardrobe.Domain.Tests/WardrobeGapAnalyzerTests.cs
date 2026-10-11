using System.Text.Json;
using Xunit;
namespace Wardrobe.Domain.Tests;
public sealed class WardrobeGapAnalyzerTests
{
    internal static ClothingItem Item(string id,string category,ColorFamily color,GarmentStyleProfile style=GarmentStyleProfile.SmartCasual)
    {
        var item=ClothingItem.Create(id,category); item.PrimaryColor=color; item.SetStyleProfile(style); item.SetCondition(Condition.Good); return item;
    }
    internal static ClothingItem[] Useful() => [Item("T1","Camisa",ColorFamily.Navy),Item("T2","Camisa",ColorFamily.Blue),Item("B","Chino",ColorFamily.Beige),Item("F","Zapatos",ColorFamily.White)];
    [Theory]
    [InlineData(true, false)] [InlineData(false, true)] [InlineData(true, true)]
    public void EntirelyPendingWardrobeOffersReviewEvenWithoutDerivedCandidates(bool unknownColor, bool unknownStyle)
    {
        var items = Useful();
        foreach (var item in items) { if (unknownColor) item.PrimaryColor = ColorFamily.Unknown; if (unknownStyle) item.SetStyleProfile(GarmentStyleProfile.Unknown); }
        var result = Analyze(items);
        Assert.Empty(result.Ideas); Assert.Equal(0, result.SearchesPerformed);
        Assert.Equal(items.Select(i => i.Id).Order(StringComparer.Ordinal), result.ReviewItemIds);
        Assert.Empty(Analyze([]).ReviewItemIds);
    }
    internal static GapAnalysisResult Analyze(ClothingItem[] items,OutfitOccasion occasion=OutfitOccasion.Smart)
    {
        var job=WardrobeGapAnalyzer.Start(items,occasion);
        var steps=0;
        while(!job.Step(default)) Assert.InRange(++steps,0,10000);
        return job.Result!;
    }
    [Fact] public void RequiresTwoDistinctCompleteWitnesses()
    {
        Assert.Empty(Analyze([]).Ideas);
        Assert.Empty(Analyze(Useful().Where(i=>i.Id!="T2").ToArray()).Ideas);
        var result=Analyze(Useful()); Assert.NotEmpty(result.Ideas);
        foreach(var idea in result.Ideas)
        {
            Assert.InRange(idea.Examples.Count,2,3);
            Assert.Equal(idea.Examples.Count,idea.Examples.Select(e=>string.Join('|',e.ItemIds.Order())).Distinct().Count());
            Assert.All(idea.Examples,e=>Assert.All(e.ItemIds,id=>Assert.Contains(Useful(),i=>i.Id==id)));
        }
    }
    [Fact]
    public void PurchaseIdeasNeverRepeatTheSameRoleAndColour()
    {
        var items = Useful().Concat([
            Item("CASUAL-1", "Camisa", ColorFamily.Navy, GarmentStyleProfile.Casual),
            Item("CASUAL-2", "Camiseta", ColorFamily.Blue, GarmentStyleProfile.Casual),
            Item("CASUAL-B", "Chino", ColorFamily.Beige, GarmentStyleProfile.Casual),
            Item("CASUAL-F", "Zapatos", ColorFamily.White, GarmentStyleProfile.Casual)
        ]).ToArray();

        var ideas = Analyze(items, OutfitOccasion.Daily).Ideas;

        Assert.Equal(ideas.Count, ideas.Select(idea => (idea.Slot, idea.Color)).Distinct().Count());
    }
    [Theory]
    [InlineData(Availability.Available)] [InlineData(Availability.Laundry)] [InlineData(Availability.Repair)] [InlineData(Availability.Retired)]
    public void OwnedEquivalentAcrossAvailabilitySuppressesIdea(Availability availability)
    {
        var items=Useful(); var suggestion=Assert.Single(Analyze(items).Ideas.Take(1));
        var equivalent=Item("OWNED",Category(suggestion.Slot),suggestion.Color); equivalent.Availability=availability;
        var result=Analyze([..items,equivalent]);
        Assert.DoesNotContain(result.Ideas,i=>i.Slot==suggestion.Slot&&i.Color==suggestion.Color);
        var legacy=Item("SKY","Chino",ColorFamily.Unknown); legacy.PrimaryColor=null; legacy.Colors="azul cielo"; legacy.Availability=availability;
        var cian=Item("CYAN","Zapatos",ColorFamily.LightBlue); cian.Availability=availability;
        result=Analyze([..items,legacy,cian]);
        Assert.DoesNotContain(result.Ideas,i=>i.Color==ColorFamily.LightBlue && i.Slot is OutfitSlot.Bottoms or OutfitSlot.Footwear);
    }
    [Fact] public void UnknownPotentialEquivalentSuppressesOnlyAffectedRole()
    {
        var pending=Item("PENDING","Camisa",ColorFamily.Unknown); pending.SetStyleProfile(GarmentStyleProfile.Unknown);
        var result=Analyze([..Useful(),pending]); Assert.NotEmpty(result.Ideas);
        Assert.Contains("PENDING",result.ReviewItemIds);
        Assert.DoesNotContain(result.Ideas,i=>i.Slot==OutfitSlot.Base);
        Assert.Contains(result.Ideas,i=>i.Slot is OutfitSlot.Bottoms or OutfitSlot.Footwear);
    }
    [Fact] public void RejectsTrainingUnavailableAndDamagedWitnessesAndProvesMode()
    {
        var items=Useful();
        var training=Item("TRAIN","Zapatos",ColorFamily.White,GarmentStyleProfile.Training);
        var laundry=Item("LAUNDRY","Camisa",ColorFamily.Navy); laundry.Availability=Availability.Laundry;
        var damaged=Item("BROKEN","Chino",ColorFamily.Beige); damaged.SetCondition(Condition.Damaged);
        var all=new[]{training,laundry,damaged}.Concat(items).ToArray(); var result=Analyze(all); Assert.NotEmpty(result.Ideas);
        foreach(var idea in result.Ideas)
        foreach(var example in idea.Examples)
        {
            Assert.DoesNotContain(example.ItemIds,id=>id is "TRAIN" or "LAUNDRY" or "BROKEN");
            var hypothetical=Item("CHECK",Category(idea.Slot),idea.Color,idea.Style);
            var pieces=example.ItemIds.Select(id=>all.Single(i=>i.Id==id)).Append(hypothetical).ToArray();
            var anchor=pieces.Single(i=>i.Id==example.AnchorId);
            var proof=OutfitProposalSearch.Find(anchor,pieces,idea.Occasion,example.Intent,[hypothetical]);
            Assert.True(proof.Outfit.IsComplete); Assert.True(proof.PaletteAvailable);
            Assert.True(OutfitStyleRules.Assess(idea.Occasion,anchor,pieces).IsCompatible);
        }
    }
    [Fact] public void NoMutationAndMetadataSnapshotIsOwnedByJob()
    {
        var items=Useful(); var before=JsonSerializer.Serialize(items);
        var job=WardrobeGapAnalyzer.Start(items,OutfitOccasion.Smart);
        Assert.Null(job.Result); Assert.False(job.IsComplete); Assert.Equal(0,job.SearchesPerformed);
        while(!job.Step(default)) { }
        Assert.Equal(before,JsonSerializer.Serialize(items)); Assert.NotEmpty(job.Result!.Ideas);
        var expected=JsonSerializer.Serialize(job.Result);
        job=WardrobeGapAnalyzer.Start(items,OutfitOccasion.Smart);
        foreach(var item in items) { item.Availability=Availability.Retired; item.PrimaryColor=ColorFamily.Unknown; }
        while(!job.Step(default)) { }
        Assert.Equal(expected,JsonSerializer.Serialize(job.Result));
    }
    [Fact] public void FullPoolRetainsCompatiblePieceBeyondTwelve()
    {
        var items=Useful().Where(i=>i.Id!="F").Concat(Enumerable.Range(0,20).Select(n=>Item($"BAD{n:000}","Zapatillas",ColorFamily.White,GarmentStyleProfile.Training)))
            .Append(Item("ZGOOD","Zapatos",ColorFamily.White)).ToArray();
        var result=Analyze(items,OutfitOccasion.Daily);
        Assert.Contains(result.Ideas.SelectMany(i=>i.Examples),e=>e.ItemIds.Contains("ZGOOD"));
    }
    internal static string Category(OutfitSlot slot)=>slot switch { OutfitSlot.Base=>"Camiseta",OutfitSlot.Bottoms=>"Pantalón",_=>"Zapatos" };
}
