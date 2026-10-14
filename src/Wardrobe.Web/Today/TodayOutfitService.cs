using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;

namespace Wardrobe.Web.Today;

public sealed class TodayOutfitService(TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Wardrobe.Today.TodayOutfitService _shared = new();
    public IReadOnlyList<TodayOutfitProposal> Generate(LocalWardrobeState catalog, TodayClimateContext climate,
        DateOnly day, OutfitOccasion occasion) => _shared.Generate(new(catalog.DeviceId ?? Guid.Empty, "web-snapshot",
            WebCatalogMapper.ToDomain(catalog.Garments.Values, catalog.Brands).ToArray(),
            catalog.Outfits.Values.Where(o => !o.IsDeleted).Select(o => new Wardrobe.Today.TodaySavedOutfit(o.Id, o.ItemIds)).ToArray())
            { History = catalog.WearHistory.Where(w => !w.IsDeleted).Select(w => new WearEntry(w.ItemId, w.Date)).ToArray() },
            climate, day, occasion, _clock.GetUtcNow());
}
