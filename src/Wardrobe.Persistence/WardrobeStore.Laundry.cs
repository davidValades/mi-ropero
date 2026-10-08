using System.Text.Json;
using Microsoft.Data.Sqlite;
using Wardrobe.Domain;
using Wardrobe.Persistence.Sync;

namespace Wardrobe.Persistence;

public sealed partial class WardrobeStore
{
    private static string? SerializeLaundry(LaundryHold? hold) =>
        hold is null ? null : JsonSerializer.Serialize(hold, CatalogSnapshotMapper.JsonOptions);

    private static LaundryHold? ReadLaundry(SqliteDataReader reader)
    {
        var ordinal = reader.GetOrdinal("laundry_json");
        return reader.IsDBNull(ordinal) ? null :
            JsonSerializer.Deserialize<LaundryHold>(reader.GetString(ordinal), CatalogSnapshotMapper.JsonOptions);
    }
}
