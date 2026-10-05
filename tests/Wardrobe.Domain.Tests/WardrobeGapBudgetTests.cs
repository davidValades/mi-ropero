using System.Text.Json;
using Xunit;
namespace Wardrobe.Domain.Tests;
public sealed class WardrobeGapBudgetTests
{
    [Fact] public void BudgetAndStableOrderAtOneThousandItems()
    {
        var items=WardrobeGapAnalyzerTests.Useful().Concat(Enumerable.Range(0,996).Select(n=>WardrobeGapAnalyzerTests.Item($"X{n:0000}","Camisa",ColorFamily.Navy))).ToArray();
        var job=WardrobeGapAnalyzer.Start(items,OutfitOccasion.Smart); Assert.Equal(0,job.SearchesPerformed);
        while(!job.IsComplete)
        {
            var previous=job.SearchesPerformed; job.Step(default);
            Assert.InRange(job.SearchesPerformed-previous,0,1);
            Assert.InRange(job.LastStepPairChecks,0,64);
        }
        Assert.InRange(job.Result!.SearchesPerformed,1,216); Assert.InRange(job.Result.Ideas.Count,1,2);
        Assert.Equal(JsonSerializer.Serialize(job.Result),JsonSerializer.Serialize(WardrobeGapAnalyzerTests.Analyze(items.Reverse().ToArray())));
        Assert.All(job.Result.Ideas.SelectMany(i=>i.Examples).SelectMany(e=>e.ItemIds),id=>Assert.Contains(items,i=>i.Id==id));
    }
    [Fact] public void PreselectionIsIncrementalAndCancellationIsObserved()
    {
        var job=WardrobeGapAnalyzer.Start(WardrobeGapAnalyzerTests.Useful(),OutfitOccasion.Smart);
        var preselectionSteps=0;
        while(!job.IsComplete&&job.SearchesPerformed==0) { job.Step(default); preselectionSteps++; Assert.InRange(job.LastStepPairChecks,0,64); }
        Assert.True(preselectionSteps>1);
        using var cancellation=new CancellationTokenSource(); cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(()=>job.Step(cancellation.Token));
    }
}
