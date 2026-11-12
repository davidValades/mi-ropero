using System.Text.Json;
using Wardrobe.Domain;
using Wardrobe.Today.Models;

namespace Wardrobe.Today;

public sealed record TodayOutfitBatch(IReadOnlyList<TodayOutfitProposal> Proposals, bool IsPartial);

public sealed class TodayOutfitService(int? maxVisitedNodes = null)
{
    public IReadOnlyList<TodayOutfitProposal> Generate(TodayCatalogInput catalog, TodayClimateContext climate, DateOnly day,
        OutfitOccasion occasion, DateTimeOffset? now = null)
        => GenerateCoreAsync(catalog, climate, day, occasion, now ?? TimeProvider.System.GetUtcNow(), default, false).GetAwaiter().GetResult().Proposals;

    public async Task<IReadOnlyList<TodayOutfitProposal>> GenerateAsync(TodayCatalogInput catalog, TodayClimateContext climate, DateOnly day,
        OutfitOccasion occasion, DateTimeOffset now, CancellationToken ct)
        => (await GenerateBatchAsync(catalog, climate, day, occasion, now, ct)).Proposals;

    public Task<TodayOutfitBatch> GenerateBatchAsync(TodayCatalogInput catalog, TodayClimateContext climate, DateOnly day,
        OutfitOccasion occasion, DateTimeOffset now, CancellationToken ct, IReadOnlyList<string>? fixedItemIds = null)
        => GenerateCoreAsync(catalog, climate, day, occasion, now, ct, true, fixedItemIds);

