using Wardrobe.Contracts;
using Wardrobe.Persistence.Sync;

namespace Wardrobe.Persistence;

public sealed partial class WardrobeStore
{
    public HashSet<string> GetFavoriteItemIds()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT f.item_id FROM item_favorites f
            JOIN clothing_items c ON c.id = f.item_id
            WHERE c.deleted_at IS NULL;
            """;
        using var reader = command.ExecuteReader();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        while (reader.Read()) ids.Add(reader.GetString(0));
        return ids;
    }

    public void SetItemFavorite(string itemId, bool favorite)
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        if (!favorite)
        {
            using var remove = connection.CreateCommand();
            remove.Transaction = transaction;
            remove.CommandText = "DELETE FROM item_favorites WHERE item_id = $id;";
            AddParameter(remove, "$id", itemId);
            if (remove.ExecuteNonQuery() == 0) return;
            AppendLocalMutation(
                connection,
                transaction,
                SyncEntityKind.Favorite,
                itemId,
                SyncOperationKind.Delete,
                version => CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToFavorite(itemId, false, version)));
            transaction.Commit();
            return;
        }

        using (var check = connection.CreateCommand())
        {
            check.Transaction = transaction;
            check.CommandText = "SELECT COUNT(*) FROM clothing_items WHERE id = $id AND deleted_at IS NULL;";
            AddParameter(check, "$id", itemId);
            if (Convert.ToInt32(check.ExecuteScalar()) != 1)
                throw new InvalidOperationException("La prenda ya no está en el armario.");
        }
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO item_favorites(item_id) VALUES ($id) ON CONFLICT(item_id) DO NOTHING;";
        AddParameter(command, "$id", itemId);
        if (command.ExecuteNonQuery() == 0) return;
        AppendLocalMutation(
            connection,
            transaction,
            SyncEntityKind.Favorite,
            itemId,
            SyncOperationKind.Upsert,
            version => CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToFavorite(itemId, true, version)));
        transaction.Commit();
    }
}
