namespace Wardrobe.Domain;
public sealed record WardrobeVisualSummary(int Total, IReadOnlyDictionary<string, int> Categories,
    IReadOnlyDictionary<ColorFamily, int> Colors, IReadOnlyDictionary<string, int> Brands, int UnknownColors);
public static class WardrobeVisualStatistics
{
    public static WardrobeVisualSummary Compute(IReadOnlyList<ClothingItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        items = items.Where(item => item.Availability != Availability.Retired).ToArray();
        var colors = items.Select(GarmentColor.For).ToArray();
        return new(items.Count, items.GroupBy(i => i.Category, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase),
            colors.Where(c => c != ColorFamily.Unknown).GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count()),
            items.GroupBy(i => string.IsNullOrWhiteSpace(i.Brand) ? "Sin marca" : i.Brand.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase), colors.Count(c => c == ColorFamily.Unknown));
    }
}
