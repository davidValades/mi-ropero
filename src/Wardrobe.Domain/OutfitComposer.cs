namespace Wardrobe.Domain;

/// <summary>A local outfit draft. Nothing is persisted until the user saves a favorite.</summary>
public sealed partial class OutfitComposer
{
    public static IReadOnlyList<OutfitSlot> Slots { get; } =
        [OutfitSlot.Base, OutfitSlot.MidLayer, OutfitSlot.Bottoms, OutfitSlot.Footwear, OutfitSlot.Outerwear];
    public IReadOnlyList<OutfitSlot> ActiveSlots { get; }
    public string? AnchorId { get; }
    public string? AnchorCategory { get; }
    private IReadOnlyCollection<ClothingItem> _wardrobe;
    private Dictionary<string, ClothingItem> _wardrobeById;
    private IReadOnlyCollection<ClothingItem> _sourceWardrobe;
    private readonly TimeProvider _clock;
    private readonly Dictionary<OutfitSlot, ClothingItem> _selected = [];
    private readonly HashSet<OutfitSlot> _locked = [];
    private string? _referenceId;
    private bool _occasionExplicit;
    private RotationMemory? _rotation;
    private sealed record RotationMemory(string Key, HashSet<string> Shown);
    public OutfitOccasion Occasion { get; private set; } = OutfitOccasion.Daily;
    public ClothingItem? Reference => _selected.Values.FirstOrDefault(i => i.Id == _referenceId)
        ?? (AnchorCategory is { } category ? Selected(OutfitSlots.Resolve(category)) : null)
        ?? _selected.Values.OrderBy(i => i.Id, StringComparer.Ordinal).FirstOrDefault();
    public OutfitStyleAssessment StyleAssessment => Reference is { } anchor
        ? OutfitStyleRules.Assess(Occasion, anchor, _selected.Values.ToArray())
        : new(false, true, 0, "Elige una prenda base.");

    public OutfitComposer(IReadOnlyCollection<ClothingItem> wardrobe, string? anchorId, OutfitOccasion? occasion, TimeProvider? clock)
        : this(wardrobe, anchorId, occasion, clock, null) { }

    public OutfitComposer(IReadOnlyCollection<ClothingItem> wardrobe, string? anchorId, OutfitOccasion? occasion = null, TimeProvider? clock = null,
        RecommendationContext? recommendationContext = null, bool populateRecommendations = true)
    {
        _clock = clock ?? TimeProvider.System;
        _recommendationContext = recommendationContext;
        _sourceWardrobe = wardrobe;
        wardrobe = LaundryPolicy.Project(wardrobe, _clock.GetUtcNow());
        _wardrobe = wardrobe;
        _wardrobeById = IndexWardrobe(wardrobe);
        var anchor = wardrobe.FirstOrDefault(i => i.Id == anchorId && i.Availability == Availability.Available);
        ActiveSlots = OutfitEligibility.ActiveSlotsFor(anchor);
        Occasion = occasion ?? OutfitStyleRules.DefaultOccasion(anchor?.StyleProfile ?? GarmentStyleProfile.Unknown);
        if (!Enum.IsDefined(Occasion)) throw new ArgumentOutOfRangeException(nameof(occasion));
        _occasionExplicit = occasion.HasValue;
        if (anchor is null || !ActiveSlots.Contains(OutfitSlots.Resolve(anchor.Category))) return;
        AnchorId = anchor.Id;
        AnchorCategory = anchor.Category;
        _referenceId = anchor.Id;
        var group = OutfitSlots.Resolve(anchor.Category);
        _selected[group] = anchor; _locked.Add(group);
        if (!populateRecommendations) return;
        var initial = RecommendationSearch.Find(new(anchor, wardrobe, new(Occasion, null, anchor.Id), CurrentRecommendationContext,
            [anchor.Id], [], new HashSet<string>(), false, false));
        if ((initial.Candidates.FirstOrDefault() ?? initial.PartialOutfit) is { } proposal) ApplySearch(proposal);
    }

    public ClothingItem? Selected(OutfitSlot group) => _selected.GetValueOrDefault(group);
    public bool IsLocked(OutfitSlot group) => _locked.Contains(group);

    public int RefreshWardrobe(IReadOnlyCollection<ClothingItem> wardrobe)
    {
        _recommendationRevision++;
        _sourceWardrobe = wardrobe;
        wardrobe = LaundryPolicy.Project(wardrobe, _clock.GetUtcNow());
        _wardrobe = wardrobe;
        _wardrobeById = IndexWardrobe(wardrobe);
        var removed = 0;
        foreach (var group in _selected.Keys.ToArray())
        {
            var current = wardrobe.FirstOrDefault(i => i.Id == _selected[group].Id && i.Availability == Availability.Available &&
                OutfitEligibility.IsEligible(i, group, ActiveSlots));
            if (current is not null) _selected[group] = current;
            else { _selected.Remove(group); _locked.Remove(group); removed++; }
        }
        UpdateReference();
        return removed;
    }

