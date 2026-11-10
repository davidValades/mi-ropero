using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;

namespace Wardrobe.Web.Today;

public sealed class TodayOutfitService(TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Wardrobe.Today.TodayOutfitService _shared = new();
    public Task<Wardrobe.Today.TodayOutfitBatch> GenerateBatchAsync(LocalWardrobeState catalog, TodayClimateContext climate,
        DateOnly day, OutfitOccasion occasion, CancellationToken ct) => _shared.GenerateBatchAsync(Input(catalog, day), climate, day, occasion, _clock.GetUtcNow(), ct);
    public Task<IReadOnlyList<TodayOutfitProposal>> GenerateAsync(LocalWardrobeState catalog, TodayClimateContext climate,
        DateOnly day, OutfitOccasion occasion, CancellationToken ct) => _shared.GenerateAsync(Input(catalog, day), climate, day, occasion, _clock.GetUtcNow(), ct);
    private Wardrobe.Today.TodayCatalogInput Input(LocalWardrobeState catalog, DateOnly day)
        => WebCatalogMapper.ToTodayCatalogInput(catalog, day, _clock.GetUtcNow());
    public IReadOnlyList<TodayOutfitProposal> Generate(LocalWardrobeState catalog, TodayClimateContext climate,
        DateOnly day, OutfitOccasion occasion) => _shared.Generate(Input(catalog, day), climate, day, occasion, _clock.GetUtcNow());
}
