using System.Text.Json;
using Wardrobe.Domain;

namespace Wardrobe.Web.State;

public sealed partial class OutfitEditorSession
{
    public Task<bool> SuggestInitialWeatherLayersAsync(global::Wardrobe.Today.Models.TodayClimateContext climate,
        CancellationToken ct, Func<bool>? canPublish = null) => SuggestInitialWeatherLayersCoreAsync(climate, ct, canPublish, true);

    private async Task<bool> SuggestInitialWeatherLayersCoreAsync(global::Wardrobe.Today.Models.TodayClimateContext climate,
        CancellationToken ct, Func<bool>? canPublish, bool asynchronous)
    {
        ct.ThrowIfCancellationRequested();
        if (Mode != OutfitEditMode.Create || Source is not null || IsDirty || _feedbackModeChosen || _occasionExplicit ||
            Composer?.Reference is not { } reference ||
            !(climate.Band is global::Wardrobe.Today.Models.ThermalBand.Cold or global::Wardrobe.Today.Models.ThermalBand.Cool || climate.CoolLater)) return false;
        var composer = Composer; var catalog = _catalog; var guard = SearchGuard();
        var request = new RecommendationSearchRequest(reference, Wardrobe, new(Occasion, PaletteIntent.Balanced, reference.Id),
            RecommendationContext(), composer.Build().Items.Select(i => i.Id).ToArray(), [], new HashSet<string>(StringComparer.Ordinal), true, true);
        var search = asynchronous ? await RecommendationSearch.FindAsync(request, new(6000, 128), ct) : RecommendationSearch.Find(request);
        ct.ThrowIfCancellationRequested();
        if (!ReferenceEquals(composer, Composer) || !ReferenceEquals(catalog, _catalog) || guard != SearchGuard() ||
            IsDirty || _feedbackModeChosen || _occasionExplicit || canPublish?.Invoke() == false) return false;
        var proposal = search.Candidates.FirstOrDefault(p => p.PaletteAvailable);
        if (proposal is null) return false;
        var changed = false;
        foreach (var item in proposal.Outfit.Items)
        {
            var slot = OutfitSlots.Resolve(item.Category);
            if (composer.Selected(slot) is not null || composer.IsLocked(slot)) continue;
            composer.Choose(slot, item.Id); changed = true;
        }
        if (changed) { CaptureSelection(); UpdateIssues(); _baseline = Fingerprint(); }
        return changed;
    }

    public static async Task<OutfitEditorSession> CreateAsync(global::Wardrobe.Web.Offline.LocalWardrobeState catalog,
        string baseId, TimeProvider? clock, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var session = new OutfitEditorSession(catalog, clock) { Mode = OutfitEditMode.Create, _baseId = baseId };
        session.Composer = new(session.Wardrobe, baseId, clock: session._clock,
            recommendationContext: session.RecommendationContext(), populateRecommendations: false);
        if (session.Composer.Reference is not { } anchor) throw new ArgumentException("Elige una prenda disponible que pueda ser base.", nameof(baseId));
        session._occasion = session.Composer.Occasion;
        session.RequiredRepairGroup = OutfitSlots.Resolve(anchor.Category);
        var request = new RecommendationSearchRequest(anchor, session.Wardrobe, new(session.Occasion, PaletteIntent.Balanced, anchor.Id),
            session.RecommendationContext(), [anchor.Id], [], new HashSet<string>(StringComparer.Ordinal), false, false);
        var search = await RecommendationSearch.FindAsync(request, new(6000, 128), ct);
        var proposal = search.Candidates.FirstOrDefault(p => p.PaletteAvailable);
        if (proposal is not null) session.ActiveStyle = PaletteIntent.Balanced;
        else
        {
            search = await RecommendationSearch.FindAsync(request with { Quality = request.Quality with { Intent = null } }, new(6000, 128), ct);
            proposal = search.Candidates.FirstOrDefault() ?? search.PartialOutfit;
        }
        ct.ThrowIfCancellationRequested();
        if (proposal is not null)
            foreach (var item in proposal.Outfit.Items.Where(i => i.Id != anchor.Id)) session.Composer.Choose(OutfitSlots.Resolve(item.Category), item.Id);
        session.RecommendationSearchIsPartial = search.IsPartial;
        session.CaptureSelection();
        session._baseline = session.Fingerprint();
        return session;
    }

    private long _proposalGeneration;
    public bool RecommendationSearchIsPartial { get; private set; }
    public bool RecommendationAlternativesExhausted { get; private set; }
    public void RestartRecommendationAlternatives()
    {
        ++_proposalGeneration;
        Composer?.RestartAlternatives();
        RecommendationAlternativesExhausted = false;
        RecommendationSearchIsPartial = false;
    }
    private string SearchGuard() => JsonSerializer.Serialize(new { Ids = _intendedIds, Occasion, VariationStyle,
        Changes = ChangeSlots, Locks = Composer?.ActiveSlots.Select(s => new { Slot = s, Locked = Composer.IsLocked(s) }).ToArray() });

    public async Task<int> ChangeSelectedAsync(CancellationToken ct, Func<bool>? canPublish = null)
    {
        ct.ThrowIfCancellationRequested();
        var selected = ChangeSlots.ToArray();
        if (Composer is not { } original || selected.Length == 0 || !CanEdit) return 0;
        var generation = ++_proposalGeneration;
        var guard = SearchGuard(); var catalog = _catalog;
        var before = _intendedIds.ToArray(); var previousStyle = ActiveStyle;
        var previous = original.ActiveSlots.ToDictionary(slot => slot, slot => original.Selected(slot)?.Id);
        var snapshot = CaptureForSave();
        var working = snapshot.Composer!;
        working.ContinueRotationFrom(original);
        foreach (var slot in working.ActiveSlots.Where(s => !selected.Contains(s))) working.SetLocked(slot, true);
        var count = await working.ChangeUnlockedAsync(VariationStyle, ct);
        ct.ThrowIfCancellationRequested();
        if (generation != _proposalGeneration || !ReferenceEquals(catalog, _catalog) || !ReferenceEquals(original, Composer) ||
            guard != SearchGuard() || canPublish?.Invoke() == false) return 0;
        RecommendationSearchIsPartial = working.SearchIsPartial;
        RecommendationAlternativesExhausted = working.AlternativesExhausted;
        if (count == 0 || selected.Any(s => working.Selected(s) is null)) return 0;
        foreach (var slot in selected) original.Choose(slot, working.Selected(slot)!.Id);
        original.ContinueRotationFrom(working);
        UpdateUnlockedSelection();
        ActiveStyle = VariationStyle;
        _variationUndo = new(before, _intendedIds.ToArray(), previous.Where(p => p.Value is not null).ToDictionary(p => p.Key, p => p.Value!), previousStyle);
        LastChangedSlots = original.ActiveSlots.Where(s => previous[s] != original.Selected(s)?.Id).ToArray();
        VariationRevision++;
        return count;
    }
}
