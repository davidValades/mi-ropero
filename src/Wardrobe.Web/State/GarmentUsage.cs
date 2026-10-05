using Wardrobe.Contracts;
using Wardrobe.Domain;

namespace Wardrobe.Web.State;
public static class GarmentUsage
{
    public static WearStats For(GarmentSnapshot garment, IEnumerable<WearSnapshot> history) =>
        WearStatistics.Calculate(garment.Price, history.Where(x => x.ItemId == garment.Id && !x.IsDeleted).Select(x => new WearEntry(x.ItemId, x.Date)));
}
