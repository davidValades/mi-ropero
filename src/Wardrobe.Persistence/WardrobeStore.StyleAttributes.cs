using Microsoft.Data.Sqlite;
using Wardrobe.Domain;
using Wardrobe.Persistence.Sync;

namespace Wardrobe.Persistence;

public sealed partial class WardrobeStore
{
    private static void InitializeStyleAttributes(SqliteConnection connection)
    {
        using var inspect = connection.CreateCommand();
        inspect.CommandText = "SELECT COUNT(*) FROM pragma_table_info('clothing_items') WHERE name = 'style_attributes_json'";
        if ((long)inspect.ExecuteScalar()! != 0) return;
        using var alter = connection.CreateCommand();
        alter.CommandText = "ALTER TABLE clothing_items ADD COLUMN style_attributes_json TEXT NULL";
        alter.ExecuteNonQuery();
    }

    private static void WriteStyleAttributes(SqliteConnection connection, SqliteTransaction transaction, ClothingItem item)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE clothing_items SET style_attributes_json = $attributes WHERE id = $id";
        AddParameter(command, "$id", item.Id);
        AddParameter(command, "$attributes", item.StyleAttributes == OutfitStyleAttributes.Unknown
            ? null : CatalogSnapshotMapper.Serialize(item.StyleAttributes));
        command.ExecuteNonQuery();
    }

    private static OutfitStyleAttributes ReadStyleAttributes(SqliteDataReader reader)
    {
        var json = ReadString(reader, "style_attributes_json");
        var attributes = json is null ? OutfitStyleAttributes.Unknown : CatalogSnapshotMapper.Deserialize<OutfitStyleAttributes>(json);
        attributes.Validate();
        return attributes;
    }
}
