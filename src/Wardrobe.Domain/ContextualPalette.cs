namespace Wardrobe.Domain;

public static class GarmentColor
{
    public static ColorFamily For(ClothingItem item) => item.PrimaryColor ?? ColorFamilyDetector.Detect(item.Colors);
}

public enum PaletteIntent { Balanced, Related, Accent }
public sealed record PaletteColor(ColorFamily Color, PaletteIntent Intent, string Reason);

public static class ContextualPalette
{
    // Styling suggestions, not a scientific compatibility score. All consumers share this table.
    public static IReadOnlyList<PaletteColor> For(ColorFamily color)
    {
        if (color == ColorFamily.Unknown) return [];
        var related = color switch
        {
            ColorFamily.Navy or ColorFamily.Blue or ColorFamily.LightBlue => new[] { color, ColorFamily.LightBlue, ColorFamily.Blue, ColorFamily.Navy },
            ColorFamily.Green => [color, ColorFamily.Blue, ColorFamily.Navy],
            ColorFamily.Red or ColorFamily.Burgundy => [color, ColorFamily.Red, ColorFamily.Burgundy, ColorFamily.Pink],
            ColorFamily.Orange or ColorFamily.Terracotta => [color, ColorFamily.Terracotta, ColorFamily.Orange, ColorFamily.Mustard],
            ColorFamily.Yellow or ColorFamily.Mustard => [color, ColorFamily.Mustard, ColorFamily.Yellow, ColorFamily.Terracotta],
            ColorFamily.Purple => [color, ColorFamily.Pink, ColorFamily.Burgundy],
            ColorFamily.Pink => [color, ColorFamily.Purple, ColorFamily.Burgundy],
            ColorFamily.Beige or ColorFamily.Brown => [color, ColorFamily.Beige, ColorFamily.Brown, ColorFamily.Cream],
            ColorFamily.White or ColorFamily.Cream => [color, ColorFamily.White, ColorFamily.Cream],
            _ => [color, ColorFamily.Black, ColorFamily.Gray]
        };
        ColorFamily[] accents = color switch
        {
            ColorFamily.Navy or ColorFamily.Blue or ColorFamily.LightBlue => [ColorFamily.Terracotta, ColorFamily.Mustard, ColorFamily.Burgundy],
            ColorFamily.Green => [ColorFamily.Burgundy, ColorFamily.Terracotta, ColorFamily.Pink],
            ColorFamily.Red or ColorFamily.Burgundy => [ColorFamily.Navy, ColorFamily.Green, ColorFamily.LightBlue],
            ColorFamily.Orange or ColorFamily.Terracotta => [ColorFamily.Navy, ColorFamily.Blue, ColorFamily.Green],
            ColorFamily.Yellow or ColorFamily.Mustard => [ColorFamily.Navy, ColorFamily.Purple, ColorFamily.Burgundy],
            ColorFamily.Purple or ColorFamily.Pink => [ColorFamily.Green, ColorFamily.Mustard, ColorFamily.Navy],
            _ => [ColorFamily.Blue, ColorFamily.Green, ColorFamily.Burgundy]
        };
        ColorFamily[] balanced = color is ColorFamily.White or ColorFamily.Cream or ColorFamily.Beige or ColorFamily.Brown or ColorFamily.Gray or ColorFamily.Black
            ? [ColorFamily.White, ColorFamily.Cream, ColorFamily.Beige, ColorFamily.Gray, ColorFamily.Black, ColorFamily.Navy]
            : [ColorFamily.White, ColorFamily.Cream, ColorFamily.Beige, ColorFamily.Gray, ColorFamily.Brown];
        var result = new List<PaletteColor>();
        var seen = new HashSet<ColorFamily>();
        foreach (var c in balanced.Where(c => !related.Contains(c)))
            if (seen.Add(c)) result.Add(new(c, PaletteIntent.Balanced, "Un neutro que equilibra el conjunto y deja destacar la prenda base."));
        foreach (var c in related)
            if (seen.Add(c)) result.Add(new(c, PaletteIntent.Related, c == color
                ? "Misma familia: prueba distintas intensidades o texturas para un conjunto tonal."
                : "Un tono de la misma familia o cercano que mantiene una combinación suave."));
        foreach (var c in accents)
            if (seen.Add(c)) result.Add(new(c, PaletteIntent.Accent, "Aporta un acento de color; empieza con una sola prenda y equilibra el resto con neutros."));
        return result;
    }

    public static IReadOnlyList<OutfitSuggestion> MatchingItems(ClothingItem anchor, IReadOnlyCollection<ClothingItem> wardrobe, ColorFamily color)
        => OutfitRecommendationEngine.GetFor(anchor, wardrobe).Where(s => GarmentColor.For(s.Item) == color).ToList();
}
