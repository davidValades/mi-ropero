namespace Wardrobe.Domain;

/// <summary>Rebuildable, bounded affinity. A generic dislike never blames an individual garment.</summary>
public sealed class OutfitTasteProfile
{
    private const int MinimumIndependentLooks = 3;
    private const double PriorSupport = 3;
    private readonly Dictionary<string, OutfitPreference> _exact = new(StringComparer.Ordinal);
    private readonly Dictionary<(string, string), double> _pairs = [];
    private readonly Dictionary<string, (double Weight, int Support)> _items = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (double Weight, int Support)> _features = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string[]> _featuresById = new(StringComparer.Ordinal);

    public static OutfitTasteProfile Build(IReadOnlyCollection<ClothingItem> garments, IReadOnlyList<OutfitPreference> preferences)
    {
        var result = new OutfitTasteProfile();
        var known = garments.Select(g => g.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var item in garments)
        {
            var features = new List<string>();
            if (GarmentColor.For(item) is var color && color != ColorFamily.Unknown) features.Add("color:" + color);
            if (item.StyleProfile != GarmentStyleProfile.Unknown) features.Add("style:" + item.StyleProfile);
            result._featuresById[item.Id] = features.ToArray();
        }
        foreach (var preference in preferences.GroupBy(p => p.Key, StringComparer.Ordinal).Select(g => g.Last()))
        {
            var ids = preference.ItemIds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            if (ids.Length is < 1 or > 12 || ids.Any(id => !known.Contains(id)) ||
                OutfitPreferenceKey.Create(ids) != preference.Key) continue;
            result._exact[preference.Key] = preference;
            if (preference.Value != OutfitPreferenceValue.Like) continue;
            var weight = preference.IsSuperLike ? 2.0 : 1.0;
            foreach (var id in ids)
            {
                var old = result._items.GetValueOrDefault(id);
                result._items[id] = (old.Weight + weight / ids.Length, old.Support + 1);
            }
            var pairCount = ids.Length * (ids.Length - 1) / 2;
            for (var a = 0; a < ids.Length; a++)
                for (var b = a + 1; b < ids.Length; b++)
                    result._pairs[(ids[a], ids[b])] = result._pairs.GetValueOrDefault((ids[a], ids[b])) + weight / pairCount;
            var features = ids.SelectMany(id => result._featuresById[id]).Distinct(StringComparer.Ordinal).ToArray();
            foreach (var feature in features)
            {
                var old = result._features.GetValueOrDefault(feature);
                result._features[feature] = (old.Weight + weight / features.Length, old.Support + 1);
            }
        }
        return result;
    }

    public int ExactRank(IReadOnlyCollection<string> ids) => ExactRank(OutfitPreferenceKey.Create(ids));
    public int ExactRank(string signature) => _exact.GetValueOrDefault(signature) switch
    {
        { Value: OutfitPreferenceValue.Like, IsSuperLike: true } => -1,
        { Value: OutfitPreferenceValue.Like } => 0,
        { Value: OutfitPreferenceValue.Dislike } => 2,
        _ => 1
    };

    public double GarmentAffinity(string id) => _items.TryGetValue(id, out var evidence) && evidence.Support >= MinimumIndependentLooks
        ? Math.Min(1, evidence.Weight / (evidence.Support + PriorSupport)) : 0;

    public double Affinity(IReadOnlyCollection<string> candidate)
    {
        var ids = candidate.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (ids.Length == 0) return 0;
        var pairs = 0.0; var count = 0;
        for (var a = 0; a < ids.Length; a++)
            for (var b = a + 1; b < ids.Length; b++)
            {
                var weight = _pairs.GetValueOrDefault((ids[a], ids[b]));
                pairs += weight / (weight + PriorSupport); count++;
            }
        var items = ids.Average(GarmentAffinity);
        var features = ids.SelectMany(id => _featuresById.GetValueOrDefault(id) ?? []).Distinct(StringComparer.Ordinal).ToArray();
        var patterns = features.Length == 0 ? 0 : features.Average(feature =>
            _features.TryGetValue(feature, out var evidence) && evidence.Support >= MinimumIndependentLooks
                ? Math.Min(1, evidence.Weight / (evidence.Support + PriorSupport)) : 0);
        return Math.Clamp(.65 * (count == 0 ? 0 : pairs / count) + .25 * items + .10 * patterns, 0, 1);
    }
}
