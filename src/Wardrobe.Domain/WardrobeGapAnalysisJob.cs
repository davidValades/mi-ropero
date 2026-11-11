using System.Text.Json;

namespace Wardrobe.Domain;

/// <summary>Owned metadata, incremental pair checks, then at most 6 × 12 × 3 full searches.</summary>
public sealed class WardrobeGapAnalysisJob
{
    private static readonly OutfitSlot[] Roles = [OutfitSlot.Base, OutfitSlot.Bottoms, OutfitSlot.Footwear];
    private readonly ClothingItem[] _owned;
    private readonly OutfitOccasion _occasion;
    private readonly string _hypotheticalId;
    private ClothingItem[] _eligible = [];
    private Group[] _ownedGroups = [], _eligibleGroups = [];
    private readonly Dictionary<string, Candidate> _derived = new(StringComparer.Ordinal);
    private readonly HashSet<string> _review = new(StringComparer.Ordinal);
    private IEnumerator<Candidate>? _derivation;
    private Candidate[] _candidates = [], _selected = [];
    private (Candidate Candidate, ClothingItem Anchor, PaletteIntent Intent)[] _searches = [];
    private int _phase, _candidateIndex, _groupIndex, _searchIndex;
    public bool IsComplete { get; private set; }
    public int SearchesPerformed { get; private set; }
    public int LastStepPairChecks { get; private set; }
    public GapAnalysisResult? Result { get; private set; }

