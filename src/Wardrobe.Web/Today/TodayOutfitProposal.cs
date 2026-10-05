using Wardrobe.Domain;
namespace Wardrobe.Web.Today;
public sealed record TodayOutfitProposal(string Key,string BaseId,IReadOnlyList<string> ItemIds,
    OutfitOccasion Occasion,string Reason,bool WeatherAdjusted,string? SourceOutfitId);
