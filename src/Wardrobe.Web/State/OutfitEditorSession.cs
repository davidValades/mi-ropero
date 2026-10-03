using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;

namespace Wardrobe.Web.State;

public enum OutfitEditMode { Create, Edit, Duplicate }

/// <summary>Independent, unsaved draft. Catalog refresh never silently discards an intended piece.</summary>
public sealed class OutfitEditorSession
{
    private LocalWardrobeState _catalog;
    private string? _baseId;
    private string[] _intendedIds = [];
    private string _baseline = "";
    private bool _blocked;
    private OutfitOccasion? _occasion;
    private bool _occasionExplicit;
    private IReadOnlyCollection<ClothingItem>? _wardrobe;
    private IReadOnlyList<StyledOutfit>? _proposals;
    private string? _proposalKey;
    private IReadOnlyCollection<ClothingItem> Wardrobe => _wardrobe ??= WebCatalogMapper.ToDomain(_catalog.Garments.Values);
    private static readonly CategoryGroup[] BasePriority = [CategoryGroup.Swimwear, CategoryGroup.Tops, CategoryGroup.Bottoms, CategoryGroup.Footwear, CategoryGroup.Outerwear];

    private OutfitEditorSession(LocalWardrobeState catalog) => _catalog = catalog;
    public OutfitEditMode Mode { get; private set; }
    public string Name { get; set; } = "";
    public OutfitComposer? Composer { get; private set; }
    public OutfitSnapshot? Source { get; private set; }
    public IReadOnlyList<string> Issues { get; private set; } = [];
    public bool CanEdit => !_blocked;
    public bool IsDirty => Fingerprint() != _baseline;
    public bool RequiresBaseRepair => Composer is null && !_blocked;
    public CategoryGroup? RequiredRepairGroup { get; private set; }
    public PaletteIntent? ActiveStyle { get; private set; }
    public IReadOnlyList<string> IntendedIds => _intendedIds;
    public OutfitOccasion Occasion => _occasion ?? Composer?.Occasion ?? OutfitOccasion.Daily;
    public OutfitStyleAssessment? StyleAssessment => Composer?.StyleAssessment;
    public IReadOnlyList<StyledOutfit> Proposals
    {
        get
        {
            var fixedItems = Composer?.ActiveSlots.Where(Composer.IsLocked).Select(Composer.Selected).OfType<ClothingItem>().ToArray() ?? [];
            var key = $"{_baseId}:{Occasion}:" + string.Join("|", fixedItems.Select(i => i.Id).Order(StringComparer.Ordinal));
            if (_proposals is not null && key == _proposalKey) return _proposals;
            _proposalKey = key;
            _proposals = Composer?.AnchorId is { } id && Wardrobe.FirstOrDefault(i => i.Id == id) is { } item
                ? StyledOutfitEngine.GetFor(item, Wardrobe, includeSwimwear: true, Occasion, fixedItems) : [];
            return _proposals;
        }
    }

    public void SetOccasion(OutfitOccasion occasion)
    {
        if (!Enum.IsDefined(occasion)) throw new ArgumentOutOfRangeException(nameof(occasion));
        _occasion = occasion; _occasionExplicit = true;
        Composer?.SetOccasion(occasion);
        ActiveStyle = null; _proposals = null;
    }

    public static OutfitEditorSession Create(LocalWardrobeState catalog, string baseId)
    {
        var session = new OutfitEditorSession(catalog) { Mode = OutfitEditMode.Create, _baseId = baseId };
        session.Composer = new OutfitComposer(session.Wardrobe, baseId);
        session._occasion = session.Composer.Occasion;
        if (session.Composer.AnchorId is null) throw new ArgumentException("Elige una prenda disponible que pueda ser base.", nameof(baseId));
        session.RequiredRepairGroup = GarmentTaxonomy.GroupFor(session.Composer.AnchorCategory!);
        session.CaptureSelection();
        session.ApplyStyle(PaletteIntent.Balanced);
        session._baseline = session.Fingerprint();
        return session;
    }

