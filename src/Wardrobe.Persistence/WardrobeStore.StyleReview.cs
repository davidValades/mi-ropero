using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Persistence.Sync;

namespace Wardrobe.Persistence;

public enum StyleProfileApplyResult { Applied, AlreadyApplied, Stale, Missing }

public static class StyleReviewFingerprint
{
    public static string For(ClothingItem item) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
        CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToGarment(item, false, null, 0)))));
}

public sealed partial class WardrobeStore
{
    public StyleProfileApplyResult TrySetStyleProfile(string id, string expectedFingerprint, GarmentStyleProfile profile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedFingerprint);
        if (!Enum.IsDefined(profile)) throw new ArgumentOutOfRangeException(nameof(profile));
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        var item = LoadItem(connection, transaction, id, includeDeleted: false);
        if (item is null) return StyleProfileApplyResult.Missing;
        // This is an idempotent no-op, not a confirmation of the rest of the metadata.
        if (item.StyleProfile == profile) return StyleProfileApplyResult.AlreadyApplied;
        if (!string.Equals(StyleReviewFingerprint.For(item), expectedFingerprint, StringComparison.Ordinal)) return StyleProfileApplyResult.Stale;
        item.SetStyleProfile(profile);
        using (var update = connection.CreateCommand())
        {
            update.Transaction = transaction;
            update.CommandText = "UPDATE clothing_items SET style_profile=$profile WHERE id=$id AND deleted_at IS NULL";
            update.Parameters.AddWithValue("$profile", (int)profile); update.Parameters.AddWithValue("$id", id);
            if (update.ExecuteNonQuery() != 1) return StyleProfileApplyResult.Missing;
        }
        AppendLocalMutation(connection, transaction, SyncEntityKind.Garment, id, SyncOperationKind.Upsert,
            version => CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToGarment(item, false, null, version)),
            CatalogSnapshotMapper.PhotoRelativePaths(item));
        transaction.Commit();
        return StyleProfileApplyResult.Applied;
    }

    // SQLite's backup API includes committed WAL data; the source is never migrated.
    public void CreateReadOnlySnapshot(string destination)
    {
        if (!File.Exists(_databasePath)) throw new FileNotFoundException("No existe el catálogo.", _databasePath);
        if (File.Exists(destination)) throw new IOException("La copia de destino ya existe.");
        using var source = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _databasePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        source.Open();
        using var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = destination, Pooling = false }.ToString());
        target.Open(); source.BackupDatabase(target);
    }
}
