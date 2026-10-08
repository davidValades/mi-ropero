using System.Text.Json;

namespace Wardrobe.Contracts;

public static class LaundryReceiptValidation
{
    // A push requires evidence for every submitted group. During CAS application,
    // validate only groups touched by receipts: other groups may be newly queued.
    public static void EnsureCompleteGroups(IReadOnlyList<SyncOperation> operations,
        IReadOnlyList<SyncOperationReceipt> receipts, bool requireAllGroups = false)
    {
        var laundry = operations.Where(o => o.Kind == SyncOperationKind.WearWithLaundry).ToArray();
        if (laundry.Length == 0 || !requireAllGroups && receipts.Count == 0) return;
        if (receipts.Any(r => r is null)) throw InvalidResponse();
        var byOperation = receipts.ToLookup(r => r.OperationId);
        var groups = new List<(SyncOperation Operation, WearWithLaundrySnapshot Payload)>();
        foreach (var operation in laundry)
        {
            WearWithLaundrySnapshot? payload;
            try { payload = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(operation.PayloadJson, JsonSerializerOptions.Web); }
            catch (JsonException error) { throw new InvalidDataException("El grupo de lavado no es válido; los datos locales se conservan.", error); }
            if (payload is null || payload.GroupId == Guid.Empty || payload.GroupOperationIds is null)
                throw InvalidResponse();
            groups.Add((operation, payload));
        }

        foreach (var group in groups.GroupBy(g => g.Payload.GroupId))
        {
            var members = group.ToArray();
            var payload = members[0].Payload;
            var ids = payload.GroupOperationIds.ToHashSet();
            if (!requireAllGroups && !members.Any(m => byOperation.Contains(m.Operation.OperationId)) &&
                !ids.Any(byOperation.Contains)) continue;
            if (ids.Count is < 1 or > 100 || ids.Contains(Guid.Empty) || ids.Count != payload.GroupOperationIds.Count ||
                members.Length != ids.Count || !ids.SetEquals(members.Select(m => m.Operation.OperationId)) ||
                members.Any(m => !m.Payload.GroupOperationIds.SequenceEqual(payload.GroupOperationIds) ||
                    m.Payload.StartedAtUtc != payload.StartedAtUtc || m.Payload.AvailableAtUtc != payload.AvailableAtUtc))
                throw InvalidResponse();

            var groupReceipts = new List<SyncOperationReceipt>();
            foreach (var id in ids)
            {
                var matching = byOperation[id].ToArray();
                if (matching.Length != 1) throw InvalidResponse();
                groupReceipts.Add(matching[0]);
            }

            // Applied and AlreadyApplied are both successful replay evidence. A
            // rejection must instead cover the entire group with the same reason.
            var successful = groupReceipts.All(r =>
                r.Status is SyncApplyStatus.Applied or SyncApplyStatus.AlreadyApplied && r.ServerRevision > 0);
            var rejected = groupReceipts.All(r => r.Status == SyncApplyStatus.Rejected && r.ServerRevision == 0 &&
                string.Equals(r.Detail, groupReceipts[0].Detail, StringComparison.Ordinal));
            if (!successful && !rejected) throw InvalidResponse();
        }
    }

    private static InvalidDataException InvalidResponse() =>
        new("La respuesta del grupo de lavado está incompleta o es contradictoria; los datos locales se conservan.");
}
