using System.Globalization;
using System.Text.RegularExpressions;

namespace Wardrobe.Domain;

[Flags]
internal enum LayeringTraits { None = 0, CollaredBase = 1, HighNeck = 2, SummerBottom = 4, WinterLayer = 8 }

internal static partial class OutfitLayeringRules
{
    private const LayeringTraits NecklineConflict = LayeringTraits.CollaredBase | LayeringTraits.HighNeck;
    private const LayeringTraits SeasonalConflict = LayeringTraits.SummerBottom | LayeringTraits.WinterLayer;
    internal const string NecklineAdvice = "El cuello alto puede ir solo. Si añades una capa debajo, prueba una camiseta sin cuello.";
    internal const string SeasonalAdvice = "El pantalón es de verano. Prueba una capa ligera en vez de una de invierno.";

    internal static bool HasNecklineConflict(LayeringTraits traits) => (traits & NecklineConflict) == NecklineConflict;
    internal static bool HasSeasonalConflict(LayeringTraits traits) => (traits & SeasonalConflict) == SeasonalConflict;
    internal static bool Conflicts(LayeringTraits traits) => HasNecklineConflict(traits) || HasSeasonalConflict(traits);

    internal static LayeringTraits For(ClothingItem item)
    {
        var slot = OutfitSlots.Resolve(item.Category);
        if (slot == OutfitSlot.Base)
            return item.Category.Equals("Camisa", StringComparison.OrdinalIgnoreCase) ||
                item.Category.Equals("Polo", StringComparison.OrdinalIgnoreCase) ? LayeringTraits.CollaredBase : LayeringTraits.None;
        if (slot is not (OutfitSlot.MidLayer or OutfitSlot.Bottoms)) return LayeringTraits.None;

        var season = ReadSeason(item.Season);
        if (slot == OutfitSlot.Bottoms)
        {
            var taggedForSummer = (season & Season.Summer) != 0;
            var suitableForWinter = (season & (Season.Winter | Season.AllYear | Season.Transitional)) != 0;
            // Linen distinguishes summer-weight trousers even when also tagged for autumn.
            var summer = !suitableForWinter && (
                taggedForSummer && (season & Season.Autumn) == 0 ||
                (taggedForSummer || season is Season.Unspecified or Season.Spring) && IsDominant(item.Materials, wool: false));
            return summer ? LayeringTraits.SummerBottom : LayeringTraits.None;
        }

        // The legacy import stored descriptions such as "Gris de cuello alto" in Colors.
        var traits = IsHighNeck(item.Subcategory) || IsHighNeck(item.Model) || IsHighNeck(item.Colors)
            ? LayeringTraits.HighNeck : LayeringTraits.None;
        var taggedForWinter = (season & Season.Winter) != 0;
        var suitableForSummer = (season & (Season.Summer | Season.AllYear | Season.Transitional)) != 0;
        // A spring tag alone doesn't make a predominantly wool winter knit summer-weight.
        var winter = !suitableForSummer && (
            taggedForWinter && (season & Season.Spring) == 0 ||
            (taggedForWinter || season is Season.Unspecified or Season.Autumn) && IsDominant(item.Materials, wool: true));
        return winter ? traits | LayeringTraits.WinterLayer : traits;
    }

    private static bool IsHighNeck(string? text) => !string.IsNullOrWhiteSpace(text) && HighNeckDescription().IsMatch(text);

    [GeneratedRegex(@"\b(?:cuello[\s-]+(?:alto|vuelto|(?:de[\s-]+)?cisne|perkins)|turtle[\s-]*neck|roll[\s-]*neck|mock[\s-]*neck)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HighNeckDescription();

    [Flags]
    private enum Season { Unspecified = 0, Spring = 1, Summer = 2, Autumn = 4, Winter = 8, AllYear = 16, Transitional = 32, Other = 64 }

    private static Season ReadSeason(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return Season.Unspecified;
        if (raw.Equals("Todo el año", StringComparison.OrdinalIgnoreCase)) return Season.AllYear;
        var result = Season.Unspecified;
        foreach (var tag in raw.Split([',', ';', '/', '-', '·', '|'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            result |= tag.ToUpperInvariant() switch
            {
                "PRIMAVERA" or "SPRING" => Season.Spring,
                "VERANO" or "SUMMER" => Season.Summer,
                "OTOÑO" or "AUTUMN" or "FALL" => Season.Autumn,
                "INVIERNO" or "WINTER" => Season.Winter,
                "PRIMAVERA Y VERANO" => Season.Spring | Season.Summer,
                "OTOÑO E INVIERNO" => Season.Autumn | Season.Winter,
                "TODO EL AÑO" or "ALL YEAR" => Season.AllYear,
                "ENTRETIEMPO" => Season.Transitional,
                _ => Season.Other
            };
        }
        return result;
    }

    internal static bool HasRecognizedComposition(string? materials) => ReadComposition(materials).Complete;

    private static bool IsDominant(string? materials, bool wool)
    {
        if (string.IsNullOrWhiteSpace(materials)) return false;
        if (wool ? IsWool(materials.Trim()) : IsLinen(materials.Trim())) return true;
        var composition = ReadComposition(materials);
        return composition.Complete && (wool ? composition.Wool : composition.Linen) > 50;
    }

    private static bool IsWool(string name) => name.ToUpperInvariant() is "LANA" or "WOOL" or "LANA MERINO" or "MERINO WOOL";
    private static bool IsLinen(string name) => name.Equals("Lino", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Linen", StringComparison.OrdinalIgnoreCase);

    private static (bool Complete, int Linen, int Wool) ReadComposition(string? materials)
    {
        if (string.IsNullOrWhiteSpace(materials) || materials.Length > 512 || !materials.Contains('%')) return default;
        var total = 0;
        var linen = 0;
        var wool = 0;
        foreach (var part in materials.Split([',', ';', '+', '/'], StringSplitOptions.TrimEntries))
        {
            var match = CompositionPart().Match(part);
            if (!match.Success) return default;
            var share = int.Parse(match.Groups[1].ValueSpan, CultureInfo.InvariantCulture);
            var fibre = match.Groups[2].Value;
            total += share;
            if (IsLinen(fibre)) linen += share;
            if (IsWool(fibre)) wool += share;
        }
        return (total == 100, linen, wool);
    }

    [GeneratedRegex(@"\A([1-9][0-9]?|100)\s*%\s*(algod[oó]n|cotton|poli[eé]ster|polyester|lana(?: merino)?|(?:merino )?wool|alpaca|lino|linen|viscosa|viscose|elastano|elastane|nylon|poliamida|polyamide|seda|silk|acr[ií]lico|acrylic)\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 50)]
    private static partial Regex CompositionPart();
}
