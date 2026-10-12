using System.Text.Json;
using Wardrobe.Contracts;

namespace Wardrobe.Web.Offline;

public sealed record WearSourceProvenance(Guid DeviceId, Guid OperationId, Guid UndoOperationId,
    Guid? LookId, long Version, bool IsCurrent, bool IsUndone);
public enum WearLookPhase { Pending, AwaitingRevision, NeedsReview, Accepted }
public sealed record WearLookProjection(WearLookPhase Phase, IReadOnlyList<Guid> SourceOperationIds, bool Hidden = false);

public sealed partial record LocalWardrobeState
{
    private static Dictionary<string, WearSourceProvenance> UpdateWearSources(LocalWardrobeState before,
        IReadOnlyList<SyncOperationReceipt> receipts, SyncPullResponse pull)
    {
        var sources = new Dictionary<string, WearSourceProvenance>(before.WearSources, StringComparer.Ordinal);
        foreach (var pair in sources.ToArray())
        {
            var source = pair.Value;
            if (receipts.Any(r => r.OperationId == source.OperationId && r.Status == SyncApplyStatus.Rejected))
                source = source with { IsCurrent = false, IsUndone = false };
            if (receipts.Any(r => r.OperationId == source.UndoOperationId && r.Status == SyncApplyStatus.Rejected))
                source = source with { IsUndone = false };
            foreach (var remote in pull.Changes.Where(c => c.EntityKind == SyncEntityKind.Wear && c.EntityId == pair.Key)
                .OrderBy(c => c.ServerRevision))
            {
                if (remote.EntityVersion <= before.WearVersions.GetValueOrDefault(pair.Key)) continue;
                var ownWear = receipts.Any(r => r.OperationId == source.OperationId &&
                    r.Status is SyncApplyStatus.Applied or SyncApplyStatus.AlreadyApplied && r.ServerRevision == remote.ServerRevision);
                var ownUndo = receipts.Any(r => r.OperationId == source.UndoOperationId &&
                    r.Status is SyncApplyStatus.Applied or SyncApplyStatus.AlreadyApplied && r.ServerRevision == remote.ServerRevision);
                var knownPrefix = receipts.Any(r => r.Status is SyncApplyStatus.Applied or SyncApplyStatus.AlreadyApplied &&
                    r.ServerRevision == remote.ServerRevision && before.Outbox.Any(o => o.OperationId == r.OperationId && o.EntityId == pair.Key));
                if (!ownWear && !ownUndo && knownPrefix) continue;
                source = ownWear || ownUndo
                    ? source with { Version = remote.EntityVersion, IsUndone = ownUndo }
                    : source with { IsCurrent = false, IsUndone = false };
            }
            sources[pair.Key] = source;
        }
        return sources;
    }

    internal static bool MatchesWearSourceVersion(LocalWardrobeState current, string entityId, WearSourceProvenance source)
    {
        var pending = current.Outbox.FirstOrDefault(o => o.OperationId == source.OperationId && o.EntityId == entityId &&
            o.Kind == SyncOperationKind.WearWithLaundry && o.DeviceId == source.DeviceId);
        if (pending is null) return source.Version == current.WearVersions.GetValueOrDefault(entityId);
        var prior = current.Outbox.TakeWhile(o => o.OperationId != pending.OperationId)
            .Count(o => o.EntityKind == SyncEntityKind.Wear && o.EntityId == entityId);
        return source.Version == pending.BaseVersion && pending.BaseVersion == current.WearVersions.GetValueOrDefault(entityId) + prior;
    }

    private LocalWardrobeState ProjectWearLooks(LocalWardrobeState before,
        IReadOnlyList<SyncOperationReceipt> receipts, SyncPullResponse pull)
    {
        var looks = WearLooks.ToDictionary(l => l.Id);
        var versions = new Dictionary<Guid, long>(WearLookVersions);
        var projections = new Dictionary<Guid, WearLookProjection>(WearLookProjections);
        foreach (var op in before.Outbox.Where(o => o.Kind == SyncOperationKind.WearWithLaundry))
        {
            var envelope = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(op.PayloadJson, Json)!;
            if (envelope.Look is not { } look || versions.GetValueOrDefault(look.Id) > 0) continue;
            looks[look.Id] = look;
            versions.TryAdd(look.Id, 0);
            var phase = receipts.Any(r => envelope.GroupOperationIds.Contains(r.OperationId) && r.Status == SyncApplyStatus.Rejected)
                ? WearLookPhase.NeedsReview
                : receipts.Any(r => envelope.GroupOperationIds.Contains(r.OperationId) && r.Status is SyncApplyStatus.Applied or SyncApplyStatus.AlreadyApplied)
                    ? WearLookPhase.AwaitingRevision : projections.GetValueOrDefault(look.Id)?.Phase ?? WearLookPhase.Pending;
            projections[look.Id] = new(phase, envelope.GroupOperationIds.ToArray());
        }
        foreach (var change in pull.Changes.Where(c => c.EntityKind == SyncEntityKind.WearLook).OrderBy(c => c.ServerRevision))
        {
            var look = JsonSerializer.Deserialize<WearLookSnapshot>(change.PayloadJson, Json)
                ?? throw new InvalidDataException("Falta la instantánea del look.");
            if (look.Id.ToString("D") != change.EntityId) throw new InvalidDataException("El look no coincide con su identificador.");
            if (change.EntityVersion < versions.GetValueOrDefault(look.Id)) continue;
            var incoming = look with { Version = change.EntityVersion, IsDeleted = change.Kind == SyncOperationKind.Delete || look.IsDeleted };
            if (looks.TryGetValue(look.Id, out var existing))
            {
                // Identity, date, selection order and captured outfit are immutable even across tombstone revisions.
                var oldContent = existing with { Version = 0, IsDeleted = false };
                var newContent = incoming with { Version = 0, IsDeleted = false };
                if (!JsonElement.DeepEquals(JsonSerializer.SerializeToElement(oldContent, Json), JsonSerializer.SerializeToElement(newContent, Json)) ||
                    existing.Version == incoming.Version && existing.IsDeleted != incoming.IsDeleted)
                    throw new InvalidDataException("La revisión intenta modificar una instantánea de look inmutable.");
            }
            versions[look.Id] = change.EntityVersion;
            looks[look.Id] = incoming;
            projections.Remove(look.Id);
        }
        foreach (var pair in projections.ToArray())
        {
            var hidden = pair.Value.Phase == WearLookPhase.Pending && pair.Value.SourceOperationIds.Count > 0 &&
                pair.Value.SourceOperationIds.All(id => WearSources.Values.Any(s => s.OperationId == id && s.IsCurrent && s.IsUndone));
            projections[pair.Key] = pair.Value with { Hidden = hidden };
        }
        return this with { WearLooks = looks.Values.OrderBy(l => l.Id).ToArray(), WearLookVersions = versions, WearLookProjections = projections };
    }
}
