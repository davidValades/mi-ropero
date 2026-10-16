using Wardrobe.Domain;
namespace Wardrobe.Today.Models;
public sealed record TodayOutfitProposal(string Key,string BaseId,IReadOnlyList<string> ItemIds,
    OutfitOccasion Occasion,string Reason,bool WeatherAdjusted,string? SourceOutfitId)
{
    public DateOnly? LastWorn { get; init; }
    public OutfitQualityEvaluation? Evaluation { get; init; }
    public bool IsPartial { get; init; }
}
