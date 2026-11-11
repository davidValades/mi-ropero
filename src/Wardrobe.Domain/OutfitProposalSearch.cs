namespace Wardrobe.Domain;

public sealed record OutfitSearchResult(CompleteOutfit Outfit, bool PaletteAvailable, string Explanation, int CandidateRepresentatives = 0)
{
    public OutfitQualityEvaluation? Evaluation { get; init; }
}

/// <summary>Joint search, reduced only by equivalent rule inputs, never by a candidate limit.</summary>
public static class OutfitProposalSearch
{
    public static OutfitSearchResult Find(ClothingItem anchor, IReadOnlyCollection<ClothingItem> wardrobe,
        OutfitOccasion occasion, PaletteIntent? intent, IReadOnlyCollection<ClothingItem>? fixedItems = null,
        IReadOnlyCollection<string>? previousSelectionIds = null, bool includeOptionalOuterwear = false)
        => FindInitial(anchor, wardrobe, occasion, intent, fixedItems, previousSelectionIds, includeOptionalOuterwear, false);

    public static OutfitSearchResult FindWithLayers(ClothingItem anchor, IReadOnlyCollection<ClothingItem> wardrobe,
        OutfitOccasion occasion, PaletteIntent? intent, bool includeOptionalOuterwear = false,
        IReadOnlyCollection<ClothingItem>? fixedItems = null)
        => FindInitial(anchor, wardrobe, occasion, intent, fixedItems, null, includeOptionalOuterwear, true);

    private static OutfitSearchResult FindInitial(ClothingItem anchor, IReadOnlyCollection<ClothingItem> wardrobe,
        OutfitOccasion occasion, PaletteIntent? intent, IReadOnlyCollection<ClothingItem>? fixedItems,
        IReadOnlyCollection<string>? previousSelectionIds, bool includeOptionalOuterwear, bool includeOptionalMidLayer)
    {
        var result = FindCore(anchor, wardrobe, occasion, intent, fixedItems, previousSelectionIds, includeOptionalOuterwear, null, null, null,
            includeOptionalMidLayer: includeOptionalMidLayer);
        // Initial proposals may use a sweater alone when no complete shirt outfit
        // satisfies the requested mode. Variation never takes this path: its empty
        // optional slots and selected upper layers remain explicitly protected.
        if ((!result.Outfit.IsComplete || intent.HasValue && !result.PaletteAvailable) &&
            OutfitSlots.Resolve(anchor.Category) is not (OutfitSlot.Base or OutfitSlot.MidLayer or OutfitSlot.Swimwear) &&
            !(fixedItems ?? []).Any(i => OutfitSlots.Resolve(i.Category) is OutfitSlot.Base or OutfitSlot.MidLayer))
        {
            // Try a compatible base + sweater before falling back to a sweater alone.
            var layered = FindCore(anchor, wardrobe, occasion, intent, fixedItems, previousSelectionIds, includeOptionalOuterwear, null, null, null,
                includeOptionalMidLayer: true);
            if (layered.Outfit.IsComplete && layered.PaletteAvailable) return layered;
            var alternative = FindCore(anchor, wardrobe.Where(i => OutfitSlots.Resolve(i.Category) != OutfitSlot.Base).ToArray(),
                occasion, intent, fixedItems, previousSelectionIds, includeOptionalOuterwear, null, null, null);
            if (alternative.Outfit.MissingGroups.Count < result.Outfit.MissingGroups.Count ||
                alternative.Outfit.MissingGroups.Count == result.Outfit.MissingGroups.Count && alternative.PaletteAvailable && !result.PaletteAvailable)
                return alternative;
        }
        return result;
    }

    internal static OutfitSearchResult FindVariation(ClothingItem anchor, IReadOnlyCollection<ClothingItem> wardrobe,
        OutfitOccasion occasion, PaletteIntent? intent, IReadOnlyCollection<ClothingItem> fixedItems,
        IReadOnlyCollection<string> previousSelectionIds, bool includeOptionalOuterwear, IReadOnlyCollection<string> shownIds,
        IReadOnlyCollection<OutfitSlot> preserveOccupied, IReadOnlyCollection<OutfitSlot> protectedEmpty)
        => FindCore(anchor, wardrobe, occasion, intent, fixedItems, previousSelectionIds, includeOptionalOuterwear, shownIds, preserveOccupied, protectedEmpty,
            fixAnchor: fixedItems.Any(i => i.Id == anchor.Id));

