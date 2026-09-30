namespace Wardrobe.Domain;

/// <summary>A local outfit draft. Nothing is persisted until the user saves a favorite.</summary>
public sealed class OutfitComposer
{
    public static IReadOnlyList<CategoryGroup> Slots { get; } =
        [CategoryGroup.Tops, CategoryGroup.Bottoms, CategoryGroup.Footwear, CategoryGroup.Outerwear];
    private IReadOnlyCollection<ClothingItem> _wardrobe;
    private readonly Dictionary<CategoryGroup, ClothingItem> _selected = [];
    private readonly HashSet<CategoryGroup> _locked = [];

    public OutfitComposer(IReadOnlyCollection<ClothingItem> wardrobe, string? anchorId)
    {
        _wardrobe = wardrobe;
        var anchor = wardrobe.FirstOrDefault(i => i.Id == anchorId && i.Availability == Availability.Available);
        if (anchor is null || !Slots.Contains(GarmentTaxonomy.GroupFor(anchor.Category))) return;
        var group = GarmentTaxonomy.GroupFor(anchor.Category);
        _selected[group] = anchor; _locked.Add(group);
        foreach (var slot in Slots.Where(g => g != CategoryGroup.Outerwear && g != group)) Change(slot);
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
                GarmentTaxonomy.GroupFor(i.Category) == group);
            if (current is not null) _selected[group] = current;
            else { _selected.Remove(group); _locked.Remove(group); removed++; }
        }
        return removed;
    }

    public IReadOnlyList<ClothingItem> Candidates(CategoryGroup group)
        => RecommendedCandidates(group).Select(candidate => candidate.Item).ToList();

    public IReadOnlyList<OutfitCandidate> RecommendedCandidates(CategoryGroup group)
    {
        ValidateSlot(group);
        var anchors = _selected.Where(pair => pair.Key != group).Select(pair => pair.Value).ToArray();
        return _wardrobe.Where(i => i.Availability == Availability.Available && GarmentTaxonomy.GroupFor(i.Category) == group)
            .Select(item => Rank(item, anchors))
            .OrderByDescending(candidate => candidate.Score)
            .ThenBy(candidate => candidate.HarmonyPriority)
            .ThenBy(candidate => candidate.Item.Id, StringComparer.Ordinal)
            .ToList();
    }

    public void Choose(CategoryGroup group, string? itemId)
    {
        ValidateSlot(group);
        if (IsLocked(group)) throw new InvalidOperationException("Desfija la pieza antes de cambiarla.");
        if (itemId is null) { _selected.Remove(group); return; }
        var item = Candidates(group).FirstOrDefault(i => i.Id == itemId)
            ?? throw new ArgumentException("La prenda no está disponible o no corresponde a esta pieza.");
        _selected[group] = item;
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
        var next = Candidates(group).FirstOrDefault(i => i.Id != Selected(group)?.Id);
        if (next is null) return false;
        Choose(group, next.Id);
        return true;
    }

    public int ChangeUnlocked()
    {
        var count = 0;
        foreach (var group in Slots)
        {
            // Choosing no jacket is intentional; changing the other pieces must not add one.
            if (group == CategoryGroup.Outerwear && Selected(group) is null) continue;
            if (Change(group)) count++;
        }
        return count;
    }

    public CompleteOutfit Build()
    {
        var items = Slots.Select(Selected).OfType<ClothingItem>().ToList();
        var missing = Slots.Where(g => g != CategoryGroup.Outerwear && Selected(g) is null).ToArray();
        return new CompleteOutfit(items, missing);
    }

    private static void ValidateSlot(CategoryGroup group)
    {
        if (!Slots.Contains(group)) throw new ArgumentException("Tipo de pieza no admitido.", nameof(group));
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
