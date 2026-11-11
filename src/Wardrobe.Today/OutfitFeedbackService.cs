using Wardrobe.Domain;
using Wardrobe.Today.Models;

namespace Wardrobe.Today;

public enum OutfitFeedbackArea { Structure, Color, Style, Layers, Weather }
public sealed record OutfitFeedbackDimension(OutfitFeedbackArea Area, string Label, int? Score, string? Advice);
public sealed record OutfitFeedback(int? Score, bool IsPartial, IReadOnlyList<OutfitFeedbackDimension> Dimensions,
    IReadOnlyList<string> Tips, IReadOnlyList<string> AvailabilityWarnings);

public static class OutfitFeedbackService
{
    public static OutfitFeedback Evaluate(IReadOnlyCollection<ClothingItem> items, ClothingItem? reference,
        OutfitOccasion? occasion, PaletteIntent? intent, TodayClimateContext climate, DateTimeOffset now, int missingItems = 0)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(climate);
        if (occasion.HasValue && !Enum.IsDefined(occasion.Value)) throw new ArgumentOutOfRangeException(nameof(occasion));
        if (intent.HasValue && !Enum.IsDefined(intent.Value)) throw new ArgumentOutOfRangeException(nameof(intent));
        if (missingItems < 0) throw new ArgumentOutOfRangeException(nameof(missingItems));
        var pieces = items.DistinctBy(i => i.Id).ToArray();
        if (pieces.Length == 0) return new(null, true, [], ["Elige prendas para valorar el conjunto."], []);
        // The colour reference must be part of the evaluated outfit, never a stale
        // garment retained from a previous draft.
        var anchor = pieces.FirstOrDefault(i => i.Id == reference?.Id) ??
            pieces.FirstOrDefault(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.Base) ?? pieces[0];
        var slots = OutfitEligibility.ActiveSlotsFor(pieces.FirstOrDefault(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.Swimwear) ?? anchor);
        var missing = OutfitSlots.Missing(slots, pieces).Count + missingItems;
        var duplicateSlots = pieces.GroupBy(i => OutfitSlots.Resolve(i.Category)).Count(g => g.Count() > 1);
        var unsupported = pieces.Any(i => !slots.Contains(OutfitSlots.Resolve(i.Category)));
        var structure = missing == 0 && duplicateSlots == 0 && !unsupported ? 100 : Math.Max(0,100 - missing*25 - duplicateSlots*25 - (unsupported ? 25 : 0));
        var dimensions = new List<OutfitFeedbackDimension>
        {
            new(OutfitFeedbackArea.Structure,"Prendas",structure,missing > 0 ? "Completa las prendas que faltan en el conjunto." :
                duplicateSlots > 0 || unsupported ? "Revisa las prendas repetidas o su categoría." : null)
        };
        var partial = missingItems > 0 || occasion is null;

        var colors = pieces.Select(GarmentColor.For).ToArray();
        int? colorScore = null; string? colorAdvice = null;
        var unknownColors = colors.Any(c => c == ColorFamily.Unknown);
        partial |= unknownColors;
        if (pieces.Length < 2 || GarmentColor.For(anchor) == ColorFamily.Unknown && intent.HasValue)
        { partial = true; colorAdvice = "Completa el color principal para valorar la armonía."; }
        else if (intent is { } mode)
        {
            var palette = ContextualPalette.For(GarmentColor.For(anchor)).ToDictionary(p => p.Color,p => p.Intent);
            var additions = pieces.Where(i => i.Id != anchor.Id && GarmentColor.For(i) != ColorFamily.Unknown).Select(i =>
                palette.TryGetValue(GarmentColor.For(i),out var p) ? (PaletteIntent?)p : null).ToArray();
            var knownViolation = mode switch
            {
                PaletteIntent.Balanced => additions.Any(p => p != PaletteIntent.Balanced),
                PaletteIntent.Related => additions.Any(p => p is not (PaletteIntent.Balanced or PaletteIntent.Related)),
                PaletteIntent.Accent => additions.Any(p => p is not (PaletteIntent.Balanced or PaletteIntent.Accent)) || additions.Count(p => p == PaletteIntent.Accent)>1,
                _ => false
            };
            var valid = !unknownColors && mode switch
            {
                PaletteIntent.Balanced => additions.All(p => p == PaletteIntent.Balanced),
                PaletteIntent.Related => additions.All(p => p is PaletteIntent.Balanced or PaletteIntent.Related) && additions.Contains(PaletteIntent.Related),
                PaletteIntent.Accent => additions.All(p => p is PaletteIntent.Balanced or PaletteIntent.Accent) && additions.Count(p => p == PaletteIntent.Accent) == 1,
                _ => false
            };
            colorScore = knownViolation || !unknownColors && !valid ? 60 : unknownColors ? null : 100;
            if (colorScore == 60) colorAdvice = mode switch
            {
                PaletteIntent.Related => "Para un conjunto tonal, acerca los colores a la familia de la prenda principal y equilibra con neutros.",
                PaletteIntent.Accent => "Para contraste, deja un solo acento compatible y equilibra el resto con neutros.",
                _ => "Para combinar fácil, acompaña la prenda principal con neutros de su paleta."
            };
            else if (unknownColors) colorAdvice = "Completa el color principal para valorar la armonía.";
        }
        else
        {
            // Null mode (e.g. legacy saved outfit) has no invented tonal objective.
            // A supported contrast is as coherent as a supported tonal pairing.
            var knownColors = pieces.Where(i=>GarmentColor.For(i)!=ColorFamily.Unknown).ToArray();
            var weakPair = knownColors.SelectMany((a,i) => knownColors.Skip(i+1).Select(b =>
                Math.Max(ColorHarmony.Score(GarmentColor.For(a),GarmentColor.For(b)),ColorHarmony.Score(GarmentColor.For(b),GarmentColor.For(a)))))
                .Any(score => score < 7);
            colorScore = weakPair ? 70 : unknownColors ? null : 100;
            if (weakPair) colorAdvice = "Prueba un neutro para equilibrar los colores con menos afinidad.";
            else if (unknownColors) colorAdvice = "Completa el color principal para valorar la armonía.";
        }
        dimensions.Add(new(OutfitFeedbackArea.Color,"Colores",colorScore,colorAdvice));

