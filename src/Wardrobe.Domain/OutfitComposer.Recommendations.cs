using System.Text.Json;

namespace Wardrobe.Domain;

public sealed partial class OutfitComposer
{
    private RecommendationContext? _recommendationContext;
    private long _recommendationRevision;
    private CombinationRotation? _recommendationRotation;
    private CombinationSearchCache? _recommendationCache;
    public void RefreshRecommendationContext(RecommendationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _recommendationContext = context;
        _recommendationRevision++;
        RestartAlternatives();
    }
    private sealed record CombinationRotation(string Key, HashSet<string> Signatures);
    private sealed record CombinationSearchCache(string Key, int MaxVisitedNodes, RecommendationSearchResult Result);
    public bool SearchIsPartial { get; private set; }
    public bool AlternativesExhausted { get; private set; }
    private RecommendationContext CurrentRecommendationContext => (_recommendationContext ??
        new(DateOnly.FromDateTime(_clock.GetLocalNow().DateTime), _clock.GetUtcNow(), [], [])) with { Now = _clock.GetUtcNow() };

    public Task<int> ChangeUnlockedAsync(PaletteIntent? intent, CancellationToken ct)
        => ChangeRecommendationsAsync(intent, ct, true, new(6000, 128));

    public void RestartAlternatives() { _recommendationRotation = null; _recommendationCache = null; AlternativesExhausted = false; }

    private string RecommendationKey(PaletteIntent? intent) => RotationKey(intent) + JsonSerializer.Serialize(new
    {
        CurrentRecommendationContext.Day,
        Shape = ActiveSlots.Select(slot => new { Slot = slot, Occupied = Selected(slot) is not null }),
        History = CurrentRecommendationContext.History.OrderBy(h => h.ItemId, StringComparer.Ordinal).ThenBy(h => h.Date),
        Preferences = CurrentRecommendationContext.Preferences.OrderBy(p => p.Key, StringComparer.Ordinal),
        WornLooks = CurrentRecommendationContext.WornLooks.OrderBy(l => l.Id)
            .Select(l => new { l.Id, l.Date, ItemIds = l.ItemIds.Order(StringComparer.Ordinal) }),
        Learning = CurrentRecommendationContext.LearningWardrobe?.OrderBy(i => i.Id, StringComparer.Ordinal)
            .Select(i => new { i.Id, i.Category, i.StyleProfile, Color = GarmentColor.For(i), i.StyleAttributes }),
        Garments = _wardrobe.OrderBy(i => i.Id, StringComparer.Ordinal).Select(i => new { i.Id, i.Category, i.StyleProfile,
            Color = GarmentColor.For(i), i.Availability, i.StyleAttributes, i.Materials, i.Season, i.SleeveLength, i.Subcategory, i.Model, i.Colors })
    });

    private async Task<int> ChangeRecommendationsAsync(PaletteIntent? intent, CancellationToken ct, bool asynchronous,
        RecommendationSearchOptions? searchOptions = null)
    {
        RefreshAvailability();
        if (Reference is not { } anchor) return 0;
        var before = Build();
        if (before.Items.Count == 0) return 0;
        var key = RecommendationKey(intent);
        if (_recommendationRotation?.Key != key) _recommendationRotation = new(key, new(StringComparer.Ordinal));
        var rotation = _recommendationRotation;
        rotation.Signatures.Add(OutfitPreferenceKey.Create(before.Items.Select(i => i.Id).ToArray()));
        var revision = _recommendationRevision;
        var occupied = ActiveSlots.Where(slot => Selected(slot) is not null).ToArray();
        var request = new RecommendationSearchRequest(anchor, _wardrobe, new(Occasion, intent, anchor.Id), CurrentRecommendationContext,
            _selected.Where(p => IsLocked(p.Key)).Select(p => p.Value.Id).ToArray(),
            ActiveSlots.Where(slot => Selected(slot) is null && (IsLocked(slot) || OutfitSlots.IsOptional(slot, before.Items))).ToArray(),
            new HashSet<string>(rotation.Signatures, StringComparer.Ordinal), Selected(OutfitSlot.Outerwear) is not null, Selected(OutfitSlot.MidLayer) is not null)
            { PreviousSelectionIds = before.Items.Select(i => i.Id).ToHashSet(StringComparer.Ordinal) };
        var budget = searchOptions?.MaxVisitedNodes ?? 50000;
        var search = _recommendationCache?.Key == key && _recommendationCache.MaxVisitedNodes == budget ? _recommendationCache.Result
            : asynchronous ? await RecommendationSearch.FindAsync(request, searchOptions ?? new(), ct) : RecommendationSearch.Find(request);
        ct.ThrowIfCancellationRequested();
        if (revision != _recommendationRevision || key != RecommendationKey(intent)) return 0;
        // Cache only batches containing complete outfits. Incomplete drafts need another
        // search to discover their next partial candidate instead of becoming stuck.
        if (search.Candidates.Count > 0) _recommendationCache = new(key, budget, search);
        SearchIsPartial = search.IsPartial;
        var candidates = search.Candidates.Count == 0 && search.PartialOutfit is { } partialDraft &&
            partialDraft.Outfit.MissingGroups.Count <= before.MissingGroups.Count ? new[] { partialDraft } : search.Candidates;
        var next = candidates.FirstOrDefault(p => !rotation.Signatures.Contains(OutfitPreferenceKey.Create(p.Outfit.Items.Select(i => i.Id).ToArray())) &&
            (!intent.HasValue || p.PaletteAvailable) && occupied.All(slot =>
            p.Outfit.Items.Any(i => OutfitSlots.Resolve(i.Category) == slot)));
        AlternativesExhausted = next is null && search.IsExhausted;
        if (next is null) return 0;
        var count = ApplySearch(next);
        rotation.Signatures.Add(OutfitPreferenceKey.Create(next.Outfit.Items.Select(i => i.Id).ToArray()));
        return count;
    }
}
