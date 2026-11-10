using System.Text.Json;
using Wardrobe.Domain;
using Wardrobe.Today.Models;

namespace Wardrobe.Today;

public sealed record TodayOutfitBatch(IReadOnlyList<TodayOutfitProposal> Proposals, bool IsPartial);

public sealed class TodayOutfitService(int maxVisitedNodes = 50000)
{
    public IReadOnlyList<TodayOutfitProposal> Generate(TodayCatalogInput catalog, TodayClimateContext climate, DateOnly day,
        OutfitOccasion occasion, DateTimeOffset? now = null)
        => GenerateCoreAsync(catalog, climate, day, occasion, now ?? TimeProvider.System.GetUtcNow(), default, false).GetAwaiter().GetResult().Proposals;

    public async Task<IReadOnlyList<TodayOutfitProposal>> GenerateAsync(TodayCatalogInput catalog, TodayClimateContext climate, DateOnly day,
        OutfitOccasion occasion, DateTimeOffset now, CancellationToken ct)
        => (await GenerateBatchAsync(catalog, climate, day, occasion, now, ct)).Proposals;

    public Task<TodayOutfitBatch> GenerateBatchAsync(TodayCatalogInput catalog, TodayClimateContext climate, DateOnly day,
        OutfitOccasion occasion, DateTimeOffset now, CancellationToken ct)
        => GenerateCoreAsync(catalog, climate, day, occasion, now, ct, true);

    private async Task<TodayOutfitBatch> GenerateCoreAsync(TodayCatalogInput catalog, TodayClimateContext climate,
        DateOnly day, OutfitOccasion occasion, DateTimeOffset now, CancellationToken ct, bool asynchronous)
    {
        ct.ThrowIfCancellationRequested();
        if (maxVisitedNodes < 1) throw new ArgumentOutOfRangeException(nameof(maxVisitedNodes));
        var history = catalog.History.Where(w => w.Date <= day).ToArray();
        var lastWorn = history.GroupBy(w => w.ItemId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => (DateOnly?)g.Max(w => w.Date));
        var wardrobe = LaundryPolicy.Project(catalog.Garments, now).Where(i => i.Availability == Availability.Available &&
            OutfitSlots.Resolve(i.Category) is not (OutfitSlot.Swimwear or OutfitSlot.Unknown) && i.StyleProfile != GarmentStyleProfile.Unknown).ToArray();
        var byId = wardrobe.ToDictionary(i => i.Id, StringComparer.Ordinal);
        var proposals = new Dictionary<string, TodayOutfitProposal>(StringComparer.Ordinal);
        var styleAffinity = new Dictionary<string, int>(StringComparer.Ordinal);
        void Add(ClothingItem anchor, IReadOnlyList<ClothingItem> pieces, string? source, OutfitQualityEvaluation? evaluation = null, bool partial = false)
        {
            var assessment = OutfitStyleRules.Assess(occasion, anchor, pieces);
            if (OutfitSlots.Missing(OutfitEligibility.ActiveSlotsFor(anchor), pieces).Count > 0 || !assessment.IsCompatible) return;
            evaluation ??= OutfitQualityEvaluator.Evaluate(pieces, new(occasion, null, anchor.Id));
            if (evaluation.Tier == RecommendationTier.Incompatible) return;
            var ids = pieces.Select(i => i.Id).Order(StringComparer.Ordinal).ToArray();
            var key = JsonSerializer.Serialize(ids);
            var adjusted = Adjusted(pieces, climate);
            var reason = climate.Band == ThermalBand.None ? "Una idea con tu ropa" : !adjusted
                ? "Sin ajuste meteorológico · revisa las capas y mangas" : climate.Band switch
                { ThermalBand.Cold => "Con una capa para el frío", ThermalBand.Cool => "Con una capa para el fresco", ThermalBand.Hot => "Sin capas para el calor", _ => climate.CoolLater ? "Puede refrescar después" : "Para un día templado" };
            if (climate.IsSaved && climate.Band != ThermalBand.None) reason += " · tiempo guardado";
            if (partial) reason += " · búsqueda parcial";
            if (!proposals.ContainsKey(key))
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
            var anchor = pieces.FirstOrDefault(i => OutfitSlots.Resolve(i.Category) is OutfitSlot.Base or OutfitSlot.MidLayer);
            if (anchor is not null) Add(anchor, pieces, saved.Id);
        }
        var pool = wardrobe.Where(i => climate.Band != ThermalBand.Hot || climate.CoolLater || OutfitSlots.Resolve(i.Category) is not (OutfitSlot.MidLayer or OutfitSlot.Outerwear))
            .Where(i => climate.Band is not (ThermalBand.Cold or ThermalBand.Cool) || OutfitSlots.Resolve(i.Category) != OutfitSlot.Bottoms ||
                !i.Category.StartsWith("Short", StringComparison.OrdinalIgnoreCase)).ToArray();
        var learningWardrobe = catalog.LearningWardrobe ?? catalog.Garments;
        var context = new RecommendationContext(day, now, history, catalog.Preferences)
        {
            WornLooks = catalog.WornLooks,
            LearningWardrobe = learningWardrobe
        };
        var remainingNodes = maxVisitedNodes;
        var isPartial = false;
        foreach (var anchor in pool.Where(i => OutfitSlots.Resolve(i.Category) is OutfitSlot.Base or OutfitSlot.MidLayer)
            .OrderBy(i => lastWorn.GetValueOrDefault(i.Id)).ThenBy(i => i.Id, StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            if (remainingNodes <= 0) { isPartial = true; break; }
            var needsLayer = climate.Band is ThermalBand.Cold or ThermalBand.Cool || climate.CoolLater;
            var request = new RecommendationSearchRequest(anchor, pool, new(occasion, PaletteIntent.Balanced, anchor.Id), context,
                [anchor.Id], [], new HashSet<string>(), needsLayer, needsLayer);
            var options = new RecommendationSearchOptions(remainingNodes);
            var result = asynchronous ? await RecommendationSearch.FindAsync(request, options, ct) : RecommendationSearch.Find(request, options);
            remainingNodes -= result.VisitedNodes;
            isPartial |= result.IsPartial;
            foreach (var candidate in result.Candidates) Add(anchor, candidate.Outfit.Items, null, candidate.Evaluation, result.IsPartial);
        }
        var taste = OutfitTasteProfile.Build(learningWardrobe, catalog.Preferences, catalog.WornLooks, day);
        var ranked = proposals.Values.OrderByDescending(p => p.WeatherAdjusted).ThenBy(p => p.Evaluation!.Tier)
            .ThenBy(p => styleAffinity[p.Key]).ThenBy(p => taste.ExactRank(p.ItemIds)).ThenByDescending(p => taste.Affinity(p.ItemIds)).ThenBy(p => p.LastWorn).ThenBy(p => p.SourceOutfitId is null ? 1 : 0)
            .ThenBy(p => p.SourceOutfitId, StringComparer.Ordinal).ThenBy(p => p.Key, StringComparer.Ordinal).ToArray();
        var selected = TodayProposalSelector.Select(ranked, byId, taste: taste);
        ct.ThrowIfCancellationRequested();
        return new(selected.Select(p => taste.Explain(p.ItemIds) is { Length: > 0 } explanation
            ? p with { Reason = p.Reason + " · " + explanation } : p).ToArray(), isPartial);
    }

    private static bool Adjusted(IReadOnlyList<ClothingItem> items, TodayClimateContext climate)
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
