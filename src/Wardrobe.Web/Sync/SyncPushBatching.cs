using System.Text.Json;
using Wardrobe.Contracts;

namespace Wardrobe.Web.Sync;

public static class SyncPushBatching
{
    public static IReadOnlyList<IReadOnlyList<SyncOperation>> Create(IReadOnlyList<SyncOperation> operations)
    {
        var batches = new List<IReadOnlyList<SyncOperation>>();
        var batch = new List<SyncOperation>(); var processed = new HashSet<Guid>();
        foreach (var operation in operations)
        {
            if (!processed.Add(operation.OperationId)) continue;
            var unit = new[] { operation };
            if (operation.Kind == SyncOperationKind.WearWithLaundry)
            {
                var group = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(operation.PayloadJson, JsonSerializerOptions.Web)
                    ?? throw new InvalidDataException("Falta el grupo de lavado.");
                unit = operations.Where(o => o.Kind == SyncOperationKind.WearWithLaundry &&
                    JsonSerializer.Deserialize<WearWithLaundrySnapshot>(o.PayloadJson, JsonSerializerOptions.Web)?.GroupId == group.GroupId).ToArray();
                foreach (var member in unit) processed.Add(member.OperationId);
                if (!group.GroupOperationIds.Order().SequenceEqual(unit.Select(o => o.OperationId).Order()))
                    throw new InvalidDataException("El grupo de lavado está incompleto.");
            }
            if (unit.Length > 100 || Bytes(unit) > 2 * 1024 * 1024)
                throw new InvalidDataException("Una modificación supera el límite de sincronización.");
            if (batch.Count > 0 && (batch.Count + unit.Length > 100 || Bytes(batch.Concat(unit).ToArray()) > 2 * 1024 * 1024))
            { batches.Add(batch.ToArray()); batch.Clear(); }
            batch.AddRange(unit);
        }
        if (batch.Count > 0) batches.Add(batch.ToArray());
        return batches;
    }
    private static int Bytes(IReadOnlyList<SyncOperation> operations) => JsonSerializer.SerializeToUtf8Bytes(
        new SyncPushRequest(operations) { BrandCatalogProtocol = 1, RecommendationProtocol = 2 }, JsonSerializerOptions.Web).Length;
}
