using Wardrobe.Domain;
using Wardrobe.Today.Models;

namespace Wardrobe.Today;

public static class TodayProposalSelector
{
    public static IReadOnlyList<TodayOutfitProposal> Select(IReadOnlyList<TodayOutfitProposal> proposals,
        IReadOnlyDictionary<string, ClothingItem> garments, int maximum = 3)
    {
        if (maximum < 0) throw new ArgumentOutOfRangeException(nameof(maximum));
        string Core(TodayOutfitProposal p) => OutfitPreferenceKey.Create(p.ItemIds.Where(id => garments.TryGetValue(id, out var i) &&
            OutfitSlots.Resolve(i.Category) != OutfitSlot.Outerwear).ToArray());
        var remaining = proposals.Where(p => p.ItemIds.Count > 0 && p.ItemIds.All(garments.ContainsKey))
            .OrderByDescending(p => p.WeatherAdjusted).ThenBy(p => p.Evaluation?.Tier ?? RecommendationTier.Compatible)
            .DistinctBy(Core).ToList();
        if (remaining.Count == 0 || maximum == 0) return [];
        var best = remaining[0];
        remaining.RemoveAll(p => p.WeatherAdjusted != best.WeatherAdjusted || (p.Evaluation?.Tier ?? RecommendationTier.Compatible) !=
            (best.Evaluation?.Tier ?? RecommendationTier.Compatible));
        var selected = new List<TodayOutfitProposal>();
        string? Part(TodayOutfitProposal p, OutfitSlot slot) => p.ItemIds.FirstOrDefault(id => OutfitSlots.Resolve(garments[id].Category) == slot);
        int Shared(TodayOutfitProposal p, params OutfitSlot[] slots) => slots.Sum(slot =>
            Part(p, slot) is { } id ? selected.Count(old => Part(old, slot) == id) : 0);
        while (remaining.Count > 0 && selected.Count < maximum)
        {
            var next = remaining.OrderBy(p => Shared(p, OutfitSlot.Bottoms, OutfitSlot.Footwear))
                .ThenBy(p => Shared(p, OutfitSlot.Base, OutfitSlot.MidLayer)).ThenBy(p => Shared(p, OutfitSlot.Outerwear)).First();
            selected.Add(next); remaining.Remove(next);
        }
        return selected.Select(p => Part(p, OutfitSlot.Footwear) is { } shoe && selected.Count(other => Part(other, OutfitSlot.Footwear) == shoe) > 1
            ? p with { Reason = p.Reason + " · Se repite el calzado para mantener la coherencia." } : p).ToArray();
    }
}
