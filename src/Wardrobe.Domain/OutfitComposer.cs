namespace Wardrobe.Domain;

/// <summary>A local outfit draft. Nothing is persisted until the user saves a favorite.</summary>
public sealed class OutfitComposer
{
    public static IReadOnlyList<CategoryGroup> Slots { get; } =
        [CategoryGroup.Tops, CategoryGroup.Bottoms, CategoryGroup.Footwear, CategoryGroup.Outerwear];
    public IReadOnlyList<CategoryGroup> ActiveSlots { get; }
    public string? AnchorId { get; }
    public string? AnchorCategory { get; }
    private IReadOnlyCollection<ClothingItem> _wardrobe;
    private readonly Dictionary<CategoryGroup, ClothingItem> _selected = [];
    private readonly HashSet<CategoryGroup> _locked = [];
    private string? _referenceId;
    private bool _occasionExplicit;
    private RotationMemory? _rotation;
    private sealed record RotationMemory(string Key, HashSet<string> Shown);
    public OutfitOccasion Occasion { get; private set; } = OutfitOccasion.Daily;
    public ClothingItem? Reference => _selected.Values.FirstOrDefault(i => i.Id == _referenceId)
        ?? _selected.Values.OrderBy(i => i.Id, StringComparer.Ordinal).FirstOrDefault();
    public OutfitStyleAssessment StyleAssessment => Reference is { } anchor
        ? OutfitStyleRules.Assess(Occasion, anchor, _selected.Values.ToArray())
        : new(false, true, 0, "Elige una prenda base.");

    public OutfitComposer(IReadOnlyCollection<ClothingItem> wardrobe, string? anchorId, OutfitOccasion? occasion = null)
    {
        _wardrobe = wardrobe;
        var anchor = wardrobe.FirstOrDefault(i => i.Id == anchorId && i.Availability == Availability.Available);
        ActiveSlots = OutfitEligibility.ActiveSlotsFor(anchor);
        Occasion = occasion ?? OutfitStyleRules.DefaultOccasion(anchor?.StyleProfile ?? GarmentStyleProfile.Unknown);
        if (!Enum.IsDefined(Occasion)) throw new ArgumentOutOfRangeException(nameof(occasion));
        _occasionExplicit = occasion.HasValue;
        if (anchor is null || !ActiveSlots.Contains(GarmentTaxonomy.GroupFor(anchor.Category))) return;
        AnchorId = anchor.Id;
        AnchorCategory = anchor.Category;
        _referenceId = anchor.Id;
        var group = GarmentTaxonomy.GroupFor(anchor.Category);
        _selected[group] = anchor; _locked.Add(group);
        ApplySearch(OutfitProposalSearch.Find(anchor, wardrobe, Occasion, null));
    }

    public ClothingItem? Selected(CategoryGroup group) => _selected.GetValueOrDefault(group);
    public bool IsLocked(CategoryGroup group) => _locked.Contains(group);

