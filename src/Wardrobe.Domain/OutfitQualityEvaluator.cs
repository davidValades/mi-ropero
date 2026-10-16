namespace Wardrobe.Domain;

public static class OutfitQualityEvaluator
{
    public static OutfitQualityEvaluation Evaluate(IReadOnlyCollection<ClothingItem> items, OutfitQualityContext context)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(context);
        if (!Enum.IsDefined(context.Occasion)) throw new ArgumentOutOfRangeException(nameof(context.Occasion));
        if (context.Intent is { } intent && !Enum.IsDefined(intent)) throw new ArgumentOutOfRangeException(nameof(context.Intent));
        foreach (var item in items)
        {
            ArgumentNullException.ThrowIfNull(item);
            ArgumentNullException.ThrowIfNull(item.StyleAttributes);
            item.StyleAttributes.Validate();
        }
        var pieces = items.DistinctBy(i => i.Id).OrderBy(i => OutfitSlots.Resolve(i.Category)).ThenBy(i => i.Id, StringComparer.Ordinal).ToArray();
        var reasons = new List<RecommendationReason>();
        var unknown = new SortedSet<string>(StringComparer.Ordinal);
        var tier = RecommendationTier.Compatible;
        void Add(string code, IEnumerable<ClothingItem> related, string text, RecommendationTier severity = RecommendationTier.Compatible)
        {
            reasons.Add(new(code, Array.AsReadOnly(related.Select(i => i.Id).Distinct().Order(StringComparer.Ordinal).ToArray()), text));
            if (severity > tier) tier = severity;
        }
        if (pieces.Length == 0)
        {
            Add("structure.empty", [], "Elige prendas para valorar el conjunto.", RecommendationTier.NeedsReview);
            return new(tier, reasons.AsReadOnly(), []);
        }
        var reference = pieces.FirstOrDefault(i => i.Id == context.ReferenceId) ??
            pieces.FirstOrDefault(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.Base) ??
            pieces.FirstOrDefault(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.MidLayer) ?? pieces[0];
        var slots = OutfitEligibility.ActiveSlotsFor(pieces.FirstOrDefault(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.Swimwear) ?? reference);
        var unsupported = pieces.Where(i => !slots.Contains(OutfitSlots.Resolve(i.Category))).ToArray();
        if (unsupported.Length > 0) Add("structure.unsupported", unsupported, "Revisa la categoría de estas prendas.", RecommendationTier.Incompatible);
        var duplicates = pieces.GroupBy(i => OutfitSlots.Resolve(i.Category)).Where(g => g.Count() > 1).SelectMany(g => g).ToArray();
        if (duplicates.Length > 0) Add("structure.duplicate", duplicates, "Hay varias prendas en la misma parte del conjunto.", RecommendationTier.Incompatible);
        if (OutfitSlots.Missing(slots, pieces).Count > 0)
            Add("structure.missing", pieces, "Completa las partes que faltan.", RecommendationTier.NeedsReview);

        var knownStyles = pieces.Where(i => i.StyleProfile != GarmentStyleProfile.Unknown).ToArray();
        if (knownStyles.Length != pieces.Length) unknown.Add("style");
        // Unknown labels never hide an already proven mismatch in the known subset.
        if (knownStyles.Length > 0 && !OutfitStyleRules.Assess(context.Occasion, knownStyles[0], knownStyles).IsCompatible)
            Add("style.incompatible", knownStyles, "Estas prendas no comparten una ocasión compatible.", RecommendationTier.Incompatible);
        else if (knownStyles.Length != pieces.Length)
            Add("style.unknown", pieces.Where(i => i.StyleProfile == GarmentStyleProfile.Unknown), "Revisa el estilo de estas prendas.", RecommendationTier.NeedsReview);

        AssessColors(pieces, reference, context.Intent, unknown, (code, text) => Add(code, pieces, text, RecommendationTier.NeedsReview));