    internal WardrobeGapAnalysisJob(IReadOnlyCollection<ClothingItem> owned, OutfitOccasion occasion)
    {
        // Retired items are outside both the ownership blockers and the eligible evidence pool.
        _owned = owned.Where(i => i.Availability != Availability.Retired).Select(Copy).OrderBy(i => i.Id, StringComparer.Ordinal).ToArray();
        if (_owned.Select(i => i.Id).Distinct(StringComparer.Ordinal).Count() != _owned.Length)
            throw new ArgumentException("Los identificadores de prendas deben ser únicos.", nameof(owned));
        _occasion = occasion;
        _hypotheticalId = "__wardrobe-gap__";
        var ids = _owned.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        while (ids.Contains(_hypotheticalId)) _hypotheticalId += "#";
    }
    public bool Step(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LastStepPairChecks = 0;
        if (IsComplete) return true;
        if (_phase == 0)
        {
            // Pending metadata needs a review route even if no known item can derive a candidate.
            foreach (var item in _owned)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (OutfitSlots.Resolve(item.Category) is not (OutfitSlot.Unknown or OutfitSlot.Swimwear) &&
                    (GarmentColor.For(item) == ColorFamily.Unknown || item.StyleProfile == GarmentStyleProfile.Unknown))
                    _review.Add(item.Id);
            }
            _eligible = _owned.Where(i => i.Availability == Availability.Available && i.Condition != Condition.Damaged &&
                OutfitSlots.Resolve(i.Category) is not (OutfitSlot.Unknown or OutfitSlot.Swimwear) &&
                GarmentColor.For(i) != ColorFamily.Unknown && i.StyleProfile != GarmentStyleProfile.Unknown &&
                OutfitStyleRules.Assess(_occasion, i, [i]).IsCompatible).ToArray();
            _ownedGroups = Groups(_owned); _eligibleGroups = Groups(_eligible);
            _derivation = Derive().GetEnumerator(); _phase = 1;
        }
        if (_phase == 1)
        {
            while (LastStepPairChecks < 64)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!_derivation!.MoveNext())
                {
                    _derivation.Dispose(); _derivation = null;
                    _candidates = _derived.Values.OrderBy(c => c.Slot).ThenBy(c => c.Color).ThenBy(c => c.Style).ToArray();
                    _phase = 2; return false;
                }
                LastStepPairChecks++;
                _derived.TryAdd(_derivation.Current.Key, _derivation.Current);
            }
            return false;
        }
        if (_phase == 2)
        {
            while (_candidateIndex < _candidates.Length && LastStepPairChecks < 64)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var candidate = _candidates[_candidateIndex];
                if (_groupIndex < _ownedGroups.Length) CheckOwned(candidate, _ownedGroups[_groupIndex]);
                else Score(candidate, _eligibleGroups[_groupIndex - _ownedGroups.Length]);
                LastStepPairChecks++; _groupIndex++;
                if (_groupIndex == _ownedGroups.Length + _eligibleGroups.Length) { _groupIndex = 0; _candidateIndex++; }
            }
            if (_candidateIndex == _candidates.Length)
            {
                _selected = _candidates.Where(c => !c.Blocked && c.Coverage > 0 && CanCompleteRoles(c)).OrderByDescending(c => c.Coverage)
                    .ThenBy(c => c.Slot).ThenBy(c => c.Color).ThenBy(c => c.Style).Take(6).ToArray();
                _searches = _selected.SelectMany(c => References(c).SelectMany(anchor => Enum.GetValues<PaletteIntent>()
                    .Select(intent => (c, anchor, intent)))).ToArray();
                _phase = 3;
            }
            return false;
        }
        if (_searchIndex < _searches.Length)
        {
            var (candidate, anchor, intent) = _searches[_searchIndex++];
            SearchesPerformed++;
            var search = OutfitProposalSearch.Find(anchor, _eligible, _occasion, intent, [candidate.Item]);
            if (search.Outfit.IsComplete && search.PaletteAvailable && search.Outfit.Items.Any(i => i.Id == _hypotheticalId) &&
                OutfitStyleRules.Assess(_occasion, anchor, search.Outfit.Items) is { IsCompatible: true, RequiresReview: false })
            {
                var ids = search.Outfit.Items.Where(i => i.Id != _hypotheticalId).Select(i => i.Id).Order(StringComparer.Ordinal).ToArray();
                var signature = JsonSerializer.Serialize(ids);
                candidate.Examples.TryAdd(signature, new(anchor.Id, ids, intent));
            }
            return false;
        }
        Result = new(_selected.Where(c => c.Examples.Count >= 2)
            .OrderByDescending(c => c.Examples.Values.SelectMany(e => e.ItemIds).Distinct(StringComparer.Ordinal).Count())
            .ThenByDescending(c => c.Examples.Count).ThenByDescending(c => c.Examples.Values.Count(e => e.Intent == PaletteIntent.Balanced))
            .ThenBy(c => c.Key, StringComparer.Ordinal)
            .GroupBy(c => (c.Slot, c.Color)).Select(group => group.First()).Take(2)
            .Select(c => new GapIdea(c.Key, c.Slot, c.Color, c.Style, _occasion,
                c.Examples.OrderBy(e => e.Value.Intent).ThenBy(e => e.Key, StringComparer.Ordinal).Take(3).Select(e => e.Value).ToArray())
                { Impact = Impact(c) }).ToArray(),
            _review.Order(StringComparer.Ordinal).ToArray(), SearchesPerformed);
        IsComplete = true; return true;
    }
    private IEnumerable<Candidate> Derive()
    {
        foreach (var group in _eligibleGroups)
        foreach (var color in ContextualPalette.For(group.Color))
        foreach (var slot in Roles.Where(slot => slot != group.Slot))
        {
            var item = ClothingItem.Create(_hypotheticalId, slot switch { OutfitSlot.Base => "Camiseta", OutfitSlot.Bottoms => "Pantalón", _ => "Zapatos" });
            item.PrimaryColor = color.Color; item.SetStyleProfile(group.Style);
            yield return new(slot, color.Color, group.Style, item);
        }
    }
    private void CheckOwned(Candidate candidate, Group owned)
    {
        if (candidate.Slot != owned.Slot || owned.Color != ColorFamily.Unknown && candidate.Color != owned.Color) return;
        var unknownStyle = owned.Style == GarmentStyleProfile.Unknown;
        if (!unknownStyle && !OutfitStyleRules.Assess(_occasion, candidate.Item, [owned.Items[0]]).IsCompatible) return;
        candidate.Blocked = true;
        if (unknownStyle || owned.Color == ColorFamily.Unknown) foreach (var item in owned.Items) _review.Add(item.Id);
    }
    private void Score(Candidate candidate, Group reference)
    {
        if (candidate.Blocked ||
            !OutfitStyleRules.Assess(_occasion, reference.Items[0], [candidate.Item]).IsCompatible) return;
        // Record role presence within the existing incremental group-check budget.
        if (candidate.Slot == reference.Slot || candidate.Slot == OutfitSlot.Base && reference.Slot == OutfitSlot.MidLayer)
            candidate.HasCompatibleOwnedRole = true;
        if (candidate.Slot == reference.Slot) return;
        candidate.CompatibleRoles.Add(reference.Slot);
        if (!ContextualPalette.For(reference.Color).Any(p => p.Color == candidate.Color)) return;
        candidate.Coverage += reference.Items.Length;
        candidate.Admitted.Add(reference);
    }
    private static bool CanCompleteRoles(Candidate candidate) =>
        (candidate.Slot == OutfitSlot.Base || candidate.CompatibleRoles.Contains(OutfitSlot.Base) || candidate.CompatibleRoles.Contains(OutfitSlot.MidLayer)) &&
        (candidate.Slot == OutfitSlot.Bottoms || candidate.CompatibleRoles.Contains(OutfitSlot.Bottoms)) &&
        (candidate.Slot == OutfitSlot.Footwear || candidate.CompatibleRoles.Contains(OutfitSlot.Footwear));
    private GapImpact Impact(Candidate candidate)
    {
        // Examples are unique verified owned-ID sets; count before the presentation Take(3).
        var combinations = candidate.Examples.Count;
        var garments = candidate.Examples.Values.SelectMany(e => e.ItemIds).Distinct(StringComparer.Ordinal).Count();
        return new(combinations, garments, !candidate.HasCompatibleOwnedRole ? GapImpactClassification.Essential :
            combinations >= 3 && garments >= 4 ? GapImpactClassification.Versatile : GapImpactClassification.Dispensable);
    }
    private static ClothingItem[] References(Candidate candidate)
    {
        var groups = candidate.Admitted.GroupBy(g => (g.Slot, g.Color)).OrderBy(g => g.Key.Slot).ThenBy(g => g.Key.Color)
            .Select(g => g.SelectMany(group => group.Items).OrderBy(i => i.Id, StringComparer.Ordinal).ToArray()).ToArray();
        var references = new List<ClothingItem>();
        for (var offset = 0; references.Count < 12 && groups.Any(g => g.Length > offset); offset++)
            foreach (var group in groups) { if (offset < group.Length) references.Add(group[offset]); if (references.Count == 12) break; }
        return references.ToArray();
    }
    private static Group[] Groups(IEnumerable<ClothingItem> items) => items.GroupBy(i => (Slot: OutfitSlots.Resolve(i.Category), Color: GarmentColor.For(i), Style: i.StyleProfile))
        .OrderBy(g => g.Key.Slot).ThenBy(g => g.Key.Color).ThenBy(g => g.Key.Style)
        .Select(g => new Group(g.Key.Slot, g.Key.Color, g.Key.Style, g.OrderBy(i => i.Id, StringComparer.Ordinal).ToArray())).ToArray();
    private static ClothingItem Copy(ClothingItem source)
    {
        var item = ClothingItem.Create(source.Id, source.Category);
        item.PrimaryColor = source.PrimaryColor; item.Colors = source.Colors; item.Season = source.Season;
        item.Materials = source.Materials; item.Model = source.Model; item.Subcategory = source.Subcategory;
        item.SleeveLength = source.SleeveLength; item.Uses = source.Uses; item.Availability = source.Availability;
        item.SetCondition(source.Condition); item.SetStyleProfile(source.StyleProfile);
        return item;
    }
    private sealed record Group(OutfitSlot Slot, ColorFamily Color, GarmentStyleProfile Style, ClothingItem[] Items);
    private sealed class Candidate(OutfitSlot slot, ColorFamily color, GarmentStyleProfile style, ClothingItem item)
    {
        public OutfitSlot Slot { get; } = slot;
        public ColorFamily Color { get; } = color;
        public GarmentStyleProfile Style { get; } = style;
        public ClothingItem Item { get; } = item;
        public string Key { get; } = $"{(int)slot}:{(int)color}:{(int)style}";
        public bool Blocked { get; set; }
        public bool HasCompatibleOwnedRole { get; set; }
        public int Coverage { get; set; }
        public List<Group> Admitted { get; } = [];
        public HashSet<OutfitSlot> CompatibleRoles { get; } = [];
        public Dictionary<string, GapExample> Examples { get; } = new(StringComparer.Ordinal);
    }
}
