using System.Globalization;

namespace Wardrobe.Domain;

public enum Availability { Available, Laundry, Repair, Retired }
public enum SleeveLength { Unknown, Short, Long, Sleeveless }

public sealed record CatalogFilter(string? Query = null, string? Category = null, Condition? Condition = null,
    ColorFamily? Color = null, string? Season = null, string? Occasion = null,
    SleeveLength? Sleeve = null, Availability? Availability = null)
{
    public bool Matches(ClothingItem item) =>
        Contains($"{item.Id} {item.Category} {item.Brand} {item.Model} {item.Colors} {item.Uses}", Query) &&
        (string.IsNullOrWhiteSpace(Category) || string.Equals(item.Category, Category, StringComparison.OrdinalIgnoreCase)) &&
        (Condition is null || item.Condition == Condition) &&
        (Color is null || GarmentColor.For(item) == Color) &&
        Contains(item.Season, Season) && Contains(item.Uses, Occasion) &&
        (Sleeve is null || item.SleeveLength == Sleeve) &&
        (Availability is null || item.Availability == Availability);

    private static bool Contains(string? text, string? query) => string.IsNullOrWhiteSpace(query) ||
        CultureInfo.InvariantCulture.CompareInfo.IndexOf(text ?? "", query.Trim(),
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
}

public sealed record CompleteOutfit(IReadOnlyList<ClothingItem> Items, IReadOnlyList<CategoryGroup> MissingGroups)
{
    public bool IsComplete => MissingGroups.Count == 0;
}

public static class CompleteOutfitEngine
{
    private static readonly CategoryGroup[] Required = [CategoryGroup.Tops, CategoryGroup.Bottoms, CategoryGroup.Footwear];

    public static IReadOnlyList<CompleteOutfit> GetFor(ClothingItem anchor, IReadOnlyCollection<ClothingItem> wardrobe)
    {
        if (anchor.Availability != Availability.Available) return [];
        var anchorGroup = GarmentTaxonomy.GroupFor(anchor.Category);
        var slots = Required.Append(CategoryGroup.Outerwear).Where(g => g != anchorGroup).ToArray();
        var candidates = wardrobe.Where(i => i.Id != anchor.Id && i.Availability == Availability.Available).ToArray();
        var results = new List<CompleteOutfit>();
        var signatures = new HashSet<string>();
        for (var variant = 0; variant < 3; variant++)
        {
            var selected = new List<ClothingItem> { anchor };
            var varied = false;
            foreach (var slot in slots)
            {
                var ranked = candidates.Where(i => GarmentTaxonomy.GroupFor(i.Category) == slot)
                    .OrderByDescending(i => selected.Sum(s => ColorHarmony.Score(
                        GarmentColor.For(s), GarmentColor.For(i))))
                    .ThenBy(i => i.Id, StringComparer.Ordinal).ToArray();
                if (ranked.Length == 0) continue;
                var index = !varied && ranked.Length > 1 ? variant % ranked.Length : 0;
                if (ranked.Length > 1) varied = true;
                selected.Add(ranked[index]);
            }
            selected = selected.OrderBy(i => GarmentTaxonomy.GroupFor(i.Category)).ToList();
            var signature = string.Join("|", selected.Select(i => i.Id));
            if (signatures.Add(signature)) results.Add(new CompleteOutfit(selected,
                Required.Where(g => !selected.Any(i => GarmentTaxonomy.GroupFor(i.Category) == g)).ToArray()));
        }
        return results;
    }
}

public sealed record SavedOutfit(string Id, string Name, IReadOnlyList<string> ItemIds);
public sealed record WearEntry(string ItemId, DateOnly Date);
public sealed record WearStats(int Count, DateOnly? LastWorn, decimal? CostPerWear);
