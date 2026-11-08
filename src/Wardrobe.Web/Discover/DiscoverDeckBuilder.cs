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
        IReadOnlySet<string> shown, CancellationToken ct, bool reviewing = false, int turn = 0)
    {
        ct.ThrowIfCancellationRequested();
        if (!Enum.IsDefined(occasion)) throw new ArgumentOutOfRangeException(nameof(occasion));
        // Copies for style exploration only. Actual laundry/availability remains untouched.
        var garments = WebCatalogMapper.ToDomain(catalog.Garments.Values.Where(g => !g.IsDeleted && g.Availability != Availability.Retired)
            .Select(g => g with { Availability = Availability.Available, Laundry = null })).ToArray();
        var byId = garments.ToDictionary(g => g.Id, StringComparer.Ordinal);
        var preferences = WebCatalogMapper.ToRecommendationContext(catalog, DateOnly.FromDateTime(DateTime.Today), DateTimeOffset.UtcNow).Preferences;
        var taste = OutfitTasteProfile.Build(garments, preferences);
        var cards = new Dictionary<string, DiscoverCard>(StringComparer.Ordinal);
        void Add(IEnumerable<string> source, DiscoverOrigin origin)
        {
            var ids = source.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            if (ids.Length is < 1 or > 12 || ids.Any(id => !byId.ContainsKey(id))) return;
            var key = OutfitPreferenceKey.Create(ids);
            if (shown.Contains(key) || cards.ContainsKey(key)) return;
            var rated = catalog.OutfitPreferences.TryGetValue(key, out var vote) && !vote.IsDeleted && vote.Value is not null;
            if (rated != reviewing) return;
            var pieces = ids.Select(id => byId[id]).ToArray();
            var anchor = pieces.FirstOrDefault(i => OutfitSlots.Resolve(i.Category) is OutfitSlot.Base or OutfitSlot.MidLayer or OutfitSlot.Swimwear) ?? pieces[0];
            if (OutfitSlots.Missing(OutfitEligibility.ActiveSlotsFor(anchor), pieces).Count > 0 ||
                OutfitQualityEvaluator.Evaluate(pieces, new(occasion, null, anchor.Id)).Tier != RecommendationTier.Compatible) return;
            cards[key] = new(key, Array.AsReadOnly(ids), origin, occasion);
        }
        foreach (var look in catalog.WearLooks.Where(l => !l.IsDeleted && catalog.WearLookProjections.GetValueOrDefault(l.Id)?.Hidden != true)
            .OrderByDescending(l => l.Date).ThenBy(l => l.Id))
        { ct.ThrowIfCancellationRequested(); Add(look.ItemIds, DiscoverOrigin.Worn); }
        foreach (var outfit in catalog.Outfits.Values.Where(o => !o.IsDeleted).OrderBy(o => o.Id, StringComparer.Ordinal))
        { ct.ThrowIfCancellationRequested(); Add(outfit.ItemIds, DiscoverOrigin.Saved); }
        if (reviewing)
            foreach (var preference in catalog.OutfitPreferences.Values.Where(p => !p.IsDeleted && p.Value is not null).OrderBy(p => p.Key, StringComparer.Ordinal))
                Add(preference.ItemIds, DiscoverOrigin.Generated);
        var partial = false; var budget = 18000;
        var anchors = garments.Where(g => OutfitSlots.Resolve(g.Category) is OutfitSlot.Base or OutfitSlot.MidLayer or OutfitSlot.Swimwear)
            .OrderBy(g => g.Id, StringComparer.Ordinal).ToArray();
        for (var index = 0; !reviewing && index < anchors.Length && budget > 0 && cards.Count < 72; index++)
        {
            ct.ThrowIfCancellationRequested();
            var anchor = anchors[(index + turn % anchors.Length) % anchors.Length];
            var now = DateTimeOffset.UtcNow;
            var request = new RecommendationSearchRequest(anchor, garments, new(occasion, null, anchor.Id),
                new(DateOnly.FromDateTime(now.LocalDateTime), now, [], preferences), [anchor.Id], [], shown, index % 3 == 2, index % 3 == 1);
            var found = await RecommendationSearch.FindAsync(request, new(Math.Min(budget, 6000), 128), ct);
            budget -= found.VisitedNodes; partial |= found.IsPartial;
            foreach (var candidate in found.Candidates)
            {
                Add(candidate.Outfit.Items.Select(i => i.Id), DiscoverOrigin.Generated);
                if (cards.Count >= 72) break;
            }
        }
        partial |= !reviewing && (budget <= 0 || cards.Count >= 72);
        var remaining = cards.Values.ToList(); var ordered = new List<DiscoverCard>();
        IReadOnlyList<string> previous = [];
        while (remaining.Count > 0 && ordered.Count < 72)
        {
            ct.ThrowIfCancellationRequested();
            var position = turn + ordered.Count; var origin = (DiscoverOrigin)(position % 3);
            var pool = remaining.Any(c => c.Origin == origin) ? remaining.Where(c => c.Origin == origin) : remaining;
            var novel = position % 4 == 3;
            var next = pool.OrderBy(c => c.ItemIds.Intersect(previous, StringComparer.Ordinal).Count())
                .ThenBy(c => novel ? taste.Affinity(c.ItemIds) : -taste.Affinity(c.ItemIds)).ThenBy(c => c.Key, StringComparer.Ordinal).First();
            ordered.Add(next); remaining.Remove(next); previous = next.ItemIds;
        }
        return new(ordered.AsReadOnly(), partial || remaining.Count > 0);
    }
}