    public static OutfitEditorSession Open(LocalWardrobeState catalog, string outfitId, OutfitEditMode mode)
    {
        if (mode == OutfitEditMode.Create) throw new ArgumentException("Utiliza Create para un nuevo outfit.", nameof(mode));
        var source = catalog.Outfits.GetValueOrDefault(outfitId) is { IsDeleted: false } outfit ? outfit : throw new ArgumentException("El outfit ya no está disponible.", nameof(outfitId));
        var session = new OutfitEditorSession(catalog) { Mode = mode, Source = Clone(source), Name = source.Name + (mode == OutfitEditMode.Duplicate ? " — copia" : ""), _intendedIds = source.ItemIds.ToArray() };
        session._baseId = source.ItemIds.Where(catalog.Garments.ContainsKey)
            .OrderBy(id => Array.IndexOf(BasePriority, GarmentTaxonomy.GroupFor(catalog.Garments[id].Category)) is var rank && rank >= 0 ? rank : int.MaxValue)
            .ThenBy(id => id, StringComparer.Ordinal).FirstOrDefault();
        session.RequiredRepairGroup = session._baseId is { } baseId ? GarmentTaxonomy.GroupFor(catalog.Garments[baseId].Category) : null;
        session.Rebuild();
        session._baseline = session.Fingerprint();
        return session;
    }

    public void Choose(CategoryGroup group, string? garmentId)
    {
        if (!CanEdit || Composer is null) throw new InvalidOperationException("Repara primero la base del outfit.");
        var replacingUnknown = garmentId is not null && Composer.Selected(group) is null
            ? _intendedIds.FirstOrDefault(id => !_catalog.Garments.ContainsKey(id)) : null;
        Composer.Choose(group, garmentId);
        // Remove even an unavailable previous choice in this slot, but retain unresolved references.
        _intendedIds = _intendedIds.Where(id => id != replacingUnknown && (!_catalog.Garments.TryGetValue(id, out var item) || GarmentTaxonomy.GroupFor(item.Category) != group)).ToArray();
        if (garmentId is not null) _intendedIds = [.. _intendedIds, garmentId];
        ActiveStyle = null;
        UpdateIssues();
    }

    public bool ApplyStyle(PaletteIntent intent)
    {
        if (!CanEdit || Composer is null) return false;
        var proposal = Proposals.FirstOrDefault(p => p.Intent == intent);
        if (proposal is null || !proposal.StyleAvailable) return false;
        foreach (var slot in Composer.ActiveSlots.Where(slot => !Composer.IsLocked(slot)))
            Composer.Choose(slot, proposal.Outfit.Items.FirstOrDefault(i => GarmentTaxonomy.GroupFor(i.Category) == slot)?.Id);
        CaptureSelection();
        ActiveStyle = intent;
        UpdateIssues();
        return true;
    }

    public int ChangeUnlocked()
    {
        if (!CanEdit || Composer is null) return 0;
        var count = Composer.ChangeUnlocked(ActiveStyle);
        if (count == 0) return 0;
        foreach (var slot in Composer.ActiveSlots.Where(slot => !Composer.IsLocked(slot)))
        {
            var choice = Composer.Selected(slot)?.Id;
            _intendedIds = _intendedIds.Where(id => !_catalog.Garments.TryGetValue(id, out var item) || GarmentTaxonomy.GroupFor(item.Category) != slot).ToArray();
            if (choice is not null) _intendedIds = [.. _intendedIds, choice];
        }
        UpdateIssues();
        return count;
    }

    public void RepairBase(string garmentId)
    {
        if (!CanEdit || !_catalog.Garments.TryGetValue(garmentId, out var item) || item.IsDeleted || item.Availability != Availability.Available ||
            RequiredRepairGroup is { } group && GarmentTaxonomy.GroupFor(item.Category) != group)
            throw new ArgumentException("Elige una base disponible del mismo tipo.", nameof(garmentId));
        _intendedIds = _intendedIds.Where(id => id != _baseId).Append(garmentId).ToArray();
        _baseId = garmentId;
        if (!_occasionExplicit) _occasion = null;
        RequiredRepairGroup = GarmentTaxonomy.GroupFor(item.Category);
        ActiveStyle = null;
        Rebuild();
    }

