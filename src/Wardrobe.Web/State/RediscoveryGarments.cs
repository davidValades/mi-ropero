using Wardrobe.Domain;
using Wardrobe.Web.Offline;

namespace Wardrobe.Web.State;

/// <summary>Read-only ranking; only an explicit confirmed wear changes the history.</summary>
public static class RediscoveryGarments
{
    public static IReadOnlyList<ItemUsageEntry> Select(LocalWardrobeState catalog, DateTimeOffset now)
    {
        var history = catalog.WearHistory.Where(w => !w.IsDeleted).ToLookup(w => w.ItemId, StringComparer.Ordinal);
        return catalog.Garments.Values.Where(g => !g.IsDeleted &&
                LaundryPolicy.EffectiveAvailability(g.Availability, g.Laundry, now) == Availability.Available &&
                OutfitSlots.Resolve(g.Category) != OutfitSlot.Unknown)
            .Select(g => new ItemUsageEntry(g.Id, WearStatistics.Calculate(g.Price, history[g.Id].Select(w => new WearEntry(w.ItemId, w.Date)))))
            .OrderBy(e => e.Stats.Count).ThenBy(e => e.Stats.LastWorn).ThenBy(e => e.ItemId, StringComparer.Ordinal)
            .Take(3).ToArray();
    }
}
