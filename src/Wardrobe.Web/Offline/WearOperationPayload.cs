using System.Text.Json;
using Wardrobe.Contracts;

namespace Wardrobe.Web.Offline;

public static class WearOperationPayload
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static WearSnapshot Read(SyncOperationKind kind, string entityId, string payloadJson, long version)
    {
        WearSnapshot wear;
        if (kind == SyncOperationKind.UndoWear)
        {
            var undo = JsonSerializer.Deserialize<WearUndoSnapshot>(payloadJson, Json)
                ?? throw new InvalidDataException("Falta la referencia de Deshacer.");
            if (undo.OriginalOperationId == Guid.Empty) throw new InvalidDataException("Falta la operación original de Deshacer.");
            wear = new(undo.ItemId, undo.Date, true, version);
        }
        else if (kind == SyncOperationKind.WearWithLaundry)
            wear = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(payloadJson, Json)?.Wear
                ?? throw new InvalidDataException("Falta el uso del grupo de lavado.");
        else
            wear = JsonSerializer.Deserialize<WearSnapshot>(payloadJson, Json)
                ?? throw new InvalidDataException("El uso sincronizado no es válido.");
        if (string.IsNullOrWhiteSpace(wear.ItemId) || wear.Date == default || entityId != $"{wear.ItemId}|{wear.Date:yyyy-MM-dd}")
            throw new InvalidDataException("El uso no coincide con su identificador.");
        return wear with { Version = version, IsDeleted = kind is SyncOperationKind.Delete or SyncOperationKind.UndoWear || wear.IsDeleted };
    }
}