    private void RefreshAvailability()
    {
        var now = _clock.GetUtcNow();
        foreach (var item in _sourceWardrobe)
        {
            if (_wardrobeById.TryGetValue(item.Id, out var projected) && projected.Availability ==
                LaundryPolicy.EffectiveAvailability(item.Availability, item.Laundry, now)) continue;
            RefreshWardrobe(_sourceWardrobe);
            break;
        }
    }

    private static Dictionary<string, ClothingItem> IndexWardrobe(IReadOnlyCollection<ClothingItem> wardrobe)
    {
        var index = new Dictionary<string, ClothingItem>(wardrobe.Count, StringComparer.Ordinal);
        // Retain the first-match semantics of the availability projection.
        foreach (var item in wardrobe) index.TryAdd(item.Id, item);
        return index;
    }

    public void SetOccasion(OutfitOccasion occasion)
    {
        if (!Enum.IsDefined(occasion)) throw new ArgumentOutOfRangeException(nameof(occasion));
        Occasion = occasion; _occasionExplicit = true;
        _recommendationRevision++;
    }

    public IReadOnlyList<ClothingItem> EligibleCandidates(OutfitSlot group)
    {
        RefreshAvailability();
        ValidateSlot(group);
        return _wardrobe.Where(i => OutfitEligibility.IsEligible(i, group, ActiveSlots))
            .OrderBy(i => i.Id, StringComparer.Ordinal).ToArray();
    }

    public IReadOnlyList<ClothingItem> Candidates(OutfitSlot group)
        => RecommendedCandidates(group).Select(candidate => candidate.Item).ToList();

    public IReadOnlyList<OutfitCandidate> RecommendedCandidates(OutfitSlot group)
    {
        RefreshAvailability();
        ValidateSlot(group);
        var anchors = _selected.Where(pair => pair.Key != group).Select(pair => pair.Value).ToArray();
        var context = CurrentRecommendationContext;
        var taste = OutfitTasteProfile.Build(context.LearningWardrobe ?? _wardrobe, context.Preferences, context.WornLooks, context.Day);
        return EligibleCandidates(group)
            .Select(item => new { Candidate = Rank(item, anchors), Quality = OutfitQualityEvaluator.Evaluate([.. anchors, item], new(Occasion, null,
                Reference?.Id)), Assessment = OutfitStyleRules.Assess(Occasion,
                Reference is { } reference && OutfitSlots.Resolve(reference.Category) != group ? reference : anchors.FirstOrDefault() ?? item,
                [.. anchors, item]) })
            .Where(entry => entry.Assessment.IsCompatible && entry.Quality.Tier != RecommendationTier.Incompatible)
            .OrderBy(entry => entry.Quality.Tier)
            .ThenBy(entry => entry.Assessment.AffinityPenalty)
            .ThenBy(entry => taste.ExactRank(anchors.Select(i => i.Id).Append(entry.Candidate.Item.Id).ToArray()))
            .ThenByDescending(entry => taste.Affinity(anchors.Select(i => i.Id).Append(entry.Candidate.Item.Id).ToArray()))
            .ThenByDescending(entry => entry.Candidate.Score)
            .ThenBy(entry => entry.Candidate.HarmonyPriority)
            .ThenBy(entry => entry.Candidate.Item.Id, StringComparer.Ordinal)
            .Select(entry => entry.Candidate)
            .ToList();
    }

    public void Choose(OutfitSlot group, string? itemId)
    {
        _recommendationRevision++;
        _recommendationRotation = null;
        _recommendationCache = null;
        ValidateSlot(group);
        if (IsLocked(group)) throw new InvalidOperationException("Desfija la pieza antes de cambiarla.");
        if (itemId is null) { if (_selected.Remove(group)) _rotation = null; UpdateReference(); return; }
        var item = EligibleCandidates(group).FirstOrDefault(i => i.Id == itemId)
            ?? throw new ArgumentException("La prenda no está disponible o no corresponde a esta pieza.");
        if (Selected(group)?.Id != item.Id) _rotation = null;
        _selected[group] = item;
        UpdateReference();
    }

    private void UpdateReference()
    {
        var reference = Reference;
        if (reference?.Id == _referenceId) return;
        _referenceId = reference?.Id;
        if (!_occasionExplicit) Occasion = OutfitStyleRules.DefaultOccasion(reference?.StyleProfile ?? GarmentStyleProfile.Unknown);
    }

