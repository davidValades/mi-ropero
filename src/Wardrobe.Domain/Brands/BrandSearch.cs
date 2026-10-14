namespace Wardrobe.Domain.Brands;

public static class BrandSearch
{
    public static IReadOnlyList<BrandDefinition> Find(string query, IReadOnlyList<BrandDefinition> brands,
        IReadOnlyDictionary<Guid, int> usage)
    {
        var key = BrandCatalog.NormalizeKey(query);
        return brands.DistinctBy(b => b.Id).Select(b => (Brand: b, Rank: Rank(b, key)))
            .Where(x => x.Rank < 3).OrderBy(x => x.Rank)
            .ThenByDescending(x => usage.GetValueOrDefault(x.Brand.Id))
            .ThenBy(x => x.Brand.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Brand).Take(6).ToArray();
    }

    public static IReadOnlyList<BrandDefinition> Suggest(string query, IReadOnlyList<BrandDefinition> brands)
    {
        var key = BrandCatalog.NormalizeKey(query);
        if (key.Length < 4 || key.Length > 128 || BrandCatalog.ResolveExact(query, brands) is not null) return [];
        var maximum = key.Length < 8 ? 1 : 2;
        return brands.DistinctBy(b => b.Id)
            .Select(b => (Brand: b, Distance: BrandCatalog.Keys(b).Select(k =>
                Math.Abs(k.Length - key.Length) > maximum ? maximum + 1 : Distance(key, k)).DefaultIfEmpty(maximum + 1).Min()))
            .Where(x => x.Distance <= maximum).OrderBy(x => x.Distance)
            .ThenBy(x => x.Brand.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Brand).Take(3).ToArray();
    }

    private static int Rank(BrandDefinition brand, string query) => BrandCatalog.Keys(brand)
        .Select(key => query.Length == 0 || key == query ? 0 : key.StartsWith(query, StringComparison.Ordinal) ? 1 :
            key.Contains(query, StringComparison.Ordinal) ? 2 : 3).DefaultIfEmpty(3).Min();

    // Optimal-string-alignment distance permits adjacent transposition, e.g. Scaplers.
    private static int Distance(string left, string right)
    {
        var d = new int[left.Length + 1, right.Length + 1];
        for (var i = 0; i <= left.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= right.Length; j++) d[0, j] = j;
        for (var i = 1; i <= left.Length; i++)
            for (var j = 1; j <= right.Length; j++)
            {
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1),
                    d[i - 1, j - 1] + (left[i - 1] == right[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && left[i - 1] == right[j - 2] && left[i - 2] == right[j - 1])
                    d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        return d[left.Length, right.Length];
    }
}
