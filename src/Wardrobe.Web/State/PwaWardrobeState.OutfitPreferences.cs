using Wardrobe.Domain;
using Wardrobe.Contracts;
using Wardrobe.Web.Offline;

namespace Wardrobe.Web.State;

public sealed partial class PwaWardrobeState
{
    public async Task SetOutfitPreferenceAsync(IReadOnlyList<string> itemIds, OutfitPreferenceValue? value, CancellationToken ct)
    {
        if (value is { } reaction && !Enum.IsDefined(reaction)) throw new ArgumentOutOfRangeException(nameof(value));
        var key = OutfitPreferenceKey.Create(itemIds);
        if (itemIds.Count > 12) throw new ArgumentException("Demasiadas prendas.", nameof(itemIds));
        var ids = Array.AsReadOnly(itemIds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray());
        var device = RequireDevice(await local.ReadAsync(ct));
        var operationId = Guid.NewGuid();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var current = await local.ReadAsync(ct);
            if (RequireDevice(current) != device) throw new InvalidOperationException("El dispositivo ha cambiado.");
            foreach (var id in ids)
                if (!current.Garments.TryGetValue(id, out var garment) || value is not null && garment.IsDeleted)
                    throw new InvalidOperationException("La prenda ya no está en tu armario.");
            var existing = current.OutfitPreferences.GetValueOrDefault(key);
            if ((existing?.IsDeleted == true ? null : existing?.Value) == value) { Replace(current); return; }
            var pending = current.Outbox.LastOrDefault(o => o.EntityKind == SyncEntityKind.OutfitPreference && o.EntityId == key);
            var version = pending is null ? existing?.Version ?? 0 : pending.BaseVersion + 1;
            var snapshot = new OutfitPreferenceSnapshot(key, ids, value, value is null, version);
            var operation = NewOperation(current, operationId, device, SyncEntityKind.OutfitPreference, key,
                value is null ? SyncOperationKind.Delete : SyncOperationKind.Upsert, version, snapshot);
            var preferences = new Dictionary<string, OutfitPreferenceSnapshot>(current.OutfitPreferences, StringComparer.Ordinal) { [key] = snapshot };
            var next = current with { OutfitPreferences = preferences, Outbox = [.. current.Outbox, operation] };
            if (!await local.TrySaveSnapshotAsync(current, next, ct)) continue;
            Replace(next); return;
        }
        throw new LocalStoreContentionException();
    }
}
