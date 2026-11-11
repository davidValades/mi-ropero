namespace Wardrobe.Domain;

public sealed record RecommendationContext(DateOnly Day, DateTimeOffset Now,
    IReadOnlyList<WearEntry> History, IReadOnlyList<OutfitPreference> Preferences)
{
    public IReadOnlyList<WearLookEntry> WornLooks { get; init; } = [];
    public IReadOnlyCollection<ClothingItem>? LearningWardrobe { get; init; }
}
public sealed record RecommendationSearchRequest(ClothingItem Anchor, IReadOnlyCollection<ClothingItem> Wardrobe,
    OutfitQualityContext Quality, RecommendationContext Context, IReadOnlyCollection<string> FixedIds,
    IReadOnlyCollection<OutfitSlot> ProtectedEmptySlots, IReadOnlySet<string> ShownSignatures,
    bool IncludeOuterwear, bool IncludeMidLayer)
{
    public IReadOnlySet<string> PreviousSelectionIds { get; init; } = new HashSet<string>();
}
public sealed record RecommendationSearchOptions(int MaxVisitedNodes = 50000, int YieldEveryNodes = 256,
    bool RankCandidates = true);
public sealed record RecommendationSearchResult(IReadOnlyList<OutfitSearchResult> Candidates, bool IsExhausted, bool IsPartial, int VisitedNodes = 0)
{
    public OutfitSearchResult? PartialOutfit { get; init; }
}

/// <summary>Bounded joint search over real garment identities; observations never register a wear.</summary>
public static class RecommendationSearch
{
    public static Task<RecommendationSearchResult> FindAsync(RecommendationSearchRequest request,
        RecommendationSearchOptions options, CancellationToken ct) => FindCoreAsync(request, options, ct, true);

    // Compatibility entry point for synchronous consumers; interactive callers use FindAsync.
    public static RecommendationSearchResult Find(RecommendationSearchRequest request, RecommendationSearchOptions? options = null)
        => FindCoreAsync(request, options ?? new(), default, false).GetAwaiter().GetResult();

