using Wardrobe.Domain;
using Wardrobe.Today.Models;

namespace Wardrobe.Today;

public static class TodayProposalSelector
{
    public static IReadOnlyList<TodayOutfitProposal> Select(IReadOnlyList<TodayOutfitProposal> proposals,
        IReadOnlyDictionary<string, ClothingItem> garments, int maximum = 3, OutfitTasteProfile? taste = null, IReadOnlySet<string>? fixedItemIds = null)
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
        IOrderedEnumerable<TodayOutfitProposal> Diverse(IEnumerable<TodayOutfitProposal> candidates)
            => candidates.OrderBy(p => Shared(p, OutfitSlot.Bottoms, OutfitSlot.Footwear))
                .ThenBy(p => Shared(p, OutfitSlot.Base, OutfitSlot.MidLayer)).ThenBy(p => Shared(p, OutfitSlot.Outerwear));
        void Take(TodayOutfitProposal proposal)
        {
            selected.Add(proposal);
            remaining.Remove(proposal);
        }
        if (taste is { IndependentLookCount: > 0 } && maximum >= 3 && remaining.Count >= 3)
        {
            // The incoming order already preserves style fit, explicit votes and rotation.
            Take(remaining[0]);
            var unfamiliar = remaining.Where(p => taste.ExactRank(p.ItemIds) == 1 && !taste.IsFamiliar(p.ItemIds)).ToArray();
            // Transferred patterns can support an unseen core: novelty is relative, not zero affinity.
            var novel = Diverse(unfamiliar).OrderBy(p => taste.Affinity(p.ItemIds)).FirstOrDefault();
            if (novel is not null)
            {
                var novelAffinity = taste.Affinity(novel.ItemIds);
                var variation = Diverse(unfamiliar.Where(p => p != novel && taste.Affinity(p.ItemIds) > novelAffinity))
                    .OrderByDescending(p => taste.Affinity(p.ItemIds)).FirstOrDefault();
                // Sparse evidence need not manufacture a variation; retain a real ranked alternative.
                variation ??= Diverse(remaining.Where(p => p != novel)).FirstOrDefault();
                if (variation is not null) Take(variation);
                Take(novel);
            }
        }
        while (remaining.Count > 0 && selected.Count < maximum)
        {
            Take(Diverse(remaining).First());
        }
        return selected.Select(p => Part(p, OutfitSlot.Footwear) is { } shoe && fixedItemIds?.Contains(shoe) != true &&
            selected.Count(other => Part(other, OutfitSlot.Footwear) == shoe) > 1
            ? p with { Reason = p.Reason + " · Se repite el calzado para mantener la coherencia." } : p).ToArray();
    }
}
