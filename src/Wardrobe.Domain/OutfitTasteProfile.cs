namespace Wardrobe.Domain;

/// <summary>Rebuildable, bounded affinity. A generic dislike never blames an individual garment.</summary>
public sealed partial class OutfitTasteProfile
{
    public int IndependentLookCount { get; private set; }
    public bool IsFamiliar(IReadOnlyCollection<string> candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (candidate.Count == 0) return false;
        var key = OutfitPreferenceKey.Create(candidate);
        return _exact.GetValueOrDefault(key)?.Value == OutfitPreferenceValue.Like || _wornExact.Contains(key);
    }
    private const int MinimumIndependentLooks = 3;
    private const double PriorSupport = 3;
    private readonly Dictionary<string, OutfitPreference> _exact = new(StringComparer.Ordinal);
    private readonly Dictionary<(string, string), double> _pairs = [];
    private readonly Dictionary<string, (double Weight, int Support)> _items = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (double Weight, int Support)> _features = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string[]> _featuresById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TasteAttributes> _attributes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _wornExact = new(StringComparer.Ordinal);
    private readonly HashSet<(string, string)> _likedPairs = [];
    private readonly HashSet<(string, string)> _wornPairs = [];
    private bool _hasSupportedFeatures;

    public static OutfitTasteProfile Build(IReadOnlyCollection<ClothingItem> garments, IReadOnlyList<OutfitPreference> preferences)
        => Build(garments, preferences, [], DateOnly.MaxValue);

    public static OutfitTasteProfile Build(IReadOnlyCollection<ClothingItem> garments, IReadOnlyList<OutfitPreference> preferences,
        IReadOnlyList<WearLookEntry> wornLooks, DateOnly day)
    {
        ArgumentNullException.ThrowIfNull(garments);
        ArgumentNullException.ThrowIfNull(preferences);
        ArgumentNullException.ThrowIfNull(wornLooks);
        var result = new OutfitTasteProfile();
        foreach (var item in garments)
        {
            var color = GarmentColor.For(item);
            var features = new List<string>();
            if (color != ColorFamily.Unknown) features.Add("color:" + color);
            if (item.StyleProfile != GarmentStyleProfile.Unknown) features.Add("style:" + item.StyleProfile);
            result._featuresById[item.Id] = features.ToArray();
            result._attributes[item.Id] = new(OutfitSlots.Resolve(item.Category), color, item.StyleProfile,
                item.StyleAttributes.Fit, item.StyleAttributes.Pattern, item.StyleAttributes.PatternPresence);
        }
        result.Learn(preferences, wornLooks, day);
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
        ArgumentNullException.ThrowIfNull(candidate);
        if (IndependentLookCount == 0) return 0;
        var ids = candidate.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (ids.Length == 0 || IsRejected(ids)) return 0;
        var pairs = 0.0; var count = 0;
        for (var a = 0; a < ids.Length; a++)
            for (var b = a + 1; b < ids.Length; b++)
            {
                var weight = _pairs.GetValueOrDefault((ids[a], ids[b]));
                pairs += weight / (weight + PriorSupport); count++;
            }
        var items = ids.Average(GarmentAffinity);
        var features = _hasSupportedFeatures ? FeaturesFor(ids) : [];
        var patterns = features.Length == 0 ? 0 : features.Average(feature =>
            _features.TryGetValue(feature, out var evidence) && evidence.Support >= MinimumIndependentLooks
                ? Math.Min(1, evidence.Weight / (evidence.Support + PriorSupport)) : 0);
        return Math.Clamp(.65 * (count == 0 ? 0 : pairs / count) + .25 * items + .10 * patterns, 0, 1);
    }

    public string? Explain(IReadOnlyCollection<string> candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (_exact.Count == 0 && _wornExact.Count == 0) return null;
        var ids = candidate.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (ids.Length == 0 || IsRejected(ids)) return null;
        var key = OutfitPreferenceKey.Create(ids);
        if (_exact.GetValueOrDefault(key) is { Value: OutfitPreferenceValue.Like } vote)
            return vote.IsSuperLike ? "Lo marcaste con superlike." : "Te ha gustado este conjunto.";
        if (_wornExact.Contains(key)) return "Ya has utilizado este conjunto.";
        for (var a = 0; a < ids.Length; a++)
            for (var b = a + 1; b < ids.Length; b++)
                if (_likedPairs.Contains((ids[a], ids[b]))) return "Incluye prendas que te gustan juntas.";
        for (var a = 0; a < ids.Length; a++)
            for (var b = a + 1; b < ids.Length; b++)
                if (_wornPairs.Contains((ids[a], ids[b]))) return "Incluye prendas que ya has usado juntas.";
        return _hasSupportedFeatures && Affinity(ids) > 0 ? "Se parece a combinaciones que sueles elegir." : null;
    }

    private bool IsRejected(string[] ids) => _exact.GetValueOrDefault(OutfitPreferenceKey.Create(ids))?.Value == OutfitPreferenceValue.Dislike;
}