    private static async Task<RecommendationSearchResult> FindCoreAsync(RecommendationSearchRequest request,
        RecommendationSearchOptions options, CancellationToken ct, bool yield)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(request.Anchor);
        ArgumentNullException.ThrowIfNull(request.Wardrobe);
        ArgumentNullException.ThrowIfNull(request.Quality);
        ArgumentNullException.ThrowIfNull(request.Context);
        ArgumentNullException.ThrowIfNull(request.FixedIds);
        ArgumentNullException.ThrowIfNull(request.ProtectedEmptySlots);
        ArgumentNullException.ThrowIfNull(request.ShownSignatures);
        ArgumentNullException.ThrowIfNull(request.Context.History);
        ArgumentNullException.ThrowIfNull(request.Context.Preferences);
        ArgumentNullException.ThrowIfNull(request.Context.WornLooks);
        if (!Enum.IsDefined(request.Quality.Occasion) || request.Quality.Intent is { } mode && !Enum.IsDefined(mode) ||
            request.ProtectedEmptySlots.Any(s => !Enum.IsDefined(s))) throw new ArgumentException("Contexto de búsqueda no válido.");
        if (options.MaxVisitedNodes < 1 || options.YieldEveryNodes < 1) throw new ArgumentOutOfRangeException(nameof(options));
        ct.ThrowIfCancellationRequested();
        var nodes = 0; var partial = false;
        async ValueTask<bool> Tick()
        {
            ct.ThrowIfCancellationRequested();
            if (nodes >= options.MaxVisitedNodes) { partial = true; return false; }
            nodes++;
            if (yield && nodes % options.YieldEveryNodes == 0) { await Task.Yield(); ct.ThrowIfCancellationRequested(); }
            return true;
        }
        var projected = new Dictionary<string, ClothingItem>(StringComparer.Ordinal);
        var layersById = new Dictionary<string, LayeringTraits>(StringComparer.Ordinal);
        foreach (var item in request.Wardrobe)
        {
            if (!await Tick()) return new([], false, true, nodes);
            ArgumentNullException.ThrowIfNull(item);
            if (!projected.TryAdd(item.Id, item.ForAvailabilityEvaluation(request.Context.Now))) throw new ArgumentException("Identidad de prenda duplicada.");
            layersById.Add(item.Id, OutfitLayeringRules.For(item));
        }
        var wardrobe = projected.Values.ToArray();
        IReadOnlyCollection<ClothingItem> learningWardrobe = wardrobe;
        if (request.Context.LearningWardrobe is { } metadata)
        {
            var prepared = new List<ClothingItem>();
            foreach (var item in metadata)
            {
                if (!await Tick()) return new([], false, true, nodes);
                ArgumentNullException.ThrowIfNull(item);
                prepared.Add(item);
            }
            learningWardrobe = prepared;
        }
        var slots = OutfitEligibility.ActiveSlotsFor(request.Anchor);
        var fixedIds = request.FixedIds.ToHashSet(StringComparer.Ordinal);
        var pieces = wardrobe.Where(i => fixedIds.Contains(i.Id)).ToList();
        var fixedLayers = pieces.Aggregate(LayeringTraits.None, (layers, item) => layers | layersById[item.Id]);
        // A fixed, known reference permits safe early color pruning. Moving or
        // unknown references are evaluated only after the actual look exists.
        var fixedReference = pieces.FirstOrDefault(i => i.Id == request.Quality.ReferenceId && GarmentColor.For(i) != ColorFamily.Unknown);
        var palette = fixedReference is null ? null : ContextualPalette.For(GarmentColor.For(fixedReference)).ToDictionary(p => p.Color, p => p.Intent);
        bool AdmittedColor(ClothingItem item)
        {
            if (palette is null || request.Quality.Intent is null || GarmentColor.For(item) == ColorFamily.Unknown) return true;
            var kind = palette.TryGetValue(GarmentColor.For(item), out var intent) ? (PaletteIntent?)intent : null;
            return request.Quality.Intent switch
            {
                PaletteIntent.Balanced => kind == PaletteIntent.Balanced,
                PaletteIntent.Related => kind is PaletteIntent.Balanced or PaletteIntent.Related,
                PaletteIntent.Accent => kind is PaletteIntent.Balanced or PaletteIntent.Accent,
                _ => true
            };
        }
        bool Eligible(ClothingItem item) => OutfitEligibility.IsEligible(item, OutfitSlots.Resolve(item.Category), slots, request.Context.Now);
        if (pieces.Count != fixedIds.Count || pieces.Any(i => !Eligible(i) || request.ProtectedEmptySlots.Contains(OutfitSlots.Resolve(i.Category))) ||
            pieces.GroupBy(i => OutfitSlots.Resolve(i.Category)).Any(g => g.Count() > 1) || OutfitLayeringRules.Conflicts(fixedLayers) ||
            !OutfitStyleRules.Assess(request.Quality.Occasion, request.Anchor, pieces).IsCompatible)
            return new([], true, false, nodes);
        var lastWorn = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var wear in request.Context.History)
        {
            if (!await Tick()) return new([], false, true, nodes);
            if (wear.Date <= request.Context.Day) lastWorn[wear.ItemId] = Math.Max(lastWorn.GetValueOrDefault(wear.ItemId, -1), wear.Date.DayNumber);
        }
        var preferences = new List<OutfitPreference>();
        foreach (var preference in request.Context.Preferences)
        {
            if (!await Tick()) return new([], false, true, nodes);
            preferences.Add(preference);
        }
        var wornLooks = new List<WearLookEntry>();
        foreach (var look in request.Context.WornLooks)
        {
            if (!await Tick()) return new([], false, true, nodes);
            wornLooks.Add(look);
        }
        var searchSlots = slots.Where(s => !request.ProtectedEmptySlots.Contains(s) && !pieces.Any(i => OutfitSlots.Resolve(i.Category) == s) &&
            (s != OutfitSlot.Outerwear || request.IncludeOuterwear) &&
            (s != OutfitSlot.MidLayer || request.IncludeMidLayer || !pieces.Any(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.Base))).ToArray();
        var slotIndices = searchSlots.Select((slot, index) => (slot, index)).ToDictionary(p => p.slot, p => p.index);
        var preparedPools = searchSlots.Select(_ => new List<ClothingItem>()).ToArray();
        // Partition once: rescanning the complete wardrobe for every slot can use
        // the interactive budget before the first combination is explored.
        foreach (var item in wardrobe)
        {
            if (!await Tick()) return new([], false, true, nodes);
            if (slotIndices.TryGetValue(OutfitSlots.Resolve(item.Category), out var index) && Eligible(item) && AdmittedColor(item) &&
                !OutfitLayeringRules.Conflicts(fixedLayers | layersById[item.Id]) &&
                OutfitStyleRules.Assess(request.Quality.Occasion, request.Anchor, [.. pieces, item]).IsCompatible)
                preparedPools[index].Add(item);
        }
        var pools = new ClothingItem[searchSlots.Length][];
        for (var index = 0; index < searchSlots.Length; index++)
        {
            pools[index] = preparedPools[index].OrderBy(i => lastWorn.GetValueOrDefault(i.Id, -1)).ThenBy(i => i.Id, StringComparer.Ordinal).ToArray();
            ct.ThrowIfCancellationRequested();
        }
        var results = new Dictionary<string, OutfitSearchResult>(StringComparer.Ordinal);
        OutfitSearchResult? partialOutfit = null;
        async Task Visit(int depth, LayeringTraits layers)
        {
            if (!await Tick()) return;
            if (depth != searchSlots.Length)
            {
                foreach (var item in pools[depth])
                {
                    if (partial || !await Tick()) break;
                    if (!request.IncludeMidLayer && searchSlots[depth] == OutfitSlot.MidLayer &&
                        pieces.Any(p => OutfitSlots.Resolve(p.Category) == OutfitSlot.Base)) continue;
                    var nextLayers = layers | layersById[item.Id];
                    if (OutfitLayeringRules.Conflicts(nextLayers)) continue;
                    if (pieces.Any(p => OutfitStyleRules.Denied(p.StyleProfile, item.StyleProfile))) continue;
                    pieces.Add(item); await Visit(depth + 1, nextLayers); pieces.RemoveAt(pieces.Count - 1);
                }
                // Explore an unfilled required slot too, so an incomplete catalog still
                // returns its useful partial draft without claiming it is a full match.
                if (!partial) await Visit(depth + 1, layers);
                return;
            }
            if (pieces.Count == 0) return;
            var signature = OutfitPreferenceKey.Create(pieces.Select(i => i.Id).ToArray());
            if (request.ShownSignatures.Contains(signature)) return;
            var replacementReference = pieces.FirstOrDefault(i => OutfitSlots.Resolve(i.Category) == OutfitSlots.Resolve(request.Anchor.Category));
            var evaluation = OutfitQualityEvaluator.Evaluate(pieces, pieces.Any(i => i.Id == request.Quality.ReferenceId) ? request.Quality :
                request.Quality with { ReferenceId = replacementReference?.Id }, layers);
            if (evaluation.Tier == RecommendationTier.Incompatible || evaluation.Reasons.Any(r => r.Code == "color.intent")) return;
            var outfit = new CompleteOutfit(pieces.OrderBy(i => OutfitSlots.Resolve(i.Category)).ThenBy(i => i.Id, StringComparer.Ordinal).ToArray(), OutfitSlots.Missing(slots, pieces));
            var candidate = new OutfitSearchResult(outfit, request.Quality.Intent is null ||
                pieces.Any(i => i.Id != request.Quality.ReferenceId && GarmentColor.For(i) != ColorFamily.Unknown) && !evaluation.UnevaluatedDimensions.Contains("color"),
                evaluation.Reasons.FirstOrDefault()?.Text ?? "Prendas coherentes con la ocasión y la armonía elegida.")
                { Evaluation = evaluation };
            if (outfit.IsComplete) results[signature] = candidate;
            else if (partialOutfit is null || outfit.MissingGroups.Count < partialOutfit.Outfit.MissingGroups.Count ||
                outfit.MissingGroups.Count == partialOutfit.Outfit.MissingGroups.Count && outfit.Items.Count > partialOutfit.Outfit.Items.Count)
                partialOutfit = candidate;
        }
        await Visit(0, fixedLayers);
        // Final ordering has bounded input; yield/check before sorting as well as during traversal.
        if (yield) await Task.Yield();
        ct.ThrowIfCancellationRequested();
        // Today ranks the combined candidates across anchors itself. Keep the
        // normal ranked path for the creator and other interactive consumers.
        if (!options.RankCandidates)
            return new(Array.AsReadOnly(results.Values.ToArray()), !partial, partial, nodes) { PartialOutfit = partialOutfit };
        int LayerPreference(OutfitSearchResult candidate) => candidate.Outfit.Items.Any(i =>
            OutfitSlots.Resolve(i.Category) == OutfitSlot.MidLayer && (layersById[i.Id] & LayeringTraits.HighNeck) == 0) &&
            !candidate.Outfit.Items.Any(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.Base) ? 1 : 0;
        int TshirtPreference(OutfitSearchResult candidate) => request.Anchor.Category.Equals("Sudadera", StringComparison.OrdinalIgnoreCase) &&
            !candidate.Outfit.Items.Any(i => i.Category.Equals("Camiseta", StringComparison.OrdinalIgnoreCase)) ? 1 : 0;
        ct.ThrowIfCancellationRequested();
        var taste = OutfitTasteProfile.Build(learningWardrobe, preferences, wornLooks, request.Context.Day);
        ct.ThrowIfCancellationRequested();
        var comparer = Comparer<((int, int, int, int, int, double, long, int) Rank, string Signature)>.Create((a, b) =>
        {
            var order = a.Rank.CompareTo(b.Rank);
            return order != 0 ? order : StringComparer.Ordinal.Compare(a.Signature, b.Signature);
        });
        var ranked = new SortedDictionary<((int, int, int, int, int, double, long, int) Rank, string Signature), OutfitSearchResult>(comparer);
        var rankedCount = 0;
        foreach (var pair in results)
        {
            ct.ThrowIfCancellationRequested();
            if (yield && ++rankedCount % options.YieldEveryNodes == 0) await Task.Yield();
            var candidate = pair.Value;
            var ids = candidate.Outfit.Items.Select(i => i.Id).ToArray();
            if (taste.Explain(ids) is { } personalReason)
                candidate = candidate with { Explanation = candidate.Explanation + " " + personalReason };
            var reference = candidate.Outfit.Items.FirstOrDefault(i => i.Id == request.Anchor.Id) ??
                candidate.Outfit.Items.FirstOrDefault(i => OutfitSlots.Resolve(i.Category) == OutfitSlots.Resolve(request.Anchor.Category)) ?? candidate.Outfit.Items[0];
            var rank = ((int)candidate.Evaluation!.Tier, LayerPreference(candidate), TshirtPreference(candidate),
                OutfitStyleRules.Assess(request.Quality.Occasion, reference, candidate.Outfit.Items).AffinityPenalty,
                taste.ExactRank(pair.Key), -taste.Affinity(ids), candidate.Outfit.Items.Sum(i => (long)lastWorn.GetValueOrDefault(i.Id, -1)),
                candidate.Outfit.Items.Count(i => request.PreviousSelectionIds.Contains(i.Id)));
            var signature = string.Join("|", candidate.Outfit.Items.Select(i => i.Id).Order(StringComparer.Ordinal));
            ranked.Add((rank, signature + "\0" + pair.Key), candidate);
        }
        var ordered = new OutfitSearchResult[ranked.Count];
        var position = 0;
        foreach (var candidate in ranked.Values)
        {
            ct.ThrowIfCancellationRequested();
            if (yield && position % options.YieldEveryNodes == 0) await Task.Yield();
            ordered[position++] = candidate;
        }
        ct.ThrowIfCancellationRequested();
        return new(Array.AsReadOnly(ordered), !partial, partial, nodes) { PartialOutfit = partialOutfit };
    }
}
