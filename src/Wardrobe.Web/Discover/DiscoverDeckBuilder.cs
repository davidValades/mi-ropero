using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;

namespace Wardrobe.Web.Discover;

public enum DiscoverOrigin { Worn, Saved, Generated }
public sealed record DiscoverCard(string Key, IReadOnlyList<string> ItemIds, DiscoverOrigin Origin, OutfitOccasion Occasion);
public sealed record DiscoverDeckBatch(IReadOnlyList<DiscoverCard> Cards, bool IsPartial);

public static class DiscoverDeckBuilder
{
    public static async Task<DiscoverDeckBatch> BuildAsync(LocalWardrobeState catalog, OutfitOccasion occasion,
        IReadOnlySet<string> shown, CancellationToken ct, bool reviewing = false, int turn = 0, bool preview = false)
    {
        ct.ThrowIfCancellationRequested();
        if (!Enum.IsDefined(occasion)) throw new ArgumentOutOfRangeException(nameof(occasion));
        // Copies for style exploration only. Actual laundry/availability remains untouched.
        var garments = WebCatalogMapper.ToDomain(catalog.Garments.Values.Where(g => !g.IsDeleted && g.Availability != Availability.Retired)
            .Select(g => g with { Availability = Availability.Available, Laundry = null })).ToArray();
        var byId = garments.ToDictionary(g => g.Id, StringComparer.Ordinal);
        var now = DateTimeOffset.UtcNow;
        var day = DateOnly.FromDateTime(now.LocalDateTime);
        var context = WebCatalogMapper.ToRecommendationContext(catalog, day, now);
        var learningWardrobe = context.LearningWardrobe ?? garments;
        var taste = OutfitTasteProfile.Build(learningWardrobe, context.Preferences, context.WornLooks, day);
        var cards = new Dictionary<string, DiscoverCard>(StringComparer.Ordinal);
        var deferred = new HashSet<string>(StringComparer.Ordinal);
        bool Add(IEnumerable<string> source, DiscoverOrigin origin, bool defer = false)
        {
            ct.ThrowIfCancellationRequested();
            var ids = source.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            if (ids.Length is < 1 or > 12 || ids.Any(id => !byId.ContainsKey(id))) return false;
            var key = OutfitPreferenceKey.Create(ids);
            if (shown.Contains(key) || cards.ContainsKey(key)) return false;
            ct.ThrowIfCancellationRequested();
            var rated = catalog.OutfitPreferences.TryGetValue(key, out var vote) && !vote.IsDeleted && vote.Value is not null;
            if (rated != reviewing) return false;
            var pieces = ids.Select(id => byId[id]).ToArray();
            if (!IsCoherent(pieces, occasion)) return false;
            if (defer) { deferred.Add(key); return false; }
            cards[key] = new(key, Array.AsReadOnly(ids), origin, occasion);
            deferred.Remove(key);
            return true;
        }
        foreach (var look in catalog.WearLooks.Where(l => !l.IsDeleted && catalog.WearLookProjections.GetValueOrDefault(l.Id)?.Hidden != true)
            .OrderByDescending(l => l.Date).ThenBy(l => l.Id))
        { ct.ThrowIfCancellationRequested(); Add(look.ItemIds, DiscoverOrigin.Worn); }
        foreach (var outfit in catalog.Outfits.Values.Where(o => !o.IsDeleted).OrderBy(o => o.Id, StringComparer.Ordinal))
        { ct.ThrowIfCancellationRequested(); Add(outfit.ItemIds, DiscoverOrigin.Saved); }
        if (reviewing)
            foreach (var preference in catalog.OutfitPreferences.Values.Where(p => !p.IsDeleted && p.Value is not null).OrderBy(p => p.Key, StringComparer.Ordinal))
                Add(preference.ItemIds, DiscoverOrigin.Generated);
        var partial = false;
        var quickStart = preview && !reviewing;
        var budget = quickStart ? 2600 : 18000;
        var generationLimit = quickStart ? cards.Count + 12 : 72;
        var deckLimit = quickStart ? 12 : 72;
        var excluded = new HashSet<string>(shown, StringComparer.Ordinal);
        if (!reviewing)
            foreach (var preference in catalog.OutfitPreferences.Where(p => !p.Value.IsDeleted && p.Value.Value is not null))
            { ct.ThrowIfCancellationRequested(); excluded.Add(preference.Key); }
        // Individual wear history continues to affect rotation only outside style exploration.
        var searchContext = context with { History = [], LearningWardrobe = learningWardrobe };
        var anchors = garments.Where(g => OutfitSlots.Resolve(g.Category) is OutfitSlot.Base or OutfitSlot.MidLayer or OutfitSlot.Swimwear)
            .OrderBy(g => g.Id, StringComparer.Ordinal).ToArray();
        var searchedAnchors = 0;
        var anchorLimit = quickStart ? Math.Min(3, anchors.Length) : anchors.Length;
        for (var index = 0; !reviewing && index < anchorLimit && budget > 0 && cards.Count < generationLimit; index++)
        {
            ct.ThrowIfCancellationRequested();
            var offset = quickStart ? index * anchors.Length / anchorLimit : index;
            var anchor = anchors[(offset + turn % anchors.Length) % anchors.Length];
            var anchorsLeft = anchorLimit - index;
            var includeOuterwear = index % 3 == 2;
            var includeMidLayer = index % 3 == 1;
            // Reserve all setup work plus traversal, rather than repeating setup-only searches.
            // Full learning metadata has its own budgeted preparation in RecommendationSearch.
            var productiveNodes = (long)garments.Length * 2 +
                (searchContext.LearningWardrobe?.Count ?? 0) + searchContext.History.Count +
                searchContext.Preferences.Count + searchContext.WornLooks.Count + 256;
            if (productiveNodes > budget) continue;
            var nodeAllowance = Math.Max((int)productiveNodes, Math.Min(quickStart ? 1200 : 6000, budget / anchorsLeft));
            var cardAllowance = Math.Max(1, (generationLimit - cards.Count + anchorsLeft - 1) / anchorsLeft);
            var request = new RecommendationSearchRequest(anchor, garments, new(occasion, null, anchor.Id),
                searchContext, [anchor.Id], [], excluded, includeOuterwear, includeMidLayer);
            var found = await RecommendationSearch.FindAsync(request, new(nodeAllowance, 128), ct);
            searchedAnchors++;
            budget -= found.VisitedNodes; partial |= found.IsPartial;
            var added = 0;
            foreach (var candidate in found.Candidates)
            {
                ct.ThrowIfCancellationRequested();
                if (candidate.Evaluation?.Tier != RecommendationTier.Compatible) continue;
                if (Add(candidate.Outfit.Items.Select(i => i.Id), DiscoverOrigin.Generated,
                    defer: added >= cardAllowance || cards.Count >= generationLimit)) added++;
            }
        }
        // A quota is partial only while eligible unique looks remain absent; a later anchor may recover them.
        partial |= !reviewing && searchedAnchors < anchors.Length;
        var remaining = cards.Values.ToList(); var ordered = new List<DiscoverCard>();
        IReadOnlyList<string> previous = [];
        while (remaining.Count > 0 && ordered.Count < deckLimit)
        {
            ct.ThrowIfCancellationRequested();
            var position = turn + ordered.Count; var origin = (DiscoverOrigin)(position % 3);
            var pool = remaining.Any(c => c.Origin == origin) ? remaining.Where(c => c.Origin == origin) : remaining;
            var novel = position % 4 == 3;
            var next = pool.OrderBy(c => c.ItemIds.Intersect(previous, StringComparer.Ordinal).Count())
                .ThenBy(c => novel ? taste.Affinity(c.ItemIds) : -taste.Affinity(c.ItemIds)).ThenBy(c => c.Key, StringComparer.Ordinal).First();
            ordered.Add(next); remaining.Remove(next); previous = next.ItemIds;
        }
        ct.ThrowIfCancellationRequested();
        return new(ordered.AsReadOnly(), partial || deferred.Count > 0 || remaining.Count > 0);
    }

    internal static bool CanRestoreCard(DiscoverCard card, LocalWardrobeState catalog)
    {
        var pieces = WebCatalogMapper.ToDomain(card.ItemIds.Select(id => catalog.Garments.GetValueOrDefault(id))
            .OfType<GarmentSnapshot>().Where(garment => garment.Availability != Availability.Retired)).ToArray();
        return pieces.Length == card.ItemIds.Count && IsCoherent(pieces, card.Occasion);
    }

    private static bool IsCoherent(IReadOnlyList<ClothingItem> pieces, OutfitOccasion occasion)
    {
        var anchor = pieces.FirstOrDefault(i => OutfitSlots.Resolve(i.Category) is OutfitSlot.Base or OutfitSlot.MidLayer or OutfitSlot.Swimwear)
            ?? pieces.FirstOrDefault();
        return anchor is not null && OutfitSlots.Missing(OutfitEligibility.ActiveSlotsFor(anchor), pieces).Count == 0 &&
            OutfitQualityEvaluator.Evaluate(pieces, new(occasion, null, anchor.Id)).Tier == RecommendationTier.Compatible;
    }
}
