using System.Text.Json;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class WardrobeGapImpactTests
{
    [Fact]
    public void MissingCompatibleBottomsIsEssential()
    {
        var items = WardrobeGapAnalyzerTests.Useful().Where(i => i.Id != "B").ToArray();
        var ideas = WardrobeGapAnalyzerTests.Analyze(items).Ideas;
        Assert.NotEmpty(ideas);
        Assert.All(ideas, idea => { Assert.Equal(OutfitSlot.Bottoms, idea.Slot); Assert.Equal("Essential", Impact(idea).Classification); });
    }

    [Fact]
    public void EssentialMissingCompatibleRoleTakesPriorityOverVersatileCoverage()
    {
        var items = WardrobeGapAnalyzerTests.Useful().Where(i => i.Id != "B")
            .Concat(Enumerable.Range(3, 5).Select(n => WardrobeGapAnalyzerTests.Item($"T{n}", "Camisa", ColorFamily.Navy)))
            .Append(WardrobeGapAnalyzerTests.Item("TRAIN-B", "Chino", ColorFamily.Beige, GarmentStyleProfile.Training)).ToArray();
        var ideas = WardrobeGapAnalyzerTests.Analyze(items).Ideas;
        Assert.NotEmpty(ideas);
        Assert.All(ideas, idea => { var impact = Impact(idea); Assert.Equal(OutfitSlot.Bottoms, idea.Slot);
            Assert.Equal(7, impact.Combinations); Assert.Equal(8, impact.Garments); Assert.Equal("Essential", impact.Classification);
            Assert.All(idea.Examples, example => Assert.DoesNotContain("TRAIN-B", example.ItemIds)); });
    }

    [Fact]
    public void ThreeVerifiedCombinationsCoveringFourGarmentsIsVersatile()
    {
        var items = WardrobeGapAnalyzerTests.Useful().Append(WardrobeGapAnalyzerTests.Item("T3", "Camisa", ColorFamily.Navy)).ToArray();
        var ideas = WardrobeGapAnalyzerTests.Analyze(items).Ideas;
        Assert.NotEmpty(ideas);
        Assert.All(ideas, idea => { var impact = Impact(idea); Assert.Equal(3, impact.Combinations); Assert.Equal(4, impact.Garments); Assert.Equal("Versatile", impact.Classification); });
    }

    [Fact]
    public void TwoVerifiedCombinationsIsDispensable()
    {
        var ideas = WardrobeGapAnalyzerTests.Analyze(WardrobeGapAnalyzerTests.Useful()).Ideas;
        Assert.NotEmpty(ideas);
        Assert.All(ideas, idea => { var impact = Impact(idea); Assert.Equal(2, impact.Combinations); Assert.Equal(3, impact.Garments); Assert.Equal("Dispensable", impact.Classification); });
    }

    [Fact]
    public void ObservedCountsPrecedeThreeDisplayedExamplesAndRemainBoundedAndDeduplicated()
    {
        var items = WardrobeGapAnalyzerTests.Useful().Concat(Enumerable.Range(3, 5).Select(n => WardrobeGapAnalyzerTests.Item($"T{n}", "Camisa", ColorFamily.Navy))).ToArray();
        var job = WardrobeGapAnalyzer.Start(items, OutfitOccasion.Smart);
        do { job.Step(default); Assert.InRange(job.LastStepPairChecks, 0, 64); } while (!job.IsComplete);
        var ideas = job.Result!.Ideas;
        Assert.NotEmpty(ideas); Assert.InRange(ideas.Count, 1, 2);
        Assert.Equal(ideas.Count, ideas.Select(i => (i.Slot, i.Color)).Distinct().Count());
        Assert.InRange(job.SearchesPerformed, 1, 216);
        Assert.All(ideas, idea => { Assert.Equal(3, idea.Examples.Count); var impact = Impact(idea); Assert.Equal(7, impact.Combinations); Assert.Equal(8, impact.Garments); });
    }

    [Fact]
    public void RetiredEquivalentCannotBlockIdeaOrEnterReviewOrCoverage()
    {
        var items = WardrobeGapAnalyzerTests.Useful();
        var expected = WardrobeGapAnalyzerTests.Analyze(items);
        var idea = expected.Ideas[0];
        var retired = WardrobeGapAnalyzerTests.Item("RETIRED", WardrobeGapAnalyzerTests.Category(idea.Slot), idea.Color);
        retired.Availability = Availability.Retired;
        var pending = WardrobeGapAnalyzerTests.Item("RETIRED-PENDING", "Camisa", ColorFamily.Unknown);
        pending.Availability = Availability.Retired;
        var actual = WardrobeGapAnalyzerTests.Analyze([..items, retired, pending]);
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(actual));
    }

    [Fact]
    public void InvalidDamagedAndUnavailableWitnessesDoNotInflateImpact()
    {
        var valid = WardrobeGapAnalyzerTests.Useful();
        var bad = WardrobeGapAnalyzerTests.Item("BAD", "Camisa", ColorFamily.Navy); bad.SetCondition(Condition.Damaged);
        var invalid = WardrobeGapAnalyzerTests.Item("INVALID", "Camisa", ColorFamily.Navy, GarmentStyleProfile.Training);
        var unavailable = WardrobeGapAnalyzerTests.Item("WASH", "Camisa", ColorFamily.Navy); unavailable.Availability = Availability.Laundry;
        var actual = WardrobeGapAnalyzerTests.Analyze([..valid, bad, invalid, unavailable]);
        Assert.NotEmpty(actual.Ideas);
        Assert.All(actual.Ideas, idea => { Assert.Equal(2, Impact(idea).Combinations); Assert.Equal(3, Impact(idea).Garments); Assert.All(idea.Examples, e => Assert.DoesNotContain(e.ItemIds, id => id is "BAD" or "INVALID" or "WASH")); });
    }

    private static (int Combinations, int Garments, string Classification) Impact(GapIdea idea)
    {
        var impact = idea.Impact; Assert.NotNull(impact);
        return (impact.VerifiedCombinationCount, impact.CoveredGarmentCount, impact.Classification.ToString());
    }
}
