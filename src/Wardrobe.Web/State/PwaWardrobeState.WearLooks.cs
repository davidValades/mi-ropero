using Wardrobe.Contracts;
using Wardrobe.Web.Offline;

namespace Wardrobe.Web.State;

public sealed record WearLookQueryEntry(WearLookSnapshot Snapshot, WearLookPhase Phase);
public sealed record WearLookGarmentNavigation(string GarmentId, string ReturnFocusId);

public sealed partial class PwaWardrobeState
{
    public IReadOnlyList<WearLookSnapshot> GetWearLooks() => GetWearLookEntries().Select(e => e.Snapshot).ToArray();

    public IReadOnlyList<WearLookQueryEntry> GetWearLookEntries() => Local.WearLooks
        .Where(l => !l.IsDeleted && Local.WearLookProjections.GetValueOrDefault(l.Id)?.Hidden != true)
        .OrderByDescending(l => l.Date).ThenBy(l => l.Id)
        .Select(l => new WearLookQueryEntry(l, Local.WearLookProjections.GetValueOrDefault(l.Id)?.Phase ?? WearLookPhase.Accepted))
        .ToArray();
}