    private async Task<TodayOutfitBatch> GenerateCoreAsync(TodayCatalogInput catalog, TodayClimateContext climate,
        DateOnly day, OutfitOccasion occasion, DateTimeOffset now, CancellationToken ct, bool asynchronous, IReadOnlyList<string>? fixedItemIds = null)
    {
        ct.ThrowIfCancellationRequested();
        if (maxVisitedNodes is < 1) throw new ArgumentOutOfRangeException(nameof(maxVisitedNodes));
        var fixedIds = (fixedItemIds ?? []).ToHashSet(StringComparer.Ordinal);
        if (fixedIds.Count > 2 || fixedIds.Count != (fixedItemIds?.Count ?? 0) || fixedIds.Any(string.IsNullOrWhiteSpace))
            return new([], false);
        PaletteIntent? colorIntent = fixedIds.Count == 0 ? PaletteIntent.Balanced : null;
        var wardrobe = LaundryPolicy.Project(catalog.Garments, now).Where(i => i.Availability == Availability.Available &&
            OutfitSlots.Resolve(i.Category) != OutfitSlot.Unknown &&
            (OutfitSlots.Resolve(i.Category) != OutfitSlot.Swimwear || fixedIds.Contains(i.Id)) &&
            i.StyleProfile != GarmentStyleProfile.Unknown).ToArray();
        var byId = wardrobe.ToDictionary(i => i.Id, StringComparer.Ordinal);
        var fixedPieces = wardrobe.Where(i => fixedIds.Contains(i.Id)).ToArray();
        if (fixedPieces.Length != fixedIds.Count || fixedPieces.Select(i => OutfitSlots.Resolve(i.Category)).Distinct().Count() != fixedPieces.Length)
            return new([], false);
        var fixedAnchor = fixedPieces.FirstOrDefault(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.Swimwear)
            ?? fixedPieces.FirstOrDefault(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.Base)
            ?? fixedPieces.FirstOrDefault(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.MidLayer);
        IReadOnlyList<ClothingItem> WithFixedPieces(ClothingItem anchor) => fixedIds.Contains(anchor.Id) ? fixedPieces : [anchor, .. fixedPieces];
        var learningWardrobe = catalog.LearningWardrobe ?? catalog.Garments;
        var learningIds = learningWardrobe.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        var rawRecords = 0;
        async ValueTask Checkpoint()
        {
            ct.ThrowIfCancellationRequested();
            if (asynchronous && ++rawRecords % 128 == 0) await Task.Delay(1, ct);
        }
        // Rotation uses only the latest eligible past wear; votes use their last
        // replacement. Preserve each real wear date for taste, but not duplicate rows.
        var lastWorn = new Dictionary<string, DateOnly?>(StringComparer.Ordinal);
        foreach (var wear in catalog.History)
        {
            await Checkpoint();
            if (wear.Date <= day && byId.ContainsKey(wear.ItemId) &&
                (!lastWorn.TryGetValue(wear.ItemId, out var previous) || wear.Date > previous.GetValueOrDefault())) lastWorn[wear.ItemId] = wear.Date;
        }
        var history = lastWorn.Select(p => new WearEntry(p.Key, p.Value!.Value)).ToArray();
        var latestPreferences = new Dictionary<string, OutfitPreference>(StringComparer.Ordinal);
        foreach (var preference in catalog.Preferences) { await Checkpoint(); latestPreferences[preference.Key] = preference; }
        var preferences = latestPreferences.Values.ToArray();
        var wornLooks = new List<WearLookEntry>();
        var seenWears = new HashSet<(DateOnly Day, string Key)>();
        foreach (var look in catalog.WornLooks)
        {
            await Checkpoint();
            if (look.Id == Guid.Empty || look.Date == DateOnly.MinValue || look.Date > day || look.ItemIds.Count is < 1 or > 12) continue;
            var ids = look.ItemIds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            if (ids.Length != look.ItemIds.Count || ids.Any(id => !learningIds.Contains(id))) continue;
            if (seenWears.Add((look.Date, OutfitPreferenceKey.Create(ids)))) wornLooks.Add(look);
        }
        var proposals = new Dictionary<string, TodayOutfitProposal>(StringComparer.Ordinal);
        var styleAffinity = new Dictionary<string, int>(StringComparer.Ordinal);
        void Add(ClothingItem anchor, IReadOnlyList<ClothingItem> pieces, string? source, OutfitQualityEvaluation? evaluation = null, bool partial = false)
        {
            if (fixedIds.Count > 0 && !fixedIds.All(id => pieces.Any(piece => piece.Id == id))) return;
            var assessment = OutfitStyleRules.Assess(occasion, anchor, pieces);
            if (OutfitSlots.Missing(OutfitEligibility.ActiveSlotsFor(anchor), pieces).Count > 0 || !assessment.IsCompatible) return;
            evaluation ??= OutfitQualityEvaluator.Evaluate(pieces, new(occasion, null, anchor.Id));
            if (evaluation.Tier == RecommendationTier.Incompatible) return;
            var ids = pieces.Select(i => i.Id).Order(StringComparer.Ordinal).ToArray();
            var key = JsonSerializer.Serialize(ids);
            var (adjusted, reason) = DescribeWeather(pieces, climate);
            if (partial) reason += " · búsqueda parcial";
            if (!proposals.TryGetValue(key, out var previous) ||
                previous.IsPartial && !partial && previous.BaseId == anchor.Id)
            {
                proposals[key] = new(key, anchor.Id, ids, occasion, reason, adjusted, source)
                    { LastWorn = ids.Select(id => lastWorn.GetValueOrDefault(id)).Max(), Evaluation = evaluation, IsPartial = partial };
                styleAffinity[key] = assessment.AffinityPenalty;
            }
        }
        foreach (var saved in catalog.SavedOutfits.OrderBy(o => o.Id, StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            if (saved.ItemIds.Count == 0 || saved.ItemIds.Any(id => !byId.ContainsKey(id))) continue;
            var pieces = saved.ItemIds.Select(id => byId[id]).DistinctBy(i => i.Id).ToArray();
            var anchor = pieces.FirstOrDefault(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.Swimwear)
                ?? pieces.FirstOrDefault(i => OutfitSlots.Resolve(i.Category) is OutfitSlot.Base or OutfitSlot.MidLayer);
            if (anchor is not null) Add(anchor, pieces, saved.Id);
        }
        var pool = wardrobe.Where(i => fixedIds.Contains(i.Id) || climate.Band != ThermalBand.Hot || climate.CoolLater || OutfitSlots.Resolve(i.Category) is not (OutfitSlot.MidLayer or OutfitSlot.Outerwear))
            .Where(i => fixedIds.Contains(i.Id) || climate.Band is not (ThermalBand.Cold or ThermalBand.Cool) || OutfitSlots.Resolve(i.Category) != OutfitSlot.Bottoms ||
                !i.Category.StartsWith("Short", StringComparison.OrdinalIgnoreCase)).ToArray();
        ct.ThrowIfCancellationRequested();
        var taste = OutfitTasteProfile.Build(learningWardrobe, preferences, wornLooks, day);
        var poolIds = pool.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        // Known complete looks are direct candidates, like saved outfits. A limited
        // lexicographic traversal must not erase explicit or confirmed wear evidence.
        var knownLooks = preferences
            .Where(p => p.Value == OutfitPreferenceValue.Like).Select(p => p.ItemIds)
            .Concat(wornLooks.Select(w => w.ItemIds));
        var seenSeeds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ids in knownLooks)
        {
            await Checkpoint();
            if (ids.Count is < 1 or > 12 || ids.Any(id => !poolIds.Contains(id)) ||
                !seenSeeds.Add(OutfitPreferenceKey.Create(ids)) || !taste.IsFamiliar(ids)) continue;
            var pieces = ids.Select(id => byId[id]).DistinctBy(i => i.Id).ToArray();
            var anchor = pieces.FirstOrDefault(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.Swimwear)
                ?? pieces.FirstOrDefault(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.Base)
                ?? pieces.FirstOrDefault(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.MidLayer);
            if (anchor is null || climate.Band != ThermalBand.None && !FitsWeather(pieces, climate)) continue;
            var evaluation = OutfitQualityEvaluator.Evaluate(pieces, new(occasion, colorIntent, anchor.Id));
            if (!evaluation.Reasons.Any(r => r.Code == "color.intent")) Add(anchor, pieces, null, evaluation);
        }
        var context = new RecommendationContext(day, now, history, preferences)
        {
            WornLooks = wornLooks,
            LearningWardrobe = learningWardrobe
        };
        var bySlot = pool.GroupBy(i => OutfitSlots.Resolve(i.Category)).ToDictionary(g => g.Key, g => g.ToArray());
        var balancedColors = new Dictionary<ColorFamily, HashSet<ColorFamily>>();
        bool HasRequiredParts(ClothingItem anchor)
        {
            var color = GarmentColor.For(anchor);
            HashSet<ColorFamily>? admitted = null;
            if (colorIntent.HasValue && !balancedColors.TryGetValue(color, out admitted))
                balancedColors[color] = admitted = ContextualPalette.For(color)
                    .Where(c => c.Intent == PaletteIntent.Balanced).Select(c => c.Color).ToHashSet();
            // This is only a necessary feasibility check. The joint search still
            // evaluates every emitted complete look, including interactions.
            var pieces = WithFixedPieces(anchor);
            return OutfitSlots.Missing(OutfitEligibility.ActiveSlotsFor(anchor), pieces).All(slot =>
                bySlot.TryGetValue(slot, out var candidates) && candidates.Any(item =>
                    (admitted is null || color == ColorFamily.Unknown || GarmentColor.For(item) == ColorFamily.Unknown || admitted.Contains(GarmentColor.For(item))) &&
                    OutfitStyleRules.Assess(occasion, anchor, [.. pieces, item]).IsCompatible));
        }
        var anchorCandidates = fixedAnchor is null
            ? pool.Where(i => OutfitSlots.Resolve(i.Category) is OutfitSlot.Base or OutfitSlot.MidLayer)
            : [fixedAnchor];
        var anchors = anchorCandidates
            .Where(i => OutfitStyleRules.Assess(occasion, i, WithFixedPieces(i)).IsCompatible)
            .Where(i => maxVisitedNodes.HasValue || HasRequiredParts(i))
            .OrderBy(i => lastWorn.GetValueOrDefault(i.Id)).ThenBy(i => i.Id, StringComparer.Ordinal).ToArray();
        // Search prepares the pool twice, learning metadata, and every evidence
        // record before visiting combinations. Reserve productive traversal too.
        var setupNodes = 2L * pool.Length + learningWardrobe.Count + history.Length + preferences.Length + wornLooks.Count;
        // Reach the second bottoms option instead of spending every shallow share
        // on the first bottoms/shoe cross-product. Automatic setup scales linearly;
        // an explicit caller budget, including one node, is never enlarged.
        var productiveNodes = Math.Max(64L, 2L * pool.Count(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.Footwear) + 16);
        var automaticNodes = (int)Math.Min(int.MaxValue, Math.Max(1500L, Math.Min(3, anchors.Length) * (setupNodes + productiveNodes)));
        var remainingNodes = maxVisitedNodes ?? automaticNodes;
        var exhausted = new HashSet<string>(StringComparer.Ordinal);
        var needsLayer = climate.Band is ThermalBand.Cold or ThermalBand.Cool || climate.CoolLater;
        bool HasCompatibleProposal() => proposals.Values.Any(p => p.Evaluation!.Tier == RecommendationTier.Compatible &&
            (climate.Band == ThermalBand.None || p.WeatherAdjusted));

        async Task SearchAnchor(ClothingItem anchor, int quota)
        {
            ct.ThrowIfCancellationRequested();
            var request = new RecommendationSearchRequest(anchor, pool, new(occasion, colorIntent, anchor.Id), context,
                WithFixedPieces(anchor).Select(piece => piece.Id).ToArray(), [], new HashSet<string>(), needsLayer, needsLayer);
            var options = new RecommendationSearchOptions(quota, RankCandidates: false);
            var result = asynchronous ? await RecommendationSearch.FindAsync(request, options, ct) : RecommendationSearch.Find(request, options);
            remainingNodes -= result.VisitedNodes;
            if (result.IsExhausted) exhausted.Add(anchor.Id);
            foreach (var candidate in result.Candidates) Add(anchor, candidate.Outfit.Items, null, candidate.Evaluation, result.IsPartial);
        }

        var index = 0;
        for (; index < anchors.Length && remainingNodes > setupNodes; index++)
        {
            var quota = (int)Math.Min(remainingNodes, Math.Max(setupNodes + productiveNodes, remainingNodes / (anchors.Length - index)));
            await SearchAnchor(anchors[index], quota);
        }

        const int qualityBudget = 6000;
        if (maxVisitedNodes is null && automaticNodes < qualityBudget &&
            exhausted.Count < anchors.Length && !HasCompatibleProposal())
        {
            // Give untried anchors a chance first. Then revisit any truncated
            // anchor with a deeper share, including the last or only anchor.
            remainingNodes += qualityBudget - automaticNodes;
            var untriedCount = anchors.Length - index;
            var minimumProbeNodes = setupNodes + 16;
            var pending = anchors.Skip(index).Concat(anchors.Take(index).Where(a => !exhausted.Contains(a.Id))).ToArray();
            for (var i = 0; i < pending.Length && remainingNodes > setupNodes; i++)
            {
                // Reserve enough to begin each remaining untried anchor when the
                // budget permits. A deep retry must not take those shares.
                var untriedAfterThis = Math.Max(0, untriedCount - i - 1);
                var reserve = Math.Min(untriedAfterThis * minimumProbeNodes, Math.Max(0, remainingNodes - minimumProbeNodes));
                var quota = (int)Math.Min(remainingNodes - reserve, Math.Max(setupNodes + 3 * productiveNodes, remainingNodes / (pending.Length - i)));
                await SearchAnchor(pending[i], quota);
                if (HasCompatibleProposal()) break;
            }
        }
        var ranked = proposals.Values.OrderByDescending(p => p.WeatherAdjusted).ThenBy(p => p.Evaluation!.Tier)
            .ThenBy(p => styleAffinity[p.Key]).ThenBy(p => taste.ExactRank(p.ItemIds)).ThenByDescending(p => taste.Affinity(p.ItemIds)).ThenBy(p => p.LastWorn).ThenBy(p => p.SourceOutfitId is null ? 1 : 0)
            .ThenBy(p => p.SourceOutfitId, StringComparer.Ordinal).ThenBy(p => p.Key, StringComparer.Ordinal).ToArray();
        var selected = TodayProposalSelector.Select(ranked, byId, taste: taste, fixedItemIds: fixedIds);
        ct.ThrowIfCancellationRequested();
        return new(selected.Select(p => taste.Explain(p.ItemIds) is { Length: > 0 } explanation
            ? p with { Reason = p.Reason + " · " + explanation } : p).ToArray(), exhausted.Count < anchors.Length);
    }