        var knownStyles = pieces.Where(i => i.StyleProfile != GarmentStyleProfile.Unknown).ToArray();
        var styleUnknown = knownStyles.Length != pieces.Length;
        partial |= styleUnknown;
        // Assess the known subset first: an unknown tag must not hide a proven
        // sportswear/dress mismatch among other pieces.
        var knownAssessment = knownStyles.Length == 0 ? null : OutfitStyleRules.Assess(occasion ?? OutfitOccasion.Daily,knownStyles[0],knownStyles);
        var styleScore = knownAssessment is { IsCompatible:false } ? 40 : styleUnknown ? (int?)null : 100;
        string? styleAdvice = styleUnknown ? "Completa el estilo de las prendas para valorar la ocasión." : null;
        if (styleScore == 40)
        {
            var wrongOccasion = occasion is { } selectedOccasion ? knownStyles.FirstOrDefault(i =>
                !OutfitStyleRules.Assess(selectedOccasion,i,[i]).IsCompatible) : null;
            if (wrongOccasion is not null)
                styleAdvice = $"{wrongOccasion.Model ?? wrongOccasion.Category} no encaja en {OutfitOccasionLabels.Label(occasion!.Value)}; prueba otra prenda o cambia la ocasión.";
            else
            {
                var conflict = knownStyles.SelectMany((a,i) => knownStyles.Skip(i+1).Select(b => (A:a,B:b)))
                    .First(pair => !OutfitStyleRules.Assess(OutfitOccasion.Daily,pair.A,[pair.A,pair.B]).IsCompatible);
                styleAdvice = $"{conflict.A.Model ?? conflict.A.Category} y {conflict.B.Model ?? conflict.B.Category} mezclan estilos deportivo, de playa o arreglado; prueba otra prenda.";
            }
        }
        dimensions.Add(new(OutfitFeedbackArea.Style,"Estilo y ocasión",styleScore,styleAdvice));

        var mid = pieces.FirstOrDefault(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.MidLayer);
        var layerReasons = OutfitQualityEvaluator.Evaluate(pieces, new(occasion ?? OutfitOccasion.Daily, null, anchor.Id)).Reasons;
        var layerConflict = layerReasons.FirstOrDefault(reason => reason.Code is "layers.neckline" or "season.layers");
        var baseMissing = layerReasons.Any(reason => reason.Code == "layers.base");
        var layerAdvice = layerConflict?.Text;
        if (layerAdvice is null && baseMissing)
            layerAdvice = mid!.Category.Equals("Sudadera", StringComparison.OrdinalIgnoreCase)
                ? "Añade una camiseta debajo de la sudadera, si quieres completar las capas."
                : "Añade una camisa o camiseta debajo del jersey, si quieres completar las capas.";
        dimensions.Add(new(OutfitFeedbackArea.Layers, "Capas", layerConflict is not null ? 50 : baseMissing ? 70 : 100, layerAdvice));
        var hasLayer = mid is not null || pieces.Any(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.Outerwear);
        int? weatherScore = null; string? weatherAdvice = null;
        if (climate.Band == ThermalBand.None) { partial = true; weatherAdvice = "Sin previsión válida: el tiempo no influye en la nota."; }
        else
        {
            partial |= climate.IsApproximate;
            weatherScore = 100;
            if (climate.Band is ThermalBand.Cold or ThermalBand.Cool && !hasLayer)
            { weatherScore = 50; weatherAdvice = "Añade un jersey o abrigo para el fresco previsto."; }
            else if (climate.Band == ThermalBand.Hot && hasLayer && !climate.CoolLater)
            { weatherScore = 50; weatherAdvice = "Puedes quitar una capa para el calor previsto."; }
            else if (climate.CoolLater && !hasLayer)
            { weatherScore = 70; weatherAdvice = "Lleva un jersey o abrigo opcional: puede refrescar después."; }
        }
        dimensions.Add(new(OutfitFeedbackArea.Weather,"Tiempo",weatherScore,weatherAdvice));
        // Equal-weight average of ONLY evaluated dimensions. Missing information
        // never earns points; the UI explicitly labels this result as partial.
        var rated = dimensions.Where(d => d.Score.HasValue).Select(d => d.Score!.Value).ToArray();
        int? score = rated.Length == 0 ? null : (int)Math.Round(rated.Average(),MidpointRounding.AwayFromZero);
        var tips = dimensions.OrderBy(d => d.Area switch { OutfitFeedbackArea.Structure => 0, OutfitFeedbackArea.Style => 1,
                OutfitFeedbackArea.Layers => 2, OutfitFeedbackArea.Color => 3, _ => 4 })
            .Where(d => d.Score is < 100 && d.Advice is not null).Select(d => d.Advice!).Take(2).ToArray();
        var warnings = pieces.Where(i => LaundryPolicy.EffectiveAvailability(i.Availability,i.Laundry,now) != Availability.Available)
            .Select(i => $"{i.Model ?? i.Category} · {i.Id}: no disponible ahora.").ToArray();
        return new(score,partial,dimensions,tips,warnings);
    }
}
