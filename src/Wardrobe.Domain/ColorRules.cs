using System.Globalization;
using System.Text;

namespace Wardrobe.Domain;

public enum ColorFamily
{
    Unknown,
    Black,
    White,
    Gray,
    Beige,
    Brown,
    Navy,
    Blue,
    Green,
    Red,
    Orange,
    Yellow,
    Purple,
    Pink,
    Cream,
    LightBlue,
    Terracotta,
    Mustard,
    Burgundy
}

public static class ColorFamilyDetector
{
    public static ColorFamily Detect(string? description)
    {
        var value = RemoveAccents(description ?? string.Empty).ToLowerInvariant();
        if (ContainsAny(value, "negro", "black")) return ColorFamily.Black;
        if (ContainsAny(value, "blanco", "blanca", "white")) return ColorFamily.White;
        if (ContainsAny(value, "crema", "crudo", "marfil")) return ColorFamily.Cream;
        if (ContainsAny(value, "gris", "gray", "grey")) return ColorFamily.Gray;
        if (ContainsAny(value, "beige", "arena", "camel", "topo")) return ColorFamily.Beige;
        if (ContainsAny(value, "marron", "chocolate", "brown")) return ColorFamily.Brown;
        if (ContainsAny(value, "marino", "navy")) return ColorFamily.Navy;
        if (ContainsAny(value, "azul claro", "azul cielo", "celeste", "light blue")) return ColorFamily.LightBlue;
        if (ContainsAny(value, "azul", "blue")) return ColorFamily.Blue;
        if (ContainsAny(value, "verde", "green", "oliva", "mint", "menta")) return ColorFamily.Green;
        if (ContainsAny(value, "burdeos", "granate", "burgundy")) return ColorFamily.Burgundy;
        if (ContainsAny(value, "teja", "terracota", "terracotta")) return ColorFamily.Terracotta;
        if (ContainsAny(value, "mostaza", "mustard")) return ColorFamily.Mustard;
        if (ContainsAny(value, "rojo", "roja", "red")) return ColorFamily.Red;
        if (ContainsAny(value, "naranja", "orange")) return ColorFamily.Orange;
        if (ContainsAny(value, "amarillo", "amarilla", "yellow")) return ColorFamily.Yellow;
        if (ContainsAny(value, "morado", "morada", "purple", "violeta")) return ColorFamily.Purple;
        if (ContainsAny(value, "rosa", "pink", "fucsia")) return ColorFamily.Pink;
        return ColorFamily.Unknown;
    }

    private static bool ContainsAny(string value, params string[] terms) => terms.Any(value.Contains);

    private static string RemoveAccents(string value)
    {
        var normalized = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(normalized.Length);
        foreach (var character in normalized)
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark) builder.Append(character);
        return builder.ToString().Normalize(NormalizationForm.FormC);
    }
}

public sealed record OutfitSuggestion(ClothingItem Item, int Score, string Reason);

public enum OutfitHarmony
{
    Unrated,
    Balanced,
    Monochromatic,
    Analogous,
    Accent,
    Flexible
}

public sealed record HarmonyAssessment(OutfitHarmony Harmony, int Score, string Reason);

public sealed record OutfitCandidate(ClothingItem Item, int Score, OutfitHarmony Harmony, string Reason)
{
    public string HarmonyLabel => Harmony switch
    {
        OutfitHarmony.Balanced => "Neutro equilibrado",
        OutfitHarmony.Monochromatic => "Monocromática",
        OutfitHarmony.Analogous => "Análoga",
        OutfitHarmony.Accent => "Acento / complementaria",
        OutfitHarmony.Flexible => "Combinación posible",
        _ => "Sin guía de color"
    };

    public int HarmonyPriority => PriorityFor(Harmony);

    public static int PriorityFor(OutfitHarmony harmony) => harmony switch
    {
        OutfitHarmony.Balanced => 0,
        OutfitHarmony.Monochromatic => 1,
        OutfitHarmony.Analogous => 2,
        OutfitHarmony.Accent => 3,
        OutfitHarmony.Flexible => 4,
        _ => 5
    };
}

public static class OutfitRecommendationEngine
{
    public static IReadOnlyList<OutfitSuggestion> GetFor(ClothingItem anchor, IReadOnlyCollection<ClothingItem> wardrobe, OutfitOccasion? occasion = null, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        ArgumentNullException.ThrowIfNull(wardrobe);
        var instant = now ?? TimeProvider.System.GetUtcNow();
        anchor = anchor.ForAvailabilityEvaluation(instant);
        wardrobe = LaundryPolicy.Project(wardrobe, instant);
        if (anchor.Availability != Availability.Available) return [];

        var anchorGroup = GarmentTaxonomy.GroupFor(anchor.Category);
        var selectedOccasion = occasion ?? OutfitStyleRules.DefaultOccasion(anchor.StyleProfile);
        var activeSlots = OutfitEligibility.ActiveSlotsFor(anchor);
        var anchorLayers = OutfitLayeringRules.For(anchor);
        var candidates = wardrobe
            .Where(item => item.Availability == Availability.Available)
            .Where(item => !ReferenceEquals(item, anchor) && item.Id != anchor.Id)
            .Where(item => IsCompatibleGroup(anchorGroup, GarmentTaxonomy.GroupFor(item.Category)))
            .Where(item => OutfitEligibility.IsEligible(item, OutfitSlots.Resolve(item.Category), activeSlots))
            .Where(item => !OutfitLayeringRules.Conflicts(anchorLayers | OutfitLayeringRules.For(item)))
            .Select(item => new { Suggestion = Score(anchor, item), Assessment = OutfitStyleRules.Assess(selectedOccasion, anchor, [item]) })
            .Where(entry => entry.Assessment.IsCompatible)
            .OrderBy(entry => entry.Assessment.AffinityPenalty)
            .ThenByDescending(entry => entry.Suggestion.Score)
            .ThenBy(entry => entry.Suggestion.Item.Id, StringComparer.Ordinal)
            .Select(entry => entry.Suggestion)
            .ToList();

        return candidates;
    }