        var shoes = pieces.Where(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.Footwear).ToArray();
        foreach (var shoe in shoes)
        {
            var profile = shoe.StyleAttributes.Footwear;
            if (profile == FootwearProfile.Unknown) { unknown.Add("footwear"); continue; }
            if (context.Occasion == OutfitOccasion.Smart && profile is FootwearProfile.Training or FootwearProfile.Sandal)
                Add("footwear.occasion", [shoe], "Prueba un calzado más acorde con la ocasión arreglada.", RecommendationTier.NeedsReview);
            else if (context.Occasion == OutfitOccasion.Sport && profile != FootwearProfile.Training)
                Add("footwear.occasion", [shoe], "Para entrenar, revisa que el calzado sea adecuado.", RecommendationTier.NeedsReview);
            else if (context.Occasion == OutfitOccasion.Smart && profile == FootwearProfile.Minimalist)
                Add("footwear.minimalist", [shoe], "Calzado minimalista para una ocasión arreglada.");
        }
        var garments = pieces.Where(i => OutfitSlots.Resolve(i.Category) != OutfitSlot.Footwear).ToArray();
        if (garments.Any(i => i.StyleAttributes.Pattern == GarmentPattern.Unknown ||
            i.StyleAttributes.Pattern != GarmentPattern.Solid && i.StyleAttributes.PatternPresence == PatternPresence.Unknown)) unknown.Add("pattern");
        var bold = garments.Where(i => i.StyleAttributes.Pattern is not (GarmentPattern.Unknown or GarmentPattern.Solid) &&
            i.StyleAttributes.PatternPresence == PatternPresence.Bold).ToArray();
        if (bold.Length > 1) Add("pattern.competing", bold, "Dos estampados marcados compiten; prueba una pieza lisa.", RecommendationTier.NeedsReview);
        if (garments.Any(i => i.StyleAttributes.Fit == GarmentFitProfile.Unknown)) unknown.Add("fit");
        var oversized = garments.Where(i => i.StyleAttributes.Fit == GarmentFitProfile.Oversized).ToArray();
        if (oversized.Length > 1) Add("fit.volume", oversized, "Varias piezas amplias: prueba equilibrar el volumen.", RecommendationTier.NeedsReview);
        var midLayers = pieces.Where(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.MidLayer).ToArray();
        if (midLayers.Length > 0 && !pieces.Any(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.Base))
            Add("layers.base", midLayers, "Puedes añadir una camiseta o camisa bajo la capa intermedia.", RecommendationTier.NeedsReview);
        if (garments.Any(i => !HasRecognizedComposition(i.Materials))) unknown.Add("material");
        return new(tier, reasons.AsReadOnly(), Array.AsReadOnly(unknown.ToArray()));
    }

    // Only complete, explicit compositions count as known. This does not establish warmth.
    private static bool HasRecognizedComposition(string? materials)
    {
        if (string.IsNullOrWhiteSpace(materials) || materials.Length > 512) return false;
        var parts = materials.Split([',', ';', '+', '/'], StringSplitOptions.TrimEntries);
        var total = 0;
        foreach (var part in parts)
        {
            var match = System.Text.RegularExpressions.Regex.Match(part,
                @"\A([1-9][0-9]?|100)\s*%\s*(algod[oó]n|cotton|poli[eé]ster|polyester|lana|wool|lino|linen|viscosa|viscose|elastano|elastane|nylon|poliamida|polyamide|seda|silk|acr[ií]lico|acrylic)\z",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(50));
            if (!match.Success) return false;
            total += int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        }
        return total == 100;
    }

    private static void AssessColors(ClothingItem[] pieces, ClothingItem reference, PaletteIntent? intent,
        ISet<string> unknown, Action<string, string> warn)
    {
        if (pieces.Any(i => GarmentColor.For(i) == ColorFamily.Unknown)) unknown.Add("color");
        if (intent is null)
        {
            var known = pieces.Where(i => GarmentColor.For(i) != ColorFamily.Unknown).ToArray();
            if (known.SelectMany((a, index) => known.Skip(index + 1).Select(b =>
                Math.Max(ColorHarmony.Score(GarmentColor.For(a), GarmentColor.For(b)), ColorHarmony.Score(GarmentColor.For(b), GarmentColor.For(a)))))
                .Any(score => score < 7)) warn("color.balance", "Prueba un neutro para equilibrar los colores con menos afinidad.");
            return;
        }
        if (GarmentColor.For(reference) == ColorFamily.Unknown) { unknown.Add("color"); return; }
        var palette = ContextualPalette.For(GarmentColor.For(reference)).ToDictionary(c => c.Color, c => c.Intent);
        var additions = pieces.Where(i => i.Id != reference.Id && GarmentColor.For(i) != ColorFamily.Unknown)
            .Select(i => palette.TryGetValue(GarmentColor.For(i), out var family) ? (PaletteIntent?)family : null).ToArray();
        var invalid = intent switch
        {
            PaletteIntent.Balanced => additions.Any(i => i != PaletteIntent.Balanced),
            PaletteIntent.Related => additions.Any(i => i is not (PaletteIntent.Balanced or PaletteIntent.Related)) ||
                !unknown.Contains("color") && !additions.Contains(PaletteIntent.Related),
            PaletteIntent.Accent => additions.Any(i => i is not (PaletteIntent.Balanced or PaletteIntent.Accent)) ||
                additions.Count(i => i == PaletteIntent.Accent) > 1 || !unknown.Contains("color") && additions.Count(i => i == PaletteIntent.Accent) != 1,
            _ => false
        };
        if (invalid) warn("color.intent", "Acerca los colores a la armonía que has seleccionado.");
    }
}
