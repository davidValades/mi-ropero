namespace Wardrobe.Domain;

public sealed record OutfitSearchResult(CompleteOutfit Outfit, bool PaletteAvailable, string Explanation, int CandidateRepresentatives = 0);

/// <summary>Joint search, reduced only by equivalent rule inputs, never by a candidate limit.</summary>
public static class OutfitProposalSearch
{
    public static OutfitSearchResult Find(ClothingItem anchor, IReadOnlyCollection<ClothingItem> wardrobe,
        OutfitOccasion occasion, PaletteIntent? intent, IReadOnlyCollection<ClothingItem>? fixedItems = null,
        IReadOnlyCollection<string>? previousSelectionIds = null, bool includeOptionalOuterwear = false)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        ArgumentNullException.ThrowIfNull(wardrobe);
        if (intent.HasValue && !Enum.IsDefined(intent.Value)) throw new ArgumentOutOfRangeException(nameof(intent));
        var slots = OutfitEligibility.ActiveSlotsFor(anchor);
        var required = slots.Where(g => g != CategoryGroup.Outerwear).ToArray();
        var fixedPieces = (fixedItems ?? []).Where(i => i.Id != anchor.Id).Prepend(anchor).DistinctBy(i => i.Id).ToArray();
        CompleteOutfit Build(IEnumerable<ClothingItem> items)
        {
            var pieces = items.OrderBy(i => GarmentTaxonomy.GroupFor(i.Category)).ThenBy(i => i.Id, StringComparer.Ordinal).ToArray();
            return new(pieces, required.Where(g => !pieces.Any(i => GarmentTaxonomy.GroupFor(i.Category) == g)).ToArray());
        }
        var fixedAssessment = OutfitStyleRules.Assess(occasion, anchor, fixedPieces);
        if (!fixedAssessment.IsCompatible || fixedPieces.Any(i => !OutfitEligibility.IsEligible(i, GarmentTaxonomy.GroupFor(i.Category), slots)) ||
            fixedPieces.GroupBy(i => GarmentTaxonomy.GroupFor(i.Category)).Any(g => g.Count() > 1))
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
        bool PaletteValid(IReadOnlyCollection<ClothingItem> pieces)
        {
            var additions = pieces.Where(i => i.Id != anchor.Id).ToArray();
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
        var previous = (previousSelectionIds ?? []).ToHashSet(StringComparer.Ordinal);
        var searchSlots = slots.Where(g => !fixedPieces.Any(i => GarmentTaxonomy.GroupFor(i.Category) == g) &&
            (g != CategoryGroup.Outerwear || includeOptionalOuterwear)).ToArray();
        var pools = searchSlots.Select(slot => wardrobe
            .Where(i => OutfitEligibility.IsEligible(i, slot, slots) && PaletteAdmits(i) &&
                OutfitStyleRules.Assess(occasion, anchor, [.. fixedPieces, i]).IsCompatible)
            .GroupBy(i => (i.StyleProfile, Color: GarmentColor.For(i)))
            .SelectMany(group =>
            {
                var ordered = group.OrderBy(i => i.Id, StringComparer.Ordinal).ToArray();
                var alternate = previous.Count > 0 ? ordered.FirstOrDefault(i => !previous.Contains(i.Id)) : null;
                return alternate is null || alternate.Id == ordered[0].Id ? new[] { ordered[0] } : [ordered[0], alternate];
            }).OrderBy(i => i.Id, StringComparer.Ordinal).ToArray()).ToArray();
        var selected = fixedPieces.ToList();
        ClothingItem[]? best = null;
        (int Covered, int Palette, int Affinity, int Changed, int Coat, int Color, string Signature) bestRank = default;
        void Visit(int depth)
        {
            if (depth < pools.Length)
            {
                foreach (var candidate in pools[depth])
                {
                    selected.Add(candidate);
                    var compatible = OutfitStyleRules.Assess(occasion, anchor, selected).IsCompatible;
                    var accents = intent == PaletteIntent.Accent ? selected.Count(i => i.Id != anchor.Id && ColorIntent(i) == PaletteIntent.Accent) : 0;
                    if (compatible && accents <= 1) Visit(depth + 1);
                    selected.RemoveAt(selected.Count - 1);
                }
                Visit(depth + 1);
                return;
            }
            var outfit = Build(selected);
            var affinity = OutfitStyleRules.Assess(occasion, anchor, outfit.Items).AffinityPenalty;
            var color = 0;
            for (var i = 0; i < outfit.Items.Count; i++)
            for (var j = i + 1; j < outfit.Items.Count; j++)
                color += ColorHarmony.Score(GarmentColor.For(outfit.Items[i]), GarmentColor.For(outfit.Items[j]));
            var ids = outfit.Items.Select(i => i.Id).Order(StringComparer.Ordinal).ToArray();
            var rank = (Covered: required.Length - outfit.MissingGroups.Count, Palette: PaletteValid(selected) ? 1 : 0,
                Affinity: -affinity, Changed: previous.Count > 0 && !previous.SetEquals(ids) ? 1 : 0,
                Coat: includeOptionalOuterwear && outfit.Items.Any(i => GarmentTaxonomy.GroupFor(i.Category) == CategoryGroup.Outerwear) ? 1 : 0,
                Color: color, Signature: string.Join("|", ids));
            bool Better() => best is null || rank.Covered != bestRank.Covered ? best is null || rank.Covered > bestRank.Covered :
                rank.Palette != bestRank.Palette ? rank.Palette > bestRank.Palette :
                rank.Affinity != bestRank.Affinity ? rank.Affinity > bestRank.Affinity :
                rank.Changed != bestRank.Changed ? rank.Changed > bestRank.Changed :
                rank.Coat != bestRank.Coat ? rank.Coat > bestRank.Coat :
                rank.Color != bestRank.Color ? rank.Color > bestRank.Color : string.CompareOrdinal(rank.Signature, bestRank.Signature) < 0;
            if (Better()) { best = outfit.Items.ToArray(); bestRank = rank; }
        }
        Visit(0);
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