    public int RefreshWardrobe(IReadOnlyCollection<ClothingItem> wardrobe)
    {
        _wardrobe = wardrobe;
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

    public void SetOccasion(OutfitOccasion occasion)
    {
        if (!Enum.IsDefined(occasion)) throw new ArgumentOutOfRangeException(nameof(occasion));
        Occasion = occasion; _occasionExplicit = true;
    }

    public IReadOnlyList<ClothingItem> EligibleCandidates(CategoryGroup group)
    {
        ValidateSlot(group);
        return _wardrobe.Where(i => OutfitEligibility.IsEligible(i, group, ActiveSlots))
            .OrderBy(i => i.Id, StringComparer.Ordinal).ToArray();
    }

    public IReadOnlyList<ClothingItem> Candidates(CategoryGroup group)
        => RecommendedCandidates(group).Select(candidate => candidate.Item).ToList();

    public IReadOnlyList<OutfitCandidate> RecommendedCandidates(CategoryGroup group)
    {
        ValidateSlot(group);
        var anchors = _selected.Where(pair => pair.Key != group).Select(pair => pair.Value).ToArray();
        return EligibleCandidates(group)
            .Select(item => new { Candidate = Rank(item, anchors), Assessment = OutfitStyleRules.Assess(Occasion,
                Reference is { } reference && GarmentTaxonomy.GroupFor(reference.Category) != group ? reference : anchors.FirstOrDefault() ?? item,
                [.. anchors, item]) })
            .Where(entry => entry.Assessment.IsCompatible)
            .OrderBy(entry => entry.Assessment.AffinityPenalty)
            .ThenByDescending(entry => entry.Candidate.Score)
            .ThenBy(entry => entry.Candidate.HarmonyPriority)
            .ThenBy(entry => entry.Candidate.Item.Id, StringComparer.Ordinal)
            .Select(entry => entry.Candidate)
            .ToList();
    }

    public void Choose(CategoryGroup group, string? itemId)
    {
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

    public void SetLocked(CategoryGroup group, bool locked)
    {
        ValidateSlot(group);
        if (locked) _locked.Add(group); else _locked.Remove(group);
    }

    public bool Change(CategoryGroup group)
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
    {
        if (Reference is not { } anchor) return 0;
        var before = Build();
        var beforeIds = before.Items.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        var rotation = RotationFor(RotationKey(intent), beforeIds);
        OutfitSearchResult Search() => OutfitProposalSearch.FindVariation(anchor, _wardrobe, Occasion, intent,
            _selected.Where(p => IsLocked(p.Key)).Select(p => p.Value).ToArray(), beforeIds, Selected(CategoryGroup.Outerwear) is not null, rotation.Shown,
            ActiveSlots.Where(slot => !IsLocked(slot) && Selected(slot) is not null).ToArray(),
            ActiveSlots.Where(slot => IsLocked(slot) && Selected(slot) is null).ToArray());
        bool CanApply(OutfitSearchResult result) => OutfitStyleRules.Assess(Occasion, anchor, result.Outfit.Items).IsCompatible &&
            (!intent.HasValue || result.PaletteAvailable) && result.Outfit.MissingGroups.Count <= before.MissingGroups.Count;
        bool IsDifferent(OutfitSearchResult result) => !beforeIds.SetEquals(result.Outfit.Items.Select(item => item.Id));
        var result = Search();
        if ((!CanApply(result) || !IsDifferent(result) || !result.Outfit.Items.Any(item => !rotation.Shown.Contains(item.Id))) &&
            rotation.Shown.Any(id => !beforeIds.Contains(id)))
        {
            // Start a new cycle without counting its predecessor twice. Search excludes
            // the current pieces from freshness, so a click still cannot repeat itself.
            rotation.Shown.Clear();
            result = Search();
        }
        if (!CanApply(result)) return 0;
        var changed = ApplySearch(result);
        if (changed > 0) rotation.Shown.UnionWith(Build().Items.Select(item => item.Id));
        return changed;
    }

    private RotationMemory RotationFor(string key, IEnumerable<string> beforeIds)
    {
        if (_rotation is null || _rotation.Key != key) _rotation = new(key, new(StringComparer.Ordinal));
        _rotation.Shown.UnionWith(beforeIds);
        return _rotation;
    }

    private string RotationKey(PaletteIntent? intent, CategoryGroup? single = null) => System.Text.Json.JsonSerializer.Serialize(new
    {
        Reference = single.HasValue && Reference is { } reference && GarmentTaxonomy.GroupFor(reference.Category) == single.Value
            ? null : Reference?.Id,
        Occasion, Intent = intent, Single = single,
        Fixed = ActiveSlots.Where(slot => single.HasValue ? slot != single.Value : IsLocked(slot))
            .Select(slot => new { Slot = slot, Id = Selected(slot)?.Id }).ToArray()
    });

    /// <summary>Keep the transient cycle across a catalog refresh, but never across a changed draft.</summary>
    public void ContinueRotationFrom(OutfitComposer previous)
    {
        if (AnchorId != previous.AnchorId || Reference?.Id != previous.Reference?.Id || Occasion != previous.Occasion ||
            !Build().Items.Select(item => item.Id).ToHashSet(StringComparer.Ordinal).SetEquals(previous.Build().Items.Select(item => item.Id))) return;
        _rotation = previous._rotation is { } rotation ? new(rotation.Key, new(rotation.Shown, StringComparer.Ordinal)) : null;
    }

    private int ApplySearch(OutfitSearchResult result)
    {
        var changed = 0;
        foreach (var slot in ActiveSlots.Where(slot => !IsLocked(slot)))
        {
            var next = result.Outfit.Items.FirstOrDefault(i => GarmentTaxonomy.GroupFor(i.Category) == slot);
            if (next?.Id == Selected(slot)?.Id) continue;
            if (next is null) _selected.Remove(slot); else _selected[slot] = next;
            changed++;
        }
        return changed;
    }

    public CompleteOutfit Build()
    {
        var items = ActiveSlots.Select(Selected).OfType<ClothingItem>().ToList();
        var missing = ActiveSlots.Where(g => g != CategoryGroup.Outerwear && Selected(g) is null).ToArray();
        return new CompleteOutfit(items, missing);
    }

    private void ValidateSlot(CategoryGroup group)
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
