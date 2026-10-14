using System.Text;

namespace Wardrobe.Domain.Brands;

public static class BrandCatalog
{
    public static IReadOnlyList<BrandDefinition> Seeds { get; } = Array.AsReadOnly(new[]
    {
        Seed("ed901001-a714-4000-8000-000000000001", "Zara"),
        Seed("ed901001-a714-4000-8000-000000000002", "Massimo Dutti"),
        Seed("ed901001-a714-4000-8000-000000000003", "Scalpers", "Scalpers Co."),
        Seed("ed901001-a714-4000-8000-000000000004", "El Ganso"),
        Seed("ed901001-a714-4000-8000-000000000005", "Nike"),
        Seed("ed901001-a714-4000-8000-000000000006", "Adidas"),
        Seed("ed901001-a714-4000-8000-000000000007", "Dockers"),
        Seed("ed901001-a714-4000-8000-000000000008", "iets frans")
    });

    public static string NormalizeKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var result = new StringBuilder();
        foreach (var rune in value.Normalize(NormalizationForm.FormKC).EnumerateRunes())
            if (Rune.IsLetterOrDigit(rune)) result.Append(Rune.ToLowerInvariant(rune));
        return result.ToString();
    }

    public static BrandDefinition? ResolveExact(string? value, IReadOnlyList<BrandDefinition> brands)
    {
        var key = NormalizeKey(value);
        if (key.Length == 0) return null;
        // An ambiguous imported alias is never an automatic assignment.
        var matches = brands.Where(b => Keys(b).Contains(key, StringComparer.Ordinal)).DistinctBy(b => b.Id).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal static IEnumerable<string> Keys(BrandDefinition brand) =>
        new[] { brand.DisplayName }.Concat(brand.Aliases).Select(NormalizeKey).Where(k => k.Length > 0);

    private static BrandDefinition Seed(string id, string name, params string[] aliases) =>
        new(Guid.Parse(id), name, Array.AsReadOnly(aliases));
}