    public void SetLocked(OutfitSlot group, bool locked)
    {
        _recommendationRevision++;
        ValidateSlot(group);
        if (locked) _locked.Add(group); else _locked.Remove(group);
    }

    public bool Change(OutfitSlot group)
    {
        ValidateSlot(group);
        if (IsLocked(group)) return false;
        var before = Build().Items.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var rotation = RotationFor(RotationKey(null, group), before);
        var alternatives = Candidates(group).Where(i => i.Id != Selected(group)?.Id).ToArray();
        var next = alternatives.FirstOrDefault(i => !rotation.Shown.Contains(i.Id));
        if (next is null)
        {
            rotation.Shown.Clear();
            next = alternatives.FirstOrDefault();
        }
        if (next is null) return false;
        Choose(group, next.Id);
        rotation.Shown.Add(next.Id); _rotation = rotation;
        return true;
    }

    public int ChangeUnlocked(PaletteIntent? intent = null)
        => ChangeRecommendationsAsync(intent, default, false).GetAwaiter().GetResult();

    private RotationMemory RotationFor(string key, IEnumerable<string> beforeIds)
    {
        if (_rotation is null || _rotation.Key != key) _rotation = new(key, new(StringComparer.Ordinal));
        _rotation.Shown.UnionWith(beforeIds);
        return _rotation;
    }

    private string RotationKey(PaletteIntent? intent, OutfitSlot? single = null) => System.Text.Json.JsonSerializer.Serialize(new
    {
        Reference = Reference is { } reference
            ? single.HasValue && OutfitSlots.Resolve(reference.Category) == single.Value ? null
                : IsLocked(OutfitSlots.Resolve(reference.Category)) ? reference.Id
                : $"{OutfitSlots.Resolve(reference.Category)}:{GarmentColor.For(reference)}:{reference.StyleProfile}"
            : null,
        Occasion, Intent = intent, Single = single,
        Fixed = ActiveSlots.Where(slot => single.HasValue ? slot != single.Value : IsLocked(slot))
            .Select(slot => new { Slot = slot, Id = Selected(slot)?.Id }).ToArray()
    });

    /// <summary>Keep the transient cycle across a catalog refresh, but never across a changed draft.</summary>
    public void ContinueRotationFrom(OutfitComposer previous)
    {
        if (!ActiveSlots.SequenceEqual(previous.ActiveSlots) || Reference?.Id != previous.Reference?.Id || Occasion != previous.Occasion ||
            !Build().Items.Select(item => item.Id).ToHashSet(StringComparer.Ordinal).SetEquals(previous.Build().Items.Select(item => item.Id))) return;
        _rotation = previous._rotation is { } rotation ? new(rotation.Key, new(rotation.Shown, StringComparer.Ordinal)) : null;
        _recommendationRotation = previous._recommendationRotation is { } recommendations
            ? new(recommendations.Key, new(recommendations.Signatures, StringComparer.Ordinal)) : null;
        _recommendationCache = previous._recommendationCache;
    }

    private int ApplySearch(OutfitSearchResult result)
    {
        var changed = 0;
        foreach (var slot in ActiveSlots.Where(slot => !IsLocked(slot)))
        {
            var next = result.Outfit.Items.FirstOrDefault(i => OutfitSlots.Resolve(i.Category) == slot);
            if (next?.Id == Selected(slot)?.Id) continue;
            if (next is null) _selected.Remove(slot); else _selected[slot] = next;
            changed++;
        }
        UpdateReference();
        return changed;
    }

    public CompleteOutfit Build()
    {
        var items = ActiveSlots.Select(Selected).OfType<ClothingItem>().ToList();
        var missing = OutfitSlots.Missing(ActiveSlots, items);
        return new CompleteOutfit(items, missing);
    }

    private void ValidateSlot(OutfitSlot group)
    {
        if (!ActiveSlots.Contains(group)) throw new ArgumentException("Tipo de pieza no admitido.", nameof(group));
    }

    private static OutfitCandidate Rank(ClothingItem candidate, IReadOnlyCollection<ClothingItem> anchors)
    {
        if (anchors.Count == 0)
            return new(candidate, 0, OutfitHarmony.Unrated, "Elige otra prenda para ordenar por armonía cromática.");

        var pairings = anchors.Select(anchor => ColorHarmony.Assess(GarmentColor.For(anchor), GarmentColor.For(candidate))).ToArray();
        var leading = pairings.OrderByDescending(pairing => pairing.Score)
            .ThenBy(pairing => OutfitCandidate.PriorityFor(pairing.Harmony))
            .First();
        return new(candidate, pairings.Sum(pairing => pairing.Score), leading.Harmony, leading.Reason);
    }
}