    public static (bool Adjusted, string Reason) DescribeWeather(IReadOnlyList<ClothingItem> items, TodayClimateContext climate)
    {
        var adjusted = FitsWeather(items, climate);
        var reason = climate.Band == ThermalBand.None ? "Una idea con tu ropa" : !adjusted
            ? "Sin ajuste meteorológico · revisa las capas y mangas" : climate.Band switch
            {
                ThermalBand.Cold => "Con una capa para el frío",
                ThermalBand.Cool => "Con una capa para el fresco",
                ThermalBand.Hot => "Sin capas para el calor",
                _ => climate.CoolLater ? "Puede refrescar después" : "Para un día templado"
            };
        if (climate.IsSaved && climate.Band != ThermalBand.None) reason += " · tiempo guardado";
        return (adjusted, reason);
    }

    public static bool FitsWeather(IReadOnlyList<ClothingItem> items, TodayClimateContext climate)
    {
        if (climate.Band == ThermalBand.None) return false;
        var layered = items.Any(i => OutfitSlots.Resolve(i.Category) is OutfitSlot.MidLayer or OutfitSlot.Outerwear);
        if (climate.CoolLater) return layered && items.Any(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.Base);
        if (climate.Band is ThermalBand.Cold or ThermalBand.Cool) return layered && items.Any(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.Bottoms && !i.Category.StartsWith("Short", StringComparison.OrdinalIgnoreCase));
        if (climate.Band == ThermalBand.Hot) return !layered && items.Any(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.Base &&
            (i.SleeveLength is SleeveLength.Short or SleeveLength.Sleeveless || (i.Season ?? "").Contains("verano", StringComparison.OrdinalIgnoreCase)));
        return !items.Any(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.Outerwear && (i.Season ?? "").Contains("invierno", StringComparison.OrdinalIgnoreCase));
    }
}