    public void Refresh(LocalWardrobeState catalog) { _catalog = catalog; _wardrobe = null; _proposals = null; Rebuild(); }
    public void Reload(LocalWardrobeState catalog)
    {
        if (Source is null) throw new InvalidOperationException("Este borrador todavía no está guardado.");
        var loaded = Open(catalog, Source.Id, OutfitEditMode.Edit);
        _catalog = catalog; Mode = loaded.Mode; Name = loaded.Name; Source = loaded.Source;
        _wardrobe = null; _proposals = null;
        if (!_occasionExplicit) _occasion = loaded.Occasion;
        _baseId = loaded._baseId; _intendedIds = loaded._intendedIds; RequiredRepairGroup = loaded.RequiredRepairGroup;
        ActiveStyle = null; Rebuild(); _baseline = Fingerprint();
    }
    public OutfitEditorSession CaptureForSave()
    {
        var capture = new OutfitEditorSession(_catalog) { Mode = Mode, Name = Name, Source = Source is null ? null : Clone(Source),
            _baseId = _baseId, _intendedIds = _intendedIds.ToArray(), RequiredRepairGroup = RequiredRepairGroup, ActiveStyle = ActiveStyle,
            _occasion = Occasion, _occasionExplicit = _occasionExplicit };
        capture.Rebuild();
        return capture;
    }
    public void MarkSaved(OutfitSnapshot saved, OutfitEditorSession submitted)
    {
        var unchanged = Fingerprint() == submitted.Fingerprint();
        Source = Clone(saved); Mode = OutfitEditMode.Edit;
        if (unchanged) { Name = saved.Name; _intendedIds = saved.ItemIds.ToArray(); }
        // Acknowledge the persisted revision only, never edits made while CAS was pending.
        _baseline = Fingerprint(saved.Name, submitted._baseId, saved.ItemIds);
    }
    public OutfitEditorSession CopyDraft()
    {
        var copy = new OutfitEditorSession(_catalog) { Mode = OutfitEditMode.Duplicate, Name = Name + " — copia", Source = Source is null ? null : Clone(Source),
            _baseId = _baseId, _intendedIds = _intendedIds.ToArray(), RequiredRepairGroup = RequiredRepairGroup, ActiveStyle = ActiveStyle,
            _occasion = Occasion, _occasionExplicit = _occasionExplicit };
        // A recovery copy is still unsaved, even if its first persistence attempt fails.
        copy.Rebuild(); copy._baseline = ""; return copy;
    }

    private void Rebuild()
    {
        Composer = null;
        var known = _intendedIds.Where(_catalog.Garments.ContainsKey).Select(id => _catalog.Garments[id]).ToArray();
        var groups = known.Select(i => GarmentTaxonomy.GroupFor(i.Category)).ToArray();
        _blocked = groups.Any(g => !BasePriority.Contains(g)) || groups.GroupBy(g => g).Any(g => g.Count() > 1) ||
            groups.Contains(CategoryGroup.Swimwear) && groups.Any(g => g is CategoryGroup.Bottoms or CategoryGroup.Outerwear);
        if (!_blocked && _baseId is { } id && _catalog.Garments.TryGetValue(id, out var anchor) && !anchor.IsDeleted && anchor.Availability == Availability.Available)
        {
            Composer = new OutfitComposer(Wardrobe, id, _occasion);
            _occasion ??= Composer.Occasion;
            if (Composer.AnchorId is null) { Composer = null; _blocked = true; }
            else
            {
                foreach (var slot in Composer.ActiveSlots.Where(g => !Composer.IsLocked(g))) Composer.Choose(slot, null);
                foreach (var item in known.Where(i => i.Id != id))
                {
                    var slot = GarmentTaxonomy.GroupFor(item.Category);
                    if (Composer.ActiveSlots.Contains(slot) && Composer.EligibleCandidates(slot).Any(i => i.Id == item.Id)) Composer.Choose(slot, item.Id);
                }
                var missingIds = _intendedIds.Count(id => !_catalog.Garments.ContainsKey(id));
                if (missingIds > Composer.Build().MissingGroups.Count) _blocked = true;
            }
        }
        UpdateIssues();
    }
    private void UpdateIssues()
    {
        var issues = new List<string>();
        if (_blocked) issues.Add("Este conjunto contiene piezas que no pueden editarse sin perder información. Crea un outfit nuevo.");
        else if (Composer is null) issues.Add("La prenda base ya no está disponible. Elige otra base para continuar.");
        foreach (var id in _intendedIds.Where(id => !_catalog.Garments.TryGetValue(id, out var item) || item.IsDeleted || item.Availability != Availability.Available))
            issues.Add($"La prenda {id} no está disponible; reemplázala antes de guardar.");
        Issues = issues;
    }
    private void CaptureSelection() => _intendedIds = Composer!.Build().Items.Select(i => i.Id).ToArray();
    private string Fingerprint() => Fingerprint(Name, _baseId, _intendedIds);
    private static string Fingerprint(string name, string? baseId, IReadOnlyList<string> ids) => System.Text.Json.JsonSerializer.Serialize(new { Name = name, Base = baseId, Ids = ids.Order(StringComparer.Ordinal).ToArray() });
    private static OutfitSnapshot Clone(OutfitSnapshot source) => source with { ItemIds = source.ItemIds.ToArray() };
}
