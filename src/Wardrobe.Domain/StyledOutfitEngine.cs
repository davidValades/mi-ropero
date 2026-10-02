namespace Wardrobe.Domain;

public sealed record StyledOutfit(PaletteIntent Intent, string Name, string Explanation, bool StyleAvailable, CompleteOutfit Outfit);

public static class StyledOutfitEngine
{
    public static IReadOnlyList<StyledOutfit> GetFor(ClothingItem anchor, IReadOnlyCollection<ClothingItem> wardrobe, bool includeSwimwear = false)
    {
        var current = wardrobe.FirstOrDefault(i => i.Id == anchor.Id);
        if (current is null || current.Availability != Availability.Available || GarmentColor.For(current) == ColorFamily.Unknown) return [];
        // Older desktop consumers personalize proposals with a standard, unanchored composer.
        // Contextual swimwear must be enabled explicitly by consumers using ActiveSlots.
        if (!includeSwimwear && GarmentTaxonomy.GroupFor(current.Category) == CategoryGroup.Swimwear) return [];
        var composer = new OutfitComposer(wardrobe, current.Id);
        if (!composer.ActiveSlots.Contains(GarmentTaxonomy.GroupFor(current.Category))) return [];
        var required = composer.ActiveSlots.Where(slot => slot != CategoryGroup.Outerwear).ToArray();
        anchor = current;
        var palette = ContextualPalette.For(GarmentColor.For(anchor));
        var group = GarmentTaxonomy.GroupFor(anchor.Category);
        var candidates = required.Where(slot => slot != group).SelectMany(composer.Candidates).ToArray();
        PaletteIntent? Intent(ClothingItem i) => palette.FirstOrDefault(p => p.Color == GarmentColor.For(i))?.Intent;
        var results = new List<StyledOutfit>();
        foreach (var intent in new[] { PaletteIntent.Balanced, PaletteIntent.Related, PaletteIntent.Accent })
        {
            var name = intent switch
            {
                PaletteIntent.Balanced => "Fácil y equilibrada",
                PaletteIntent.Related => "Tonal y análoga",
                _ => "Contraste medido"
            };
            var selected = new List<ClothingItem> { anchor };
            // One related/accent piece establishes the style; the rest can provide neutral balance.
            var lead = candidates.Where(i => Intent(i) == intent)
                .OrderByDescending(lead => required.Count(slot => slot == group || slot == GarmentTaxonomy.GroupFor(lead.Category) ||
                    candidates.Any(i => GarmentTaxonomy.GroupFor(i.Category) == slot &&
                        (Intent(i) == PaletteIntent.Balanced || intent == PaletteIntent.Related && Intent(i) == PaletteIntent.Related))))
                .ThenBy(i => GarmentTaxonomy.GroupFor(i.Category))
                .ThenBy(i => i.Id, StringComparer.Ordinal).FirstOrDefault();
            if (lead is not null) selected.Add(lead);
            foreach (var slot in required.Where(s => !selected.Any(i => GarmentTaxonomy.GroupFor(i.Category) == s)))
            {
                var next = candidates.Where(i => GarmentTaxonomy.GroupFor(i.Category) == slot &&
                    (Intent(i) == PaletteIntent.Balanced || intent == PaletteIntent.Related && Intent(i) == PaletteIntent.Related))
                    .OrderByDescending(i => intent == PaletteIntent.Related && Intent(i) == PaletteIntent.Related)
                    .ThenByDescending(i => selected.Sum(s => ColorHarmony.Score(GarmentColor.For(s), GarmentColor.For(i))))
                    .ThenBy(i => i.Id, StringComparer.Ordinal).FirstOrDefault();
                if (next is not null) selected.Add(next);
            }
            var explanation = lead is null ? "No tienes otra prenda disponible del color adecuado para esta propuesta. Se muestran solo las piezas compatibles que sí tienes." :
                palette.First(p => p.Color == GarmentColor.For(lead)).Reason;
            if (intent == PaletteIntent.Related && lead is not null) explanation += " El resto se completa con tonos cercanos o neutros cuando están disponibles.";
            var outfit = new CompleteOutfit(selected.OrderBy(i => GarmentTaxonomy.GroupFor(i.Category)).ToArray(),
                required.Where(s => !selected.Any(i => GarmentTaxonomy.GroupFor(i.Category) == s)).ToArray());
            results.Add(new(intent, name, explanation, lead is not null, outfit));
        }
        return results;
    }
}