    private static bool IsCompatibleGroup(CategoryGroup anchor, CategoryGroup candidate) => anchor switch
    {
        CategoryGroup.Bottoms => candidate is CategoryGroup.Tops or CategoryGroup.Footwear or CategoryGroup.Outerwear,
        CategoryGroup.Tops => candidate is CategoryGroup.Bottoms or CategoryGroup.Footwear or CategoryGroup.Outerwear,
        CategoryGroup.Footwear => candidate is CategoryGroup.Tops or CategoryGroup.Bottoms or CategoryGroup.Outerwear,
        CategoryGroup.Outerwear => candidate is CategoryGroup.Tops or CategoryGroup.Bottoms or CategoryGroup.Footwear,
        CategoryGroup.Swimwear => candidate is CategoryGroup.Tops or CategoryGroup.Footwear,
        _ => candidate != CategoryGroup.Accessories
    };

    private static OutfitSuggestion Score(ClothingItem anchor, ClothingItem candidate)
    {
        var anchorColor = GarmentColor.For(anchor);
        var candidateColor = GarmentColor.For(candidate);
        var colorScore = ColorHarmony.Score(anchorColor, candidateColor);
        var categoryScore = GarmentTaxonomy.GroupFor(candidate.Category) == CategoryGroup.Footwear ? 1 : 2;
        var reason = ColorHarmony.Reason(anchorColor, candidateColor);
        return new OutfitSuggestion(candidate, colorScore + categoryScore, reason);
    }
}

public static class ColorHarmony
{
    public static HarmonyAssessment Assess(ColorFamily first, ColorFamily second)
    {
        var score = Score(first, second);
        if (first == ColorFamily.Unknown || second == ColorFamily.Unknown)
            return new(OutfitHarmony.Unrated, score, Reason(first, second));
        if (IsNeutral(first) || IsNeutral(second))
            return new(OutfitHarmony.Balanced, score, Reason(first, second));
        if (first == second)
            return new(OutfitHarmony.Monochromatic, score, Reason(first, second));

        var pairing = ContextualPalette.For(first).FirstOrDefault(p => p.Color == second);
        if (pairing?.Intent == PaletteIntent.Related || AreAnalogous(first, second))
            return new(OutfitHarmony.Analogous, score, Reason(first, second));
        if (pairing?.Intent == PaletteIntent.Accent || AreComplementary(first, second))
            return new(OutfitHarmony.Accent, score, Reason(first, second));

        return new(OutfitHarmony.Flexible, score, Reason(first, second));
    }

    public static int Score(ColorFamily first, ColorFamily second)
    {
        if (first == ColorFamily.Unknown || second == ColorFamily.Unknown) return 5;
        var pairing = ContextualPalette.For(first).FirstOrDefault(p => p.Color == second);
        if (pairing is not null) return pairing.Intent switch { PaletteIntent.Balanced => 10, PaletteIntent.Related => 8, _ => 7 };
        if (first == second) return 7;
        if (IsNeutral(second)) return 10;
        if (IsNeutral(first)) return 9;
        if (first == ColorFamily.Green && second is ColorFamily.Navy or ColorFamily.Brown or ColorFamily.Blue) return 9;
        if (first == ColorFamily.Blue && second is ColorFamily.Green or ColorFamily.Brown or ColorFamily.Orange) return 8;
        if (AreAnalogous(first, second)) return 8;
        if (AreComplementary(first, second)) return 7;
        return 4;
    }

    public static string Reason(ColorFamily first, ColorFamily second)
    {
        if (first == ColorFamily.Unknown || second == ColorFamily.Unknown) return "Indica el color principal para valorar esta combinación.";
        var pairing = ContextualPalette.For(first).FirstOrDefault(p => p.Color == second);
        if (pairing is not null) return pairing.Reason;
        if (IsNeutral(second)) return "Combina como neutro y deja el protagonismo a la prenda base.";
        if (first == second) return "Mantiene una combinación monocromática y equilibrada.";
        if (AreAnalogous(first, second)) return "Usa colores cercanos en la rueda cromática.";
        if (AreComplementary(first, second)) return "Aporta un contraste cromático controlado.";
        return "Es una combinación posible, aunque con más contraste.";
    }

    private static bool IsNeutral(ColorFamily color) => color is ColorFamily.Black or ColorFamily.White or ColorFamily.Gray or ColorFamily.Beige or ColorFamily.Brown;

    private static bool AreAnalogous(ColorFamily first, ColorFamily second) =>
        (first, second) is (ColorFamily.Green, ColorFamily.Blue) or (ColorFamily.Blue, ColorFamily.Green) or
        (ColorFamily.Red, ColorFamily.Purple) or (ColorFamily.Purple, ColorFamily.Red) or
        (ColorFamily.Orange, ColorFamily.Yellow) or (ColorFamily.Yellow, ColorFamily.Orange);

    private static bool AreComplementary(ColorFamily first, ColorFamily second) =>
        (first, second) is (ColorFamily.Green, ColorFamily.Red) or (ColorFamily.Red, ColorFamily.Green) or
        (ColorFamily.Blue, ColorFamily.Orange) or (ColorFamily.Orange, ColorFamily.Blue) or
        (ColorFamily.Purple, ColorFamily.Yellow) or (ColorFamily.Yellow, ColorFamily.Purple);
}
