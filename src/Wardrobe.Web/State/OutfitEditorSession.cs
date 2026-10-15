using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;

namespace Wardrobe.Web.State;

public enum OutfitEditMode { Create, Edit, Duplicate }

/// <summary>Independent, unsaved draft. Catalog refresh never silently discards an intended piece.</summary>
public sealed class OutfitEditorSession
{
    private LocalWardrobeState _catalog;
    private readonly TimeProvider _clock;
    private string? _baseId;
    private bool _fixedBase = true;
    private readonly HashSet<OutfitSlot> _userLocks = [];
    private string[] _intendedIds = [];
    private string _baseline = "";
    private bool _blocked;
    private OutfitOccasion? _occasion;
    private bool _occasionExplicit;
    private bool _feedbackModeChosen;
    private bool _feedbackInitialContext;
    private IReadOnlyCollection<ClothingItem>? _wardrobe;
    private IReadOnlyList<StyledOutfit>? _proposals;
    private string? _proposalKey;
    private readonly HashSet<OutfitSlot> _changeSlots = [];
    private VariationUndo? _variationUndo;
    private sealed record VariationUndo(string[] BeforeIds, string[] AfterIds, IReadOnlyDictionary<OutfitSlot, string> BeforePieces, PaletteIntent? Style);
    private IReadOnlyCollection<ClothingItem> Wardrobe => _wardrobe ??= WebCatalogMapper.ToDomain(_catalog.Garments.Values, _catalog.Brands);
    private static readonly OutfitSlot[] BasePriority = [OutfitSlot.Swimwear, OutfitSlot.Base, OutfitSlot.MidLayer, OutfitSlot.Bottoms, OutfitSlot.Footwear, OutfitSlot.Outerwear];

