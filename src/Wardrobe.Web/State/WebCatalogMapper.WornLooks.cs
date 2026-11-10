using Wardrobe.Domain;
using Wardrobe.Web.Offline;

namespace Wardrobe.Web.State;

public static partial class WebCatalogMapper
{
    private static IReadOnlyList<WearLookEntry> ToWornLooks(LocalWardrobeState catalog, DateOnly day)
    {
        // Undo provenance can precede the server's tombstone, even after an accepted
        // look has lost its local projection. Individual history alone is not proof of a look.
        var localSources = catalog.WearSources.Values.Where(s => s.LookId.HasValue).ToLookup(s => s.LookId!.Value);
        var activeWear = catalog.WearHistory.Where(w => !w.IsDeleted).Select(w => (w.ItemId, w.Date)).ToHashSet();
        var mapped = catalog.WearLooks.Where(look =>
        {
            if (look.Id == Guid.Empty || look.IsDeleted || look.Date == default || look.Date > day ||
                look.ItemIds.Count is < 2 or > 100 || look.ItemIds.Any(string.IsNullOrWhiteSpace) ||
                look.ItemIds.Distinct(StringComparer.Ordinal).Count() != look.ItemIds.Count ||
                look.ItemIds.Any(id => !catalog.Garments.TryGetValue(id, out var garment) || garment.IsDeleted || garment.Id != id))
                return false;
            var projection = catalog.WearLookProjections.GetValueOrDefault(look.Id);
            if (projection is null)
                // A canonical remote capture needs no individual history. Old local
                // captures with partial/lost causality must not be rebound to later wears.
                return look.Version > 0 && !localSources.Contains(look.Id);
            if (projection.Hidden || projection.Phase is not
                (WearLookPhase.Pending or WearLookPhase.AwaitingRevision or WearLookPhase.Accepted)) return false;
            if (projection.SourceOperationIds.Count == 0)
                return look.Version > 0 && projection.Phase == WearLookPhase.Accepted && !localSources.Contains(look.Id);
            if (projection.MemberSources.Count != look.ItemIds.Count) return false;
            var captured = new HashSet<Guid>();
            foreach (var id in look.ItemIds)
            {
                if (!projection.MemberSources.TryGetValue(id, out var member)) return false;
                var entity = $"{id}|{look.Date:yyyy-MM-dd}";
                var source = catalog.WearSources.GetValueOrDefault(entity);
                if (member.OperationId is { } operation)
                {
                    if (source is null || source.OperationId != operation || !source.IsCurrent || source.IsUndone) return false;
                    if (source.LookId == look.Id) captured.Add(operation);
                }
                else if (source is not null || !activeWear.Contains((id, look.Date)) ||
                    catalog.WearVersions.GetValueOrDefault(entity) != member.Version) return false;
            }
            return projection.SourceOperationIds.All(captured.Contains);
        })
            .OrderBy(look => look.Date).ThenBy(look => look.Id)
            .DistinctBy(look => look.Id)
            .Select(look => new WearLookEntry(look.Id, look.Date, look.ItemIds, look.SourceOutfitId, look.SourceOutfitName))
            .ToArray();
        return Array.AsReadOnly(mapped);
    }
}
