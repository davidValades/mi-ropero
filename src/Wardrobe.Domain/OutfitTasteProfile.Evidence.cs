namespace Wardrobe.Domain;

public sealed partial class OutfitTasteProfile
{
    private sealed class CoreEvidence
    {
        public Dictionary<string, double> Items { get; } = new(StringComparer.Ordinal);
        public Dictionary<(string, string), double> Pairs { get; } = [];
        public Dictionary<string, double> Features { get; } = new(StringComparer.Ordinal);
    }

    private void Learn(IReadOnlyList<OutfitPreference> preferences, IReadOnlyList<WearLookEntry> wornLooks, DateOnly day)
    {
        var cores = new Dictionary<string, CoreEvidence>(StringComparer.Ordinal);
        foreach (var preference in preferences.GroupBy(p => p.Key, StringComparer.Ordinal).Select(g => g.Last()))
        {
            var ids = preference.ItemIds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            if (!Valid(ids) || OutfitPreferenceKey.Create(ids) != preference.Key) continue;
            _exact[preference.Key] = preference;
            if (preference.Value == OutfitPreferenceValue.Like)
                Add(ids, preference.IsSuperLike ? 2 : 1, _likedPairs);
        }
        var actual = new Dictionary<string, (string[] Ids, HashSet<DateOnly> Dates)>(StringComparer.Ordinal);
        foreach (var look in wornLooks)
        {
            if (look.Id == Guid.Empty || look.Date == DateOnly.MinValue || look.Date > day) continue;
            var ids = look.ItemIds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            if (!Valid(ids) || ids.Length != look.ItemIds.Count || IsRejected(ids)) continue;
            var key = OutfitPreferenceKey.Create(ids);
            if (!actual.TryGetValue(key, out var entry)) actual[key] = entry = (ids, []);
            entry.Dates.Add(look.Date);
            _wornExact.Add(key);
        }
        foreach (var entry in actual.Values)
            // One real date is weak evidence; three dates saturate below a like.
            Add(entry.Ids, Math.Min(.75, .25 * entry.Dates.Count), _wornPairs);

        IndependentLookCount = cores.Count;
        foreach (var core in cores.Values)
        {
            foreach (var (id, weight) in core.Items)
            {
                var previous = _items.GetValueOrDefault(id);
                _items[id] = (previous.Weight + weight, previous.Support + 1);
            }
            foreach (var (pair, weight) in core.Pairs) _pairs[pair] = _pairs.GetValueOrDefault(pair) + weight;
            foreach (var (feature, weight) in core.Features)
            {
                var previous = _features.GetValueOrDefault(feature);
                _features[feature] = (previous.Weight + weight, previous.Support + 1);
            }
        }
        _hasSupportedFeatures = _features.Values.Any(v => v.Support >= MinimumIndependentLooks);

        bool Valid(string[] ids) => ids.Length is >= 1 and <= 12 && ids.All(_attributes.ContainsKey);
        void Add(string[] ids, double weight, HashSet<(string, string)> sourcePairs)
        {
            var coreIds = ids.Where(id => _attributes[id].Slot != OutfitSlot.Outerwear).ToArray();
            // A coat-only entry may retain an exact vote, but has no underlying
            // outfit core from which to infer independent garment preferences.
            if (coreIds.Length == 0) return;
            var key = OutfitPreferenceKey.Create(coreIds);
            if (!cores.TryGetValue(key, out var core)) cores[key] = core = new();
            // Each shared item/pair/pattern receives at most one contribution
            // per core, even across coats, repeated wears and explicit votes.
            foreach (var id in ids) Max(core.Items, id, weight / ids.Length);
            var pairCount = ids.Length * (ids.Length - 1) / 2;
            for (var a = 0; a < ids.Length; a++)
                for (var b = a + 1; b < ids.Length; b++)
                {
                    var pair = (ids[a], ids[b]);
                    Max(core.Pairs, pair, weight / pairCount);
                    sourcePairs.Add(pair);
                }
            var features = FeaturesFor(ids);
            foreach (var feature in features) Max(core.Features, feature, weight / features.Length);
        }
    }

    private static void Max<TKey>(Dictionary<TKey, double> values, TKey key, double weight) where TKey : notnull
        => values[key] = Math.Max(values.GetValueOrDefault(key), weight);
}