    private static OutfitSearchResult FindCore(ClothingItem anchor, IReadOnlyCollection<ClothingItem> wardrobe,
        OutfitOccasion occasion, PaletteIntent? intent, IReadOnlyCollection<ClothingItem>? fixedItems,
        IReadOnlyCollection<string>? previousSelectionIds, bool includeOptionalOuterwear, IReadOnlyCollection<string>? shownIds,
        IReadOnlyCollection<OutfitSlot>? preserveOccupied, IReadOnlyCollection<OutfitSlot>? protectedEmpty, bool fixAnchor = true,
        bool includeOptionalMidLayer = false)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        ArgumentNullException.ThrowIfNull(wardrobe);
        if (intent.HasValue && !Enum.IsDefined(intent.Value)) throw new ArgumentOutOfRangeException(nameof(intent));
        var slots = OutfitEligibility.ActiveSlotsFor(anchor);
        var referenceSlot = OutfitSlots.Resolve(anchor.Category);
        bool IsReference(ClothingItem item) => OutfitSlots.Resolve(item.Category) == referenceSlot;
        var fixedPieces = (fixAnchor ? (fixedItems ?? []).Prepend(anchor) : fixedItems ?? []).DistinctBy(i => i.Id).ToArray();
        var layering = fixedPieces.Concat(wardrobe).Distinct().ToDictionary(item => item, OutfitLayeringRules.For);
        var fixedLayers = fixedPieces.Aggregate(LayeringTraits.None, (layers, item) => layers | layering[item]);
        var required = slots.Where(g => !OutfitSlots.IsOptional(g, fixedPieces)).ToArray();
        // Initial suggestions prefer a base under a sweater, without making it
        // compulsory for saving a manually chosen outfit. Variation never refills
        // an optional slot the user emptied.
        var preferredLayers = new HashSet<OutfitSlot>();
        if (shownIds is null && fixedPieces.Any(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.MidLayer &&
                (layering[i] & LayeringTraits.HighNeck) == 0))
            preferredLayers.Add(OutfitSlot.Base);
        if (includeOptionalMidLayer && slots.Contains(OutfitSlot.MidLayer))
            preferredLayers.Add(OutfitSlot.MidLayer);
        var preferTshirt = shownIds is null && anchor.Category.Equals("Sudadera",StringComparison.OrdinalIgnoreCase);
        CompleteOutfit Build(IEnumerable<ClothingItem> items)
        {
            var pieces = items.OrderBy(i => OutfitSlots.Resolve(i.Category)).ThenBy(i => i.Id, StringComparer.Ordinal).ToArray();
            return new(pieces, OutfitSlots.Missing(slots, pieces));
        }
        var fixedAssessment = OutfitStyleRules.Assess(occasion, anchor, fixedPieces);
        if (OutfitLayeringRules.Conflicts(fixedLayers))
            return new(Build(fixedPieces), false, OutfitLayeringRules.HasNecklineConflict(fixedLayers)
                ? OutfitLayeringRules.NecklineAdvice : OutfitLayeringRules.SeasonalAdvice);
        if (!fixedAssessment.IsCompatible || fixedPieces.Any(i => !OutfitEligibility.IsEligible(i, OutfitSlots.Resolve(i.Category), slots)) ||
            fixedPieces.GroupBy(i => OutfitSlots.Resolve(i.Category)).Any(g => g.Count() > 1))
            return new(Build(fixedPieces), false, fixedAssessment.Reason ?? "Las piezas fijadas requieren una elección manual.");
        var palette = ContextualPalette.For(GarmentColor.For(anchor)).ToDictionary(p => p.Color, p => p.Intent);
        PaletteIntent? ColorIntent(ClothingItem item) => palette.TryGetValue(GarmentColor.For(item), out var value) ? value : null;
        bool PaletteAdmits(ClothingItem item) => intent is null || ColorIntent(item) is { } colorIntent && intent switch
        {
            PaletteIntent.Balanced => colorIntent == PaletteIntent.Balanced,
            PaletteIntent.Related => colorIntent is PaletteIntent.Balanced or PaletteIntent.Related,
            PaletteIntent.Accent => colorIntent is PaletteIntent.Balanced or PaletteIntent.Accent,
            _ => false
        };
        // The colour reference is not a compulsory garment. An equivalent reference
        // replacement remains valid even when its own family is not a neutral/accent.
        bool CandidateAdmitted(ClothingItem item) => !fixAnchor && IsReference(item) && GarmentColor.For(item) == GarmentColor.For(anchor) || PaletteAdmits(item);
        bool PaletteValid(IReadOnlyCollection<ClothingItem> pieces)
        {
            var additions = pieces.Where(i => !IsReference(i)).ToArray();
            if (intent is null) return true;
            if (!additions.All(PaletteAdmits)) return false;
            return intent switch
            {
                PaletteIntent.Balanced => additions.Length > 0,
                PaletteIntent.Related => additions.Any(i => ColorIntent(i) == PaletteIntent.Related),
                PaletteIntent.Accent => additions.Count(i => ColorIntent(i) == PaletteIntent.Accent) == 1,
                _ => false
            };
        }
        if (!slots.Contains(OutfitSlot.Swimwear) && !fixedPieces.Any(i => OutfitSlots.Resolve(i.Category) is OutfitSlot.Base or OutfitSlot.MidLayer) &&
            !wardrobe.Any(i => OutfitEligibility.IsEligible(i, OutfitSlot.Base, slots) && PaletteAdmits(i) &&
                OutfitStyleRules.Assess(occasion, anchor, [.. fixedPieces, i]).IsCompatible))
            required = required.Select(g => g == OutfitSlot.Base ? OutfitSlot.MidLayer : g).ToArray();
        var previous = (previousSelectionIds ?? []).ToHashSet(StringComparer.Ordinal);
        var shown = (shownIds ?? []).ToHashSet(StringComparer.Ordinal);
        var occupied = (preserveOccupied ?? []).ToHashSet();
        var empty = (protectedEmpty ?? []).ToHashSet();
        bool IsFresh(ClothingItem item) => shownIds is not null && !shown.Contains(item.Id) && !previous.Contains(item.Id);
        var searchSlots = slots.Where(g => !empty.Contains(g) && !fixedPieces.Any(i => OutfitSlots.Resolve(i.Category) == g) &&
            (g != OutfitSlot.Outerwear || includeOptionalOuterwear) &&
            (g != OutfitSlot.MidLayer || occupied.Contains(g) || required.Contains(g) || preferredLayers.Contains(g)) &&
            (g != OutfitSlot.Base || shownIds is null || !fixedPieces.Any(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.MidLayer) || occupied.Contains(g))).ToArray();
        var pools = searchSlots.Select(slot => wardrobe
            .Where(i => OutfitEligibility.IsEligible(i, slot, slots) && CandidateAdmitted(i) &&
                !OutfitLayeringRules.Conflicts(fixedLayers | layering[i]) &&
                OutfitStyleRules.Assess(occasion, anchor, [.. fixedPieces, i]).IsCompatible)
            .GroupBy(i => (i.StyleProfile, Color: GarmentColor.For(i), Layers: layering[i],
                SweatshirtBase: preferTshirt &&
                    i.Category.Equals("Camiseta", StringComparison.OrdinalIgnoreCase)))
            .SelectMany(group =>
            {
                var ordered = group.OrderBy(i => i.Id, StringComparer.Ordinal).ToArray();
                if (shownIds is not null)
                {
                    // Equivalent rule inputs need only a fresh, current and previously
                    // shown representative. A shown partner may unlock a fresh piece.
                    return new[] { ordered.FirstOrDefault(IsFresh), ordered.FirstOrDefault(i => previous.Contains(i.Id)),
                        ordered.FirstOrDefault(i => !previous.Contains(i.Id)) }
                        .OfType<ClothingItem>().DistinctBy(i => i.Id).ToArray();
                }
                var alternate = previous.Count > 0 ? ordered.FirstOrDefault(i => !previous.Contains(i.Id)) : null;
                return alternate is null || alternate.Id == ordered[0].Id ? new[] { ordered[0] } : [ordered[0], alternate];
            }).OrderBy(i => i.Id, StringComparer.Ordinal).ToArray()).ToArray();
        var selected = fixedPieces.ToList();
        var colorFamilies = fixedPieces.Concat(pools.SelectMany(pool => pool)).Select(GarmentColor.For).Distinct().ToArray();
        var scores = colorFamilies.ToDictionary(a => a, a => colorFamilies.ToDictionary(b => b, b => ColorHarmony.Score(a, b)));
        int PairScore(ClothingItem a, ClothingItem b) => scores[GarmentColor.For(a)][GarmentColor.For(b)];
        var penalties = pools.Select(pool => pool.Select(item =>
            OutfitStyleRules.Assess(occasion, anchor, [item]).AffinityPenalty).ToArray()).ToArray();
        var fixedScores = pools.Select(pool => pool.Select(item => fixedPieces.Sum(piece => PairScore(item, piece))).ToArray()).ToArray();
        var selectedIndices = Enumerable.Repeat(-1, pools.Length).ToArray();
        var pairScores = new Dictionary<(int First, int Second), int[,]>();
        for (var first = 0; first < pools.Length; first++)
        for (var second = first + 1; second < pools.Length; second++)
        {
            var matrix = new int[pools[first].Length, pools[second].Length];
            for (var i = 0; i < pools[first].Length; i++)
            for (var j = 0; j < pools[second].Length; j++) matrix[i,j] = PairScore(pools[first][i], pools[second][j]);
            pairScores.Add((first, second), matrix);
        }
        var initialColor = 0;
        for (var i = 0; i < fixedPieces.Length; i++)
        for (var j = i + 1; j < fixedPieces.Length; j++) initialColor += PairScore(fixedPieces[i], fixedPieces[j]);
        var remainingRequired = new int[pools.Length + 1];
        for (var i = pools.Length - 1; i >= 0; i--) remainingRequired[i] = remainingRequired[i + 1] + (required.Contains(searchSlots[i]) ? 1 : 0);
        var fixedPaletteAllowed = fixedPieces.Where(item => item.Id != anchor.Id).All(PaletteAdmits);
        var fixedChanged = fixedPieces.Count(item => !previous.Contains(item.Id));
        var maximumChanged = fixedChanged + pools.Count(pool => pool.Any(item => !previous.Contains(item.Id)));
        var fixedFresh = fixedPieces.Count(IsFresh);
        var maximumFresh = fixedFresh + pools.Count(pool => pool.Any(IsFresh));
        var maximumLayers = fixedPieces.Count(i=>preferredLayers.Contains(OutfitSlots.Resolve(i.Category))) +
            searchSlots.Select((slot,index)=>(slot,index)).Count(p=>preferredLayers.Contains(p.slot) && pools[p.index].Length>0);
        var maximumTshirt = preferTshirt && fixedPieces.Concat(pools.SelectMany(p=>p)).Any(i=>i.Category.Equals("Camiseta",StringComparison.OrdinalIgnoreCase)) ? 1 : 0;
        ClothingItem[]? best = null;
        (int Covered, int Palette, int Layers, int Tshirt, int Fresh, int Affinity, int Changed, int Coat, int Color, string Signature) bestRank = default;
        void Visit(int depth, int covered, int penalty, int color, int accents, int related, int fresh, int changed, bool coat,
            LayeringTraits layers)
        {
            var maximumCoverage = covered + remainingRequired[depth];
            if (best is not null && (maximumCoverage < bestRank.Covered ||
                maximumCoverage == bestRank.Covered && bestRank.Palette == 1 &&
                bestRank.Layers == maximumLayers && bestRank.Tshirt == maximumTshirt &&
                bestRank.Fresh == maximumFresh && (previous.Count == 0 || bestRank.Changed == maximumChanged) && penalty > -bestRank.Affinity)) return;
            if (depth < pools.Length)
            {
                for (var index = 0; index < pools[depth].Length; index++)
                {
                    var candidate = pools[depth][index];
                    var nextLayers = layers | layering[candidate];
                    if (OutfitLayeringRules.Conflicts(nextLayers)) continue;
                    if (selected.Any(piece => OutfitStyleRules.Denied(piece.StyleProfile, candidate.StyleProfile))) continue;
                    var nextAccents = accents + (!IsReference(candidate) && ColorIntent(candidate) == PaletteIntent.Accent ? 1 : 0);
                    if (intent == PaletteIntent.Accent && nextAccents > 1) continue;
                    var nextColor = color + fixedScores[depth][index];
                    for (var earlier = 0; earlier < depth; earlier++)
                        if (selectedIndices[earlier] >= 0) nextColor += pairScores[(earlier, depth)][selectedIndices[earlier], index];
                    selectedIndices[depth] = index;
                    selected.Add(candidate);
                    Visit(depth + 1, covered + (required.Contains(searchSlots[depth]) ? 1 : 0), penalty + penalties[depth][index],
                        nextColor, nextAccents, related + (!IsReference(candidate) && ColorIntent(candidate) == PaletteIntent.Related ? 1 : 0),
                        fresh + (IsFresh(candidate) ? 1 : 0), changed + (previous.Contains(candidate.Id) ? 0 : 1),
                        coat || searchSlots[depth] == OutfitSlot.Outerwear, nextLayers);
                    selected.RemoveAt(selected.Count - 1);
                }
                selectedIndices[depth] = -1;
                if (!occupied.Contains(searchSlots[depth]))
                    Visit(depth + 1, covered, penalty, color, accents, related, fresh, changed, coat, layers);
                return;
            }
            var paletteAvailable = intent is null || fixedPaletteAllowed && intent switch
            {
                PaletteIntent.Balanced => selected.Count > 1,
                PaletteIntent.Related => related > 0,
                PaletteIntent.Accent => accents == 1,
                _ => false
            };
            var rank = (Covered: covered, Palette: paletteAvailable ? 1 : 0,
                Layers: selected.Count(i=>preferredLayers.Contains(OutfitSlots.Resolve(i.Category))),
                Tshirt: preferTshirt && selected.Any(i=>i.Category.Equals("Camiseta",StringComparison.OrdinalIgnoreCase)) ? 1 : 0,
                Fresh: fresh, Affinity: -penalty,
                Changed: previous.Count > 0 ? changed : 0,
                Coat: includeOptionalOuterwear && coat ? 1 : 0, Color: color, Signature: "");
            if (best is not null && rank.Covered == bestRank.Covered && rank.Palette == bestRank.Palette && rank.Layers == bestRank.Layers && rank.Tshirt == bestRank.Tshirt && rank.Fresh == bestRank.Fresh && rank.Affinity == bestRank.Affinity &&
                rank.Changed == bestRank.Changed && rank.Coat == bestRank.Coat && rank.Color == bestRank.Color)
                rank.Signature = string.Join("|", selected.Select(item => item.Id).Order(StringComparer.Ordinal));
            bool Better() => best is null || rank.Covered != bestRank.Covered ? best is null || rank.Covered > bestRank.Covered :
                rank.Palette != bestRank.Palette ? rank.Palette > bestRank.Palette :
                rank.Layers != bestRank.Layers ? rank.Layers > bestRank.Layers :
                rank.Tshirt != bestRank.Tshirt ? rank.Tshirt > bestRank.Tshirt :
                rank.Fresh != bestRank.Fresh ? rank.Fresh > bestRank.Fresh :
                rank.Changed != bestRank.Changed ? rank.Changed > bestRank.Changed :
                rank.Affinity != bestRank.Affinity ? rank.Affinity > bestRank.Affinity :
                rank.Coat != bestRank.Coat ? rank.Coat > bestRank.Coat :
                rank.Color != bestRank.Color ? rank.Color > bestRank.Color : string.CompareOrdinal(rank.Signature, bestRank.Signature) < 0;
            if (Better())
            {
                best = selected.ToArray();
                rank.Signature = string.Join("|", selected.Select(item => item.Id).Order(StringComparer.Ordinal));
                bestRank = rank;
            }
        }
        Visit(0, required.Count(group => fixedPieces.Any(item => OutfitSlots.Resolve(item.Category) == group)), fixedAssessment.AffinityPenalty, initialColor,
            fixedPieces.Count(item => item.Id != anchor.Id && ColorIntent(item) == PaletteIntent.Accent),
            fixedPieces.Count(item => item.Id != anchor.Id && ColorIntent(item) == PaletteIntent.Related),
            fixedFresh, fixedChanged, fixedPieces.Any(item => OutfitSlots.Resolve(item.Category) == OutfitSlot.Outerwear), fixedLayers);
        var result = Build(best ?? fixedPieces);
        var available = PaletteValid(result.Items);
        var explanation = !available ? "No hay otra prenda revisada con la armonía solicitada. Se conservan las piezas compatibles." :
            !result.IsComplete ? "Faltan prendas compatibles y revisadas para completar el conjunto. Puedes elegir en Ver todas." :
            intent switch
            {
                PaletteIntent.Balanced => "Neutros que equilibran la prenda principal.",
                PaletteIntent.Related => "Tonos cercanos y neutros para una combinación suave.",
                PaletteIntent.Accent => "Un único acento de color, equilibrado con neutros.",
                _ => "Conjunto compatible con la ocasión, ordenado por afinidad y color."
            };
        return new(result, available, explanation, pools.Sum(p => p.Length));
    }
}
