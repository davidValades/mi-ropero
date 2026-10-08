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

public sealed record CompleteOutfit(IReadOnlyList<ClothingItem> Items, IReadOnlyList<OutfitSlot> MissingGroups)
{
    public bool IsComplete => MissingGroups.Count == 0;
}

public static class CompleteOutfitEngine
{
    public static IReadOnlyList<CompleteOutfit> GetFor(ClothingItem anchor, IReadOnlyCollection<ClothingItem> wardrobe, DateTimeOffset? now = null)
    {
        var instant = now ?? TimeProvider.System.GetUtcNow();
        anchor = anchor.ForAvailabilityEvaluation(instant);
        wardrobe = LaundryPolicy.Project(wardrobe, instant);
        if (anchor.Availability != Availability.Available) return [];
        var results = new List<CompleteOutfit>();
        var signatures = new HashSet<string>();
        var previous = new HashSet<string>(StringComparer.Ordinal);
        for (var variant = 0; variant < 3; variant++)
        {
            var outfit = OutfitProposalSearch.Find(anchor, wardrobe, OutfitStyleRules.DefaultOccasion(anchor.StyleProfile), null,
                previousSelectionIds: previous).Outfit;
            var signature = string.Join("|", outfit.Items.Select(i => i.Id).Order(StringComparer.Ordinal));
            if (!signatures.Add(signature)) break;
            results.Add(outfit);
            previous.UnionWith(outfit.Items.Select(i => i.Id));
        }
        return results;
    }
}

public sealed record SavedOutfit(string Id, string Name, IReadOnlyList<string> ItemIds);
public sealed record WearEntry(string ItemId, DateOnly Date);
public sealed record WearStats(int Count, DateOnly? LastWorn, decimal? CostPerWear);