    private OutfitEditorSession(LocalWardrobeState catalog, TimeProvider? clock = null) { _catalog = catalog; _clock = clock ?? TimeProvider.System; }
    private bool IsAvailable(GarmentSnapshot item) => LaundryPolicy.EffectiveAvailability(item.Availability, item.Laundry, _clock.GetUtcNow()) == Availability.Available;
    public OutfitEditMode Mode { get; private set; }
    public string Name { get; set; } = "";
    public OutfitComposer? Composer { get; private set; }
    public OutfitSnapshot? Source { get; private set; }
    public IReadOnlyList<string> Issues { get; private set; } = [];
    public bool CanEdit => !_blocked;
    public bool AllowsPieceLocks => !_fixedBase;
    public bool IsDirty => Fingerprint() != _baseline;
    // Consuming an unnamed draft does not save it or change a saved outfit's baseline.
    public void AcknowledgeWornDraft(IReadOnlyList<string> wornIds)
    {
        if (Mode != OutfitEditMode.Edit && string.IsNullOrWhiteSpace(Name) &&
            _intendedIds.Order(StringComparer.Ordinal).SequenceEqual(wornIds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)))
            _baseline = Fingerprint();
    }
    public bool RequiresBaseRepair => Composer is null && !_blocked;
    public OutfitSlot? RequiredRepairGroup { get; private set; }
    public PaletteIntent? ActiveStyle { get; private set; }
    // Preparing a variation is not an edit and is never persisted with the outfit.
    public PaletteIntent VariationStyle { get; private set; } = PaletteIntent.Balanced;
    public IReadOnlyCollection<OutfitSlot> ChangeSlots => _changeSlots.Where(CanSelectChange).Order().ToArray();
    public IReadOnlyCollection<OutfitSlot> LastChangedSlots { get; private set; } = [];
    public int VariationRevision { get; private set; }
    public bool CanUndoVariation => CanEdit && Composer is not null && _variationUndo is { } undo &&
        _intendedIds.Order().SequenceEqual(undo.AfterIds.Order()) &&
        undo.BeforePieces.All(pair => Composer.ActiveSlots.Contains(pair.Key) &&
            _catalog.Garments.TryGetValue(pair.Value, out var item) && !item.IsDeleted &&
            OutfitSlots.Resolve(item.Category) == pair.Key && Composer.EligibleCandidates(pair.Key).Any(candidate => candidate.Id == pair.Value));
    public IReadOnlyList<string> IntendedIds => _intendedIds;
    public OutfitOccasion Occasion => _occasion ?? Composer?.Occasion ?? OutfitOccasion.Daily;
    public OutfitOccasion? FeedbackOccasion => _occasionExplicit || _feedbackInitialContext || Source is null ? Occasion : null;
    public PaletteIntent? FeedbackMode => _feedbackModeChosen || _feedbackInitialContext || Source is null ? VariationStyle : null;
    public OutfitStyleAssessment? StyleAssessment => Composer?.StyleAssessment;
    public IReadOnlyList<StyledOutfit> Proposals
    {
        get
        {
            var fixedItems = Composer?.ActiveSlots.Where(Composer.IsLocked).Select(Composer.Selected).OfType<ClothingItem>().ToArray() ?? [];
            var availability = string.Join("|", Wardrobe.OrderBy(i => i.Id, StringComparer.Ordinal).Select(i =>
                $"{i.Id}:{LaundryPolicy.EffectiveAvailability(i.Availability, i.Laundry, _clock.GetUtcNow())}"));
            var key = $"{Composer?.Reference?.Id}:{Occasion}:{availability}:" + string.Join("|", fixedItems.Select(i => i.Id).Order(StringComparer.Ordinal));
            if (_proposals is not null && key == _proposalKey) return _proposals;
            _proposalKey = key;
            _proposals = Composer?.Reference is { } item
                ? StyledOutfitEngine.GetFor(item, Wardrobe, includeSwimwear: true, Occasion, fixedItems, now: _clock.GetUtcNow()) : [];
            return _proposals;
        }
    }

    public void SetOccasion(OutfitOccasion occasion)
    {
        if (!Enum.IsDefined(occasion)) throw new ArgumentOutOfRangeException(nameof(occasion));
        _occasion = occasion; _occasionExplicit = true;
        Composer?.SetOccasion(occasion);
        ActiveStyle = null; _proposals = null;
        ClearVariationUndo();
    }

    public bool CanSelectChange(OutfitSlot group) => CanEdit && Issues.Count == 0 && Composer is { } composer &&
        composer.ActiveSlots.Contains(group) && !composer.IsLocked(group) && composer.Selected(group) is not null;

    public void SetChangeSelected(OutfitSlot group, bool selected)
    {
        if (selected && CanSelectChange(group)) _changeSlots.Add(group);
        else _changeSlots.Remove(group);
    }

    public void SetPieceLocked(OutfitSlot group, bool locked)
    {
        if (!AllowsPieceLocks || !CanEdit || Composer is null || !Composer.ActiveSlots.Contains(group) || Composer.Selected(group) is null)
            throw new InvalidOperationException("Esta pieza no admite un bloqueo voluntario.");
        if (locked) { _userLocks.Add(group); _changeSlots.Remove(group); }
        else _userLocks.Remove(group);
        Composer.SetLocked(group, locked);
        _proposals = null;
        ClearVariationUndo();
    }

    public void SelectAllChanges()
    {
        foreach (var group in Composer?.ActiveSlots ?? []) SetChangeSelected(group, true);
    }

    public void SelectVariationStyle(PaletteIntent intent)
    {
        if (!Enum.IsDefined(intent)) throw new ArgumentOutOfRangeException(nameof(intent));
        VariationStyle = intent;
        _feedbackModeChosen = true;
    }

    public int ChangeSelected()
    {
        var selected = ChangeSlots;
        if (Composer is not { } composer || selected.Count == 0) return 0;
        var before = _intendedIds.ToArray();
        var previousStyle = ActiveStyle;
        var locks = composer.ActiveSlots.ToDictionary(slot => slot, composer.IsLocked);
        var previous = composer.ActiveSlots.ToDictionary(slot => slot, slot => composer.Selected(slot)?.Id);
        try
        {
            // Only the marked pieces participate. This also protects empty optional slots.
            foreach (var slot in composer.ActiveSlots.Where(slot => !selected.Contains(slot))) composer.SetLocked(slot, true);
            var count = composer.ChangeUnlocked(VariationStyle);
            if (count == 0) return 0;
            // A variation replaces occupied slots; removing a coat is a separate manual action.
            if (selected.Any(slot => composer.Selected(slot) is null))
            {
                foreach (var slot in selected) composer.Choose(slot, previous[slot]);
                return 0;
            }
            UpdateUnlockedSelection();
            ActiveStyle = VariationStyle;
            _variationUndo = new(before, _intendedIds.ToArray(), previous.Where(pair => pair.Value is not null).ToDictionary(pair => pair.Key, pair => pair.Value!), previousStyle);
            LastChangedSlots = composer.ActiveSlots.Where(slot => previous[slot] != composer.Selected(slot)?.Id).ToArray();
            VariationRevision++;
            return count;
        }
        finally
        {
            foreach (var slot in composer.ActiveSlots) composer.SetLocked(slot, locks[slot]);
        }
    }

    public bool UndoVariation()
    {
        if (!CanUndoVariation || _variationUndo is not { } undo) return false;
        var before = Composer!.ActiveSlots.ToDictionary(slot => slot, slot => Composer.Selected(slot)?.Id);
        _intendedIds = undo.BeforeIds.ToArray();
        ActiveStyle = undo.Style;
        Rebuild();
        _variationUndo = null;
        LastChangedSlots = Composer!.ActiveSlots.Where(slot => before[slot] != Composer.Selected(slot)?.Id).ToArray();
        VariationRevision++;
        return true;
    }

    private void ClearVariationUndo() { _variationUndo = null; LastChangedSlots = []; }
    public bool SuggestInitialWeatherLayers(global::Wardrobe.Today.Models.TodayClimateContext climate)
    {
        // Weather is an optional enrichment, not a prerequisite for showing the
        // editor. A late reply must never overwrite an edited/prepared draft.
        if (Mode!=OutfitEditMode.Create || Source is not null || IsDirty || _feedbackModeChosen || _occasionExplicit ||
            Composer?.Reference is not { } reference ||
            !(climate.Band is global::Wardrobe.Today.Models.ThermalBand.Cold or global::Wardrobe.Today.Models.ThermalBand.Cool || climate.CoolLater)) return false;
        var proposal=OutfitProposalSearch.FindWithLayers(reference,LaundryPolicy.Project(Wardrobe,_clock.GetUtcNow()),Occasion,
            PaletteIntent.Balanced,includeOptionalOuterwear:true,fixedItems:Composer.Build().Items);
        if (!proposal.Outfit.IsComplete || !proposal.PaletteAvailable) return false;
        var changed=false;
        foreach (var item in proposal.Outfit.Items)
        {
            var slot=OutfitSlots.Resolve(item.Category);
            if (Composer.Selected(slot) is not null || Composer.IsLocked(slot)) continue;
            Composer.Choose(slot,item.Id);changed=true;
        }
        if (changed) { CaptureSelection();UpdateIssues();_baseline=Fingerprint(); }
        return changed;
    }

    public static OutfitEditorSession CreateForWeather(LocalWardrobeState catalog,string baseId,
        Wardrobe.Today.Models.TodayClimateContext climate,TimeProvider? clock=null)
    {
        var session=Create(catalog,baseId,clock);
        session.SuggestInitialWeatherLayers(climate);
        return session;
    }

    public static OutfitEditorSession Create(LocalWardrobeState catalog, string baseId, TimeProvider? clock = null)
    {
        var session = new OutfitEditorSession(catalog, clock) { Mode = OutfitEditMode.Create, _baseId = baseId };
        session.Composer = new OutfitComposer(session.Wardrobe, baseId, clock: session._clock);
        session._occasion = session.Composer.Occasion;
        if (session.Composer.AnchorId is null) throw new ArgumentException("Elige una prenda disponible que pueda ser base.", nameof(baseId));
        session.RequiredRepairGroup = OutfitSlots.Resolve(session.Composer.AnchorCategory!);
        session.CaptureSelection();
        session.ApplyStyle(PaletteIntent.Balanced);
        session._baseline = session.Fingerprint();
        return session;
    }

    public static OutfitEditorSession FromProposal(LocalWardrobeState catalog, string baseId, IReadOnlyList<string> itemIds, OutfitOccasion occasion, TimeProvider? clock = null)
    {
        if (!Enum.IsDefined(occasion)) throw new ArgumentOutOfRangeException(nameof(occasion));
        if (!itemIds.Contains(baseId, StringComparer.Ordinal)) throw new ArgumentException("La propuesta debe incluir su base.", nameof(baseId));
        var session = new OutfitEditorSession(catalog, clock) { Mode = OutfitEditMode.Create, _baseId = baseId,
            _fixedBase = false, _intendedIds = itemIds.Distinct(StringComparer.Ordinal).ToArray(), _occasion = occasion, _occasionExplicit = true };
        session.RequiredRepairGroup = catalog.Garments.TryGetValue(baseId, out var garment) ? OutfitSlots.Resolve(garment.Category) : null;
        session.Rebuild();
        session._baseline = session.Fingerprint();
        return session;
    }

    public static OutfitEditorSession Open(LocalWardrobeState catalog, string outfitId, OutfitEditMode mode, TimeProvider? clock = null)
    {
        if (mode == OutfitEditMode.Create) throw new ArgumentException("Utiliza Create para un nuevo outfit.", nameof(mode));
        var source = catalog.Outfits.GetValueOrDefault(outfitId) is { IsDeleted: false } outfit ? outfit : throw new ArgumentException("El outfit ya no está disponible.", nameof(outfitId));
        var session = new OutfitEditorSession(catalog, clock) { Mode = mode, Source = Clone(source), Name = source.Name + (mode == OutfitEditMode.Duplicate ? " — copia" : ""), _intendedIds = source.ItemIds.ToArray() };
        session._baseId = source.ItemIds.Where(catalog.Garments.ContainsKey)
            .OrderBy(id => Array.IndexOf(BasePriority, OutfitSlots.Resolve(catalog.Garments[id].Category)) is var rank && rank >= 0 ? rank : int.MaxValue)
            .ThenBy(id => id, StringComparer.Ordinal).FirstOrDefault();
        session.RequiredRepairGroup = session._baseId is { } baseId ? OutfitSlots.Resolve(catalog.Garments[baseId].Category) : null;
        session.Rebuild();
        session._baseline = session.Fingerprint();
        return session;
    }

    public void Choose(OutfitSlot group, string? garmentId)
    {
        if (!CanEdit || Composer is null) throw new InvalidOperationException("Repara primero la base del outfit.");
        var replacingUnknown = garmentId is not null && Composer.Selected(group) is null
            ? _intendedIds.FirstOrDefault(id => !_catalog.Garments.ContainsKey(id)) : null;
        Composer.Choose(group, garmentId);
        // Remove even an unavailable previous choice in this slot, but retain unresolved references.
        _intendedIds = _intendedIds.Where(id => id != replacingUnknown && (!_catalog.Garments.TryGetValue(id, out var item) || OutfitSlots.Resolve(item.Category) != group)).ToArray();
        if (garmentId is not null) _intendedIds = [.. _intendedIds, garmentId];
        ActiveStyle = null;
        ClearVariationUndo();
        if (!CanSelectChange(group)) _changeSlots.Remove(group);
        UpdateIssues();
    }

    public bool ApplyStyle(PaletteIntent intent)
    {
        if (!CanEdit || Composer is null) return false;
        var proposal = Proposals.FirstOrDefault(p => p.Intent == intent);
        if (proposal is null || !proposal.StyleAvailable) return false;
        foreach (var slot in Composer.ActiveSlots.Where(slot => !Composer.IsLocked(slot)))
            Composer.Choose(slot, proposal.Outfit.Items.FirstOrDefault(i => OutfitSlots.Resolve(i.Category) == slot)?.Id);
        CaptureSelection();
        ActiveStyle = intent;
        VariationStyle = intent;
        ClearVariationUndo();
        UpdateIssues();
        return true;
    }

    public int ChangeUnlocked()
    {
        if (!CanEdit || Composer is null) return 0;
        var count = Composer.ChangeUnlocked(ActiveStyle);
        if (count == 0) return 0;
        ClearVariationUndo();
        UpdateUnlockedSelection();
        return count;
    }

    private void UpdateUnlockedSelection()
    {
        var composer = Composer!;
        foreach (var slot in composer.ActiveSlots.Where(slot => !composer.IsLocked(slot)))
        {
            var choice = composer.Selected(slot)?.Id;
            _intendedIds = _intendedIds.Where(id => !_catalog.Garments.TryGetValue(id, out var item) || OutfitSlots.Resolve(item.Category) != slot).ToArray();
            if (choice is not null) _intendedIds = [.. _intendedIds, choice];
        }
        UpdateIssues();
    }

    public void RepairBase(string garmentId)
    {
        if (!CanEdit || !_catalog.Garments.TryGetValue(garmentId, out var item) || item.IsDeleted || !IsAvailable(item) ||
            RequiredRepairGroup is { } group && OutfitSlots.Resolve(item.Category) != group)
            throw new ArgumentException("Elige una base disponible del mismo tipo.", nameof(garmentId));
        _intendedIds = _intendedIds.Where(id => id != _baseId).Append(garmentId).ToArray();
        _baseId = garmentId;
        if (!_occasionExplicit) _occasion = null;
        RequiredRepairGroup = OutfitSlots.Resolve(item.Category);
        ActiveStyle = null;
        _changeSlots.Clear(); ClearVariationUndo();
        Rebuild();
    }

    public void Refresh(LocalWardrobeState catalog)
    {
        _catalog = catalog; _wardrobe = null; _proposals = null; Rebuild();
        _changeSlots.RemoveWhere(slot => !CanSelectChange(slot));
        if (!CanUndoVariation) ClearVariationUndo();
    }
    public void RefreshAvailability()
    {
        var locks = Composer?.ActiveSlots.ToDictionary(slot => slot, Composer.IsLocked);
        _proposals = null;
        Rebuild();
        if (Composer is not null && locks is not null)
            foreach (var pair in locks.Where(p => Composer.ActiveSlots.Contains(p.Key)))
                Composer.SetLocked(pair.Key, pair.Value);
    }
    public void Reload(LocalWardrobeState catalog)
    {
        if (Source is null) throw new InvalidOperationException("Este borrador todavía no está guardado.");
        var loaded = Open(catalog, Source.Id, OutfitEditMode.Edit, _clock);
        _catalog = catalog; Mode = loaded.Mode; Name = loaded.Name; Source = loaded.Source;
        _wardrobe = null; _proposals = null;
        if (!_occasionExplicit) _occasion = loaded.Occasion;
        _baseId = loaded._baseId; _intendedIds = loaded._intendedIds; RequiredRepairGroup = loaded.RequiredRepairGroup;
        ActiveStyle = null; _changeSlots.Clear(); ClearVariationUndo(); Rebuild(); _baseline = Fingerprint();
    }
    public OutfitEditorSession CaptureForSave()
    {
        var capture = new OutfitEditorSession(_catalog, _clock) { Mode = Mode, Name = Name, Source = Source is null ? null : Clone(Source),
            _baseId = _baseId, _fixedBase = _fixedBase, _intendedIds = _intendedIds.ToArray(), RequiredRepairGroup = RequiredRepairGroup, ActiveStyle = ActiveStyle,
            _occasion = Occasion, _occasionExplicit = _occasionExplicit, VariationStyle = VariationStyle, _feedbackModeChosen = _feedbackModeChosen,
            _feedbackInitialContext = _feedbackInitialContext };
        capture._userLocks.UnionWith(_userLocks);
        capture.Rebuild();
        return capture;
    }
    public void MarkSaved(OutfitSnapshot saved, OutfitEditorSession submitted)
    {
        var unchanged = Fingerprint() == submitted.Fingerprint();
        _feedbackInitialContext |= Source is null;
        Source = Clone(saved); Mode = OutfitEditMode.Edit;
        if (unchanged) { Name = saved.Name; _intendedIds = saved.ItemIds.ToArray(); ClearVariationUndo(); }
        // Acknowledge the persisted revision only, never edits made while CAS was pending.
        _baseline = Fingerprint(saved.Name, submitted._fixedBase ? submitted._baseId : null, saved.ItemIds);
    }
    public OutfitEditorSession CopyDraft()
    {
        var copy = new OutfitEditorSession(_catalog, _clock) { Mode = OutfitEditMode.Duplicate, Name = Name + " — copia", Source = Source is null ? null : Clone(Source),
            _baseId = _baseId, _fixedBase = _fixedBase, _intendedIds = _intendedIds.ToArray(), RequiredRepairGroup = RequiredRepairGroup, ActiveStyle = ActiveStyle,
            _occasion = Occasion, _occasionExplicit = _occasionExplicit, VariationStyle = VariationStyle, _feedbackModeChosen = _feedbackModeChosen,
            _feedbackInitialContext = _feedbackInitialContext };
        copy._userLocks.UnionWith(_userLocks);
        // A recovery copy is still unsaved, even if its first persistence attempt fails.
        copy.Rebuild(); copy._baseline = ""; return copy;
    }

    private void Rebuild()
    {
        var previousComposer = Composer;
        Composer = null;
        var known = _intendedIds.Where(_catalog.Garments.ContainsKey).Select(id => _catalog.Garments[id]).ToArray();
        if (!_fixedBase && known.FirstOrDefault(i => OutfitSlots.Resolve(i.Category) == OutfitSlot.Swimwear) is { } swimwear)
        {
            // Swimwear defines the topology even when it needs explicit repair.
            _baseId = swimwear.Id;
            RequiredRepairGroup = OutfitSlot.Swimwear;
        }
        else if (!_fixedBase && !known.Any(i => i.Id == _baseId && !i.IsDeleted && IsAvailable(i)))
        {
            _baseId = known.Where(i => !i.IsDeleted && IsAvailable(i))
                .OrderBy(i => Array.IndexOf(BasePriority, OutfitSlots.Resolve(i.Category)))
                .ThenBy(i => i.Id, StringComparer.Ordinal).FirstOrDefault()?.Id;
            if (_baseId is { } referenceId) RequiredRepairGroup = OutfitSlots.Resolve(_catalog.Garments[referenceId].Category);
        }
        var groups = known.Select(i => OutfitSlots.Resolve(i.Category)).ToArray();
        _blocked = groups.Any(g => !BasePriority.Contains(g)) || groups.GroupBy(g => g).Any(g => g.Count() > 1) ||
            groups.Contains(OutfitSlot.Swimwear) && groups.Any(g => g is OutfitSlot.Bottoms or OutfitSlot.Outerwear or OutfitSlot.MidLayer);
        if (!_blocked && _baseId is { } id && _catalog.Garments.TryGetValue(id, out var anchor) && !anchor.IsDeleted && IsAvailable(anchor))
        {
            Composer = new OutfitComposer(Wardrobe, id, _occasion, _clock);
            _occasion ??= Composer.Occasion;
            if (Composer.AnchorId is null) { Composer = null; _blocked = true; }
            else
            {
                foreach (var slot in Composer.ActiveSlots.Where(g => !Composer.IsLocked(g))) Composer.Choose(slot, null);
                foreach (var item in known.Where(i => i.Id != id))
                {
                    var slot = OutfitSlots.Resolve(item.Category);
                    if (Composer.ActiveSlots.Contains(slot) && Composer.EligibleCandidates(slot).Any(i => i.Id == item.Id)) Composer.Choose(slot, item.Id);
                }
                var missingIds = _intendedIds.Count(id => !_catalog.Garments.ContainsKey(id));
                if (missingIds > Composer.Build().MissingGroups.Count) _blocked = true;
                if (!_fixedBase)
                    foreach (var slot in Composer.ActiveSlots)
                        Composer.SetLocked(slot, _userLocks.Contains(slot) && Composer.Selected(slot) is not null);
                if (!_blocked && previousComposer is not null) Composer.ContinueRotationFrom(previousComposer);
            }
        }
        UpdateIssues();
    }
    private void UpdateIssues()
    {
        var issues = new List<string>();
        if (_blocked) issues.Add("Este conjunto contiene piezas que no pueden editarse sin perder información. Crea un outfit nuevo.");
        else if (Composer is null) issues.Add("La prenda base ya no está disponible. Elige otra base para continuar.");
        foreach (var id in _intendedIds.Where(id => !_catalog.Garments.TryGetValue(id, out var item) || item.IsDeleted || !IsAvailable(item)))
            issues.Add($"La prenda {id} no está disponible; reemplázala antes de guardar.");
        Issues = issues;
    }
    private void CaptureSelection() => _intendedIds = Composer!.Build().Items.Select(i => i.Id).ToArray();
    private string Fingerprint() => Fingerprint(Name, _fixedBase ? _baseId : null, _intendedIds);
    private static string Fingerprint(string name, string? baseId, IReadOnlyList<string> ids) => System.Text.Json.JsonSerializer.Serialize(new { Name = name, Base = baseId, Ids = ids.Order(StringComparer.Ordinal).ToArray() });
    private static OutfitSnapshot Clone(OutfitSnapshot source) => source with { ItemIds = source.ItemIds.ToArray() };
}
