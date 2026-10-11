namespace Wardrobe.Domain;

public sealed record UsageCandidate(string Key, IReadOnlyList<string> ItemIds);
public sealed record DataQualityEntry(string GarmentId, IReadOnlyList<string> MissingFields, int Priority);
public sealed record ItemUsageEntry(string ItemId, WearStats Stats);
public sealed record WardrobeUsageSummary(WardrobeVisualSummary Visual, IReadOnlyList<string> UnusedItemIds,
    IReadOnlyList<ItemUsageEntry> MostUsed, IReadOnlyList<ItemUsageEntry> CostPerWearItems);

public static class WardrobeUsageInsights
{
    public static IReadOnlyList<UsageCandidate> RankToday(IEnumerable<UsageCandidate> candidates, IEnumerable<WearEntry> history, DateOnly day)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(history);
        var lastWorn = history.Where(x => x.Date <= day).GroupBy(x => x.ItemId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Max(x => x.Date), StringComparer.Ordinal);
        var signatures = new HashSet<string>(StringComparer.Ordinal);
        return Array.AsReadOnly(candidates.Where(candidate => signatures.Add(Signature(candidate.ItemIds)))
            .Select(candidate => new
            {
                Candidate = candidate,
                LastWorn = candidate.ItemIds.Select(id => lastWorn.TryGetValue(id, out var date) ? (DateOnly?)date : null).Max()
            })
            .OrderBy(x => x.LastWorn).ThenBy(x => x.Candidate.Key, StringComparer.Ordinal)
            .Select(x => x.Candidate).ToArray());
    }

    public static IReadOnlyList<DataQualityEntry> GetDataQualityQueue(IReadOnlyList<ClothingItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var entries = new List<DataQualityEntry>();
        foreach (var item in items.Where(x => x.Availability != Availability.Retired))
        {
            var missing = new List<string>();
            var priority = int.MaxValue;
            void Add(bool absent, string field, int level)
            {
                if (!absent) return;
                missing.Add(field);
                priority = Math.Min(priority, level);
            }
            Add(GarmentColor.For(item) == ColorFamily.Unknown, nameof(ClothingItem.Colors), 0);
            Add(item.StyleProfile == GarmentStyleProfile.Unknown, nameof(ClothingItem.StyleProfile), 0);
            Add(string.IsNullOrWhiteSpace(item.Season), nameof(ClothingItem.Season), 1);
            Add(string.IsNullOrWhiteSpace(item.Uses), nameof(ClothingItem.Uses), 1);
            Add(item.Price is null, nameof(ClothingItem.Price), 2);
            Add(string.IsNullOrWhiteSpace(item.Materials), nameof(ClothingItem.Materials), 3);
            if (missing.Count > 0) entries.Add(new(item.Id, missing.AsReadOnly(), priority));
        }
        return Array.AsReadOnly(entries.OrderBy(x => x.Priority).ThenBy(x => x.GarmentId, StringComparer.Ordinal).ToArray());
    }

    public static WardrobeUsageSummary ComputeUsageSummary(IReadOnlyList<ClothingItem> items, IEnumerable<WearEntry> history)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(history);
        var active = items.Where(x => x.Availability != Availability.Retired).ToArray();
        var byItem = history.ToLookup(x => x.ItemId, StringComparer.Ordinal);
        var usage = active.Select(item => new ItemUsageEntry(item.Id, WearStatistics.Calculate(item.Price, byItem[item.Id]))).ToArray();
        return new(WardrobeVisualStatistics.Compute(active),
            Array.AsReadOnly(usage.Where(x => x.Stats.Count == 0).Select(x => x.ItemId).Order(StringComparer.Ordinal).ToArray()),
            Array.AsReadOnly(usage.Where(x => x.Stats.Count > 0).OrderByDescending(x => x.Stats.Count)
                .ThenBy(x => x.ItemId, StringComparer.Ordinal).ToArray()),
            Array.AsReadOnly(usage.Where(x => x.Stats.CostPerWear is not null).OrderBy(x => x.Stats.CostPerWear)
                .ThenBy(x => x.ItemId, StringComparer.Ordinal).ToArray()));
    }

    private static string Signature(IReadOnlyList<string> ids)
        // Length prefixes distinguish IDs containing separators; sorting never mutates caller lists.
        => string.Concat(ids.Order(StringComparer.Ordinal).Select(id => $"{id.Length}:{id}"));
}
