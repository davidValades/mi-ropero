using System.Globalization;
using Microsoft.Data.Sqlite;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Persistence.Sync;

namespace Wardrobe.Persistence;

public sealed partial class WardrobeStore
{
    private static void InitializeFeatures(SqliteConnection connection)
    {
        using var transaction = connection.BeginTransaction();
        var columns = new HashSet<string>();
        using (var inspect = connection.CreateCommand())
        {
            inspect.Transaction = transaction;
            inspect.CommandText = "PRAGMA table_info(clothing_items);";
            using var reader = inspect.ExecuteReader();
            while (reader.Read()) columns.Add(reader.GetString(1));
        }
        foreach (var (name, definition) in new[] {
            ("availability", "INTEGER NOT NULL DEFAULT 0"),
            ("sleeve_length", "INTEGER NOT NULL DEFAULT 0"), ("deleted_at", "TEXT NULL"),
            ("primary_color", "INTEGER NULL"), ("secondary_colors", "TEXT NULL"), ("fit", "TEXT NULL"),
            ("style_profile", "INTEGER NOT NULL DEFAULT 0"),
            ("laundry_json", "TEXT NULL") })
        {
            if (columns.Contains(name)) continue;
            using var alter = connection.CreateCommand();
            alter.Transaction = transaction;
            alter.CommandText = $"ALTER TABLE clothing_items ADD COLUMN {name} {definition};";
            alter.ExecuteNonQuery();
        }
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS item_favorites (
                item_id TEXT NOT NULL PRIMARY KEY REFERENCES clothing_items(id) ON DELETE CASCADE);
            CREATE TABLE IF NOT EXISTS wear_history (
                item_id TEXT NOT NULL REFERENCES clothing_items(id) ON DELETE CASCADE,
                worn_date TEXT NOT NULL, PRIMARY KEY(item_id, worn_date));
            CREATE TABLE IF NOT EXISTS outfits (id TEXT PRIMARY KEY, name TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS outfit_items (
                outfit_id TEXT NOT NULL REFERENCES outfits(id) ON DELETE CASCADE,
                item_id TEXT NOT NULL REFERENCES clothing_items(id) ON DELETE CASCADE,
                position INTEGER NOT NULL, PRIMARY KEY(outfit_id, item_id));
            """;
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    public bool Trash(string id) => SetTrash(id, true);
    public bool Restore(string id) => SetTrash(id, false);

    private bool SetTrash(string id, bool trashed)
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        var changedAtUtc = DateTimeOffset.UtcNow;
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = trashed
            ? "UPDATE clothing_items SET deleted_at = $date WHERE id = $id AND deleted_at IS NULL;"
            : "UPDATE clothing_items SET deleted_at = NULL WHERE id = $id AND deleted_at IS NOT NULL;";
        command.Parameters.AddWithValue("$id", id);
        if (trashed) command.Parameters.AddWithValue("$date", changedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        if (command.ExecuteNonQuery() == 0) return false;

        var item = LoadItem(connection, transaction, id, includeDeleted: true)
            ?? throw new InvalidOperationException("La prenda actualizada no se encuentra en el catálogo.");
        DateTimeOffset? deletedAtUtc = trashed ? changedAtUtc : null;
        AppendLocalMutation(
            connection,
            transaction,
            SyncEntityKind.Garment,
            item.Id,
            trashed ? SyncOperationKind.Delete : SyncOperationKind.Restore,
            version => CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToGarment(item, trashed, deletedAtUtc, version)),
            CatalogSnapshotMapper.PhotoRelativePaths(item));
        transaction.Commit();
        return true;
    }

    public IReadOnlyList<ClothingItem> GetTrash()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM clothing_items WHERE deleted_at IS NOT NULL ORDER BY deleted_at DESC, id;";
        using var reader = command.ExecuteReader();
        var items = new List<ClothingItem>();
        while (reader.Read()) items.Add(ReadItem(reader));
        reader.Close();
        foreach (var item in items) LoadPhotos(connection, item);
        return items;
    }

    public bool RecordWear(string itemId, DateOnly day)
    {
        if (day > DateOnly.FromDateTime(DateTime.Today)) throw new ArgumentException("No se pueden registrar usos futuros.");
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT OR IGNORE INTO wear_history(item_id, worn_date)
            SELECT id, $date FROM clothing_items WHERE id = $id AND deleted_at IS NULL AND availability = 0;
            """;
        command.Parameters.AddWithValue("$id", itemId);
        command.Parameters.AddWithValue("$date", day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        if (command.ExecuteNonQuery() == 0) return false;
        var wear = new WearEntry(itemId, day);
        AppendLocalMutation(
            connection,
            transaction,
            SyncEntityKind.Wear,
            WearEntityId(wear),
            SyncOperationKind.Upsert,
            version => CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToWear(wear, false, version)));
        transaction.Commit();
        return true;
    }

    public bool RemoveWear(string itemId, DateOnly day)
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM wear_history WHERE item_id = $id AND worn_date = $date;";
        command.Parameters.AddWithValue("$id", itemId);
        command.Parameters.AddWithValue("$date", day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        if (command.ExecuteNonQuery() == 0) return false;
        var wear = new WearEntry(itemId, day);
        AppendLocalMutation(
            connection,
            transaction,
            SyncEntityKind.Wear,
            WearEntityId(wear),
            SyncOperationKind.Delete,
            version => CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToWear(wear, true, version)));
        transaction.Commit();
        return true;
    }

    public int RecordOutfitWear(string outfitId, DateOnly day)
    {
        if (day > DateOnly.FromDateTime(DateTime.Today)) throw new ArgumentException("No se pueden registrar usos futuros.");
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        using (var check = connection.CreateCommand())
        {
            check.Transaction = transaction;
            check.CommandText = """
                SELECT COUNT(*), COALESCE(SUM(CASE WHEN c.deleted_at IS NULL AND c.availability = 0 THEN 1 ELSE 0 END),0)
                FROM outfit_items oi JOIN clothing_items c ON c.id = oi.item_id WHERE oi.outfit_id = $id;
                """;
            check.Parameters.AddWithValue("$id", outfitId);
            using var reader = check.ExecuteReader();
            reader.Read();
            if (reader.GetInt32(0) == 0 || reader.GetInt32(0) != reader.GetInt32(1))
                throw new InvalidOperationException("El conjunto no existe o tiene prendas no disponibles.");
        }
        var worn = new List<WearEntry>();
        using (var items = connection.CreateCommand())
        {
            items.Transaction = transaction;
            items.CommandText = "SELECT item_id FROM outfit_items WHERE outfit_id = $id ORDER BY position;";
            items.Parameters.AddWithValue("$id", outfitId);
            using var rows = items.ExecuteReader();
            while (rows.Read()) worn.Add(new WearEntry(rows.GetString(0), day));
        }

        var count = 0;
        foreach (var wear in worn)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "INSERT OR IGNORE INTO wear_history(item_id,worn_date) VALUES ($id,$date);";
            command.Parameters.AddWithValue("$id", wear.ItemId);
            command.Parameters.AddWithValue("$date", wear.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            if (command.ExecuteNonQuery() == 0) continue;
            count++;
            AppendLocalMutation(
                connection,
                transaction,
                SyncEntityKind.Wear,
                WearEntityId(wear),
                SyncOperationKind.Upsert,
                version => CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToWear(wear, false, version)));
        }
        transaction.Commit();
        return count;
    }

    public IReadOnlyList<WearEntry> GetWearHistory()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT item_id, worn_date FROM wear_history ORDER BY worn_date DESC, item_id;";
        using var reader = command.ExecuteReader();
        var result = new List<WearEntry>();
        while (reader.Read()) result.Add(new WearEntry(reader.GetString(0), DateOnly.ParseExact(reader.GetString(1), "yyyy-MM-dd", CultureInfo.InvariantCulture)));
        return result;
    }

    public WearStats GetWearStats(ClothingItem item)
    {
        var history = GetWearHistory().Where(h => h.ItemId == item.Id).ToArray();
        return new WearStats(history.Length, history.Length == 0 ? null : history[0].Date,
            history.Length == 0 || item.Price is null ? null : item.Price / history.Length);
    }

    public string SaveOutfit(string name, IEnumerable<string> itemIds)
        => WriteOutfit(name, itemIds, Guid.NewGuid().ToString("N"), false);

    public void RestoreOutfit(SavedOutfit outfit) => WriteOutfit(outfit.Name, outfit.ItemIds, outfit.Id, true);

    private string WriteOutfit(string name, IEnumerable<string> itemIds, string id, bool includeDeleted)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100)
            throw new ArgumentException("Escribe un nombre de entre 1 y 100 caracteres.");
        var ids = itemIds.Distinct(StringComparer.Ordinal).ToArray();
        if (ids.Length == 0) throw new ArgumentException("El conjunto necesita al menos una prenda.");
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        foreach (var itemId in ids)
        {
            using var exists = connection.CreateCommand();
            exists.Transaction = transaction;
            exists.CommandText = "SELECT COUNT(*) FROM clothing_items WHERE id = $id AND ($include = 1 OR deleted_at IS NULL);";
            exists.Parameters.AddWithValue("$id", itemId);
            exists.Parameters.AddWithValue("$include", includeDeleted ? 1 : 0);
            if (Convert.ToInt32(exists.ExecuteScalar()) != 1) throw new InvalidOperationException("Una prenda ya no está en el armario.");
        }
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO outfits(id, name) VALUES ($id, $name);";
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$name", name.Trim());
            command.ExecuteNonQuery();
        }
        for (var index = 0; index < ids.Length; index++)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO outfit_items(outfit_id,item_id,position) VALUES ($outfit,$item,$position);";
            command.Parameters.AddWithValue("$outfit", id);
            command.Parameters.AddWithValue("$item", ids[index]);
            command.Parameters.AddWithValue("$position", index);
            command.ExecuteNonQuery();
        }
        var outfit = new SavedOutfit(id, name.Trim(), ids);
        AppendLocalMutation(
            connection,
            transaction,
            SyncEntityKind.Outfit,
            outfit.Id,
            includeDeleted ? SyncOperationKind.Restore : SyncOperationKind.Upsert,
            version => CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToOutfit(outfit, false, version)));
        transaction.Commit();
        return id;
    }

    public IReadOnlyList<SavedOutfit> GetOutfits()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, name FROM outfits ORDER BY rowid DESC;";
        using var reader = command.ExecuteReader();
        var names = new List<(string Id, string Name)>();
        while (reader.Read()) names.Add((reader.GetString(0), reader.GetString(1)));
        reader.Close();
        return names.Select(n =>
        {
            using var items = connection.CreateCommand();
            items.CommandText = "SELECT item_id FROM outfit_items WHERE outfit_id = $id ORDER BY position;";
            items.Parameters.AddWithValue("$id", n.Id);
            using var rows = items.ExecuteReader();
            var ids = new List<string>();
            while (rows.Read()) ids.Add(rows.GetString(0));
            return new SavedOutfit(n.Id, n.Name, ids);
        }).ToList();
    }

    public bool DeleteOutfit(string id)
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        var outfit = LoadOutfit(connection, transaction, id);
        if (outfit is null) return false;
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM outfits WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        if (command.ExecuteNonQuery() == 0) return false;
        AppendLocalMutation(
            connection,
            transaction,
            SyncEntityKind.Outfit,
            outfit.Id,
            SyncOperationKind.Delete,
            version => CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToOutfit(outfit, true, version)));
        transaction.Commit();
        return true;
    }

    public void CreateSnapshot(string destination)
    {
        if (File.Exists(destination)) throw new IOException("La copia de destino ya existe.");
        using var source = OpenConnection();
        using var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = destination, Pooling = false }.ToString());
        target.Open();
        source.BackupDatabase(target);
    }

    public string? GetInitialMigrationBackupPath()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT backup_path FROM sync_initial_migration WHERE id = 1;";
        return command.ExecuteScalar() as string;
    }

    public Task EnqueueCompleteLocalSnapshotAsync(CancellationToken cancellationToken, string? migrationBackupPath = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        if (migrationBackupPath is not null)
        {
            using var checkpoint = connection.CreateCommand();
            checkpoint.Transaction = transaction;
            checkpoint.CommandText = "SELECT backup_path FROM sync_initial_migration WHERE id = 1;";
            if (checkpoint.ExecuteScalar() is string) return Task.CompletedTask;
        }
        var latestPending = LocalSyncJournal.GetPending(connection, transaction)
            .GroupBy(entry => (entry.Operation.EntityKind, entry.Operation.EntityId))
            .ToDictionary(group => group.Key, group => group.Last().Operation);
        void AppendSnapshotMutation(SqliteConnection db, SqliteTransaction tx, SyncEntityKind entityKind,
            string entityId, SyncOperationKind kind, Func<long, string> payloadForVersion, IReadOnlyList<string>? photos = null)
        {
            if (latestPending.TryGetValue((entityKind, entityId), out var pending) &&
                pending.Kind == kind && pending.PayloadJson == payloadForVersion(pending.BaseVersion)) return;
            AppendLocalMutation(db, tx, entityKind, entityId, kind, payloadForVersion, photos);
        }
        foreach (var item in LoadAllItems(connection, transaction))
        {
            var deletedAtUtc = GetDeletedAtUtc(connection, transaction, item.Id);
            var isDeleted = deletedAtUtc is not null;
            AppendSnapshotMutation(
                connection,
                transaction,
                SyncEntityKind.Garment,
                item.Id,
                isDeleted ? SyncOperationKind.Delete : SyncOperationKind.Upsert,
                version => CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToGarment(item, isDeleted, deletedAtUtc, version)),
                CatalogSnapshotMapper.PhotoRelativePaths(item));
        }

        using (var favorites = connection.CreateCommand())
        {
            favorites.Transaction = transaction;
            favorites.CommandText = "SELECT item_id FROM item_favorites ORDER BY item_id;";
            using var rows = favorites.ExecuteReader();
            var ids = new List<string>();
            while (rows.Read()) ids.Add(rows.GetString(0));
            foreach (var itemId in ids)
            {
                AppendSnapshotMutation(
                    connection,
                    transaction,
                    SyncEntityKind.Favorite,
                    itemId,
                    SyncOperationKind.Upsert,
                    version => CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToFavorite(itemId, true, version)));
            }
        }

        var outfitIds = new List<string>();
        using (var outfits = connection.CreateCommand())
        {
            outfits.Transaction = transaction;
            outfits.CommandText = "SELECT id FROM outfits ORDER BY id;";
            using var rows = outfits.ExecuteReader();
            while (rows.Read()) outfitIds.Add(rows.GetString(0));
        }
        foreach (var outfitId in outfitIds)
        {
            var outfit = LoadOutfit(connection, transaction, outfitId)
                ?? throw new InvalidOperationException("No se pudo leer un conjunto local para migrarlo.");
            AppendSnapshotMutation(
                connection,
                transaction,
                SyncEntityKind.Outfit,
                outfit.Id,
                SyncOperationKind.Upsert,
                version => CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToOutfit(outfit, false, version)));
        }

        using (var wears = connection.CreateCommand())
        {
            wears.Transaction = transaction;
            wears.CommandText = "SELECT item_id, worn_date FROM wear_history ORDER BY item_id, worn_date;";
            using var rows = wears.ExecuteReader();
            var entries = new List<WearEntry>();
            while (rows.Read())
            {
                entries.Add(new WearEntry(
                    rows.GetString(0),
                    DateOnly.ParseExact(rows.GetString(1), "yyyy-MM-dd", CultureInfo.InvariantCulture)));
            }
            foreach (var wear in entries)
            {
                AppendSnapshotMutation(
                    connection,
                    transaction,
                    SyncEntityKind.Wear,
                    WearEntityId(wear),
                    SyncOperationKind.Upsert,
                    version => CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToWear(wear, false, version)));
            }
        }

        if (migrationBackupPath is not null)
        {
            using var checkpoint = connection.CreateCommand();
            checkpoint.Transaction = transaction;
            checkpoint.CommandText = "INSERT INTO sync_initial_migration(id, backup_path) VALUES (1, $backup);";
            checkpoint.Parameters.AddWithValue("$backup", migrationBackupPath);
            checkpoint.ExecuteNonQuery();
        }
        transaction.Commit();
        return Task.CompletedTask;
    }

    public Task EnqueueGarmentMediaRepairAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        // Fresh identities are essential: an accepted operation is immutable on the server,
        // even if its acknowledgement was lost. Only garments are republished, not outfits.
        foreach (var item in LoadAllItems(connection, transaction))
        {
            var deletedAtUtc = GetDeletedAtUtc(connection, transaction, item.Id);
            var isDeleted = deletedAtUtc is not null;
            AppendLocalMutation(connection, transaction, SyncEntityKind.Garment, item.Id,
                isDeleted ? SyncOperationKind.Delete : SyncOperationKind.Upsert,
                version => CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToGarment(item, isDeleted, deletedAtUtc, version)),
                CatalogSnapshotMapper.PhotoRelativePaths(item));
        }
        transaction.Commit();
        return Task.CompletedTask;
    }

    public Task MarkMigrationCompletedAsync(DateTimeOffset completedAtUtc, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE sync_state SET migration_completed_at = $completed_at WHERE id = 1;";
        command.Parameters.AddWithValue("$completed_at", completedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
        transaction.Commit();
        return Task.CompletedTask;
    }

    public bool RestoreSyncConflict(long serverRevision)
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        var conflict = LocalSyncJournal.GetConflict(connection, transaction, serverRevision);
        if (conflict is null) return false;

        switch (conflict.EntityKind)
        {
            case SyncEntityKind.Garment:
            {
                var snapshot = CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(conflict.ReplacedPayloadJson);
                EnsureEntityId(conflict.EntityId, snapshot.Id);
                var item = CatalogSnapshotMapper.ToClothingItem(snapshot);
                WriteItem(connection, transaction, item);
                SetDeletedAtUtc(connection, transaction, item.Id, snapshot.IsDeleted ? snapshot.DeletedAtUtc ?? DateTimeOffset.UtcNow : null);
                AppendLocalMutation(
                    connection,
                    transaction,
                    SyncEntityKind.Garment,
                    item.Id,
                    snapshot.IsDeleted ? SyncOperationKind.Delete : SyncOperationKind.Upsert,
                    version => CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToGarment(
                        item,
                        snapshot.IsDeleted,
                        snapshot.IsDeleted ? snapshot.DeletedAtUtc : null,
                        version)),
                    CatalogSnapshotMapper.PhotoRelativePaths(item));
                break;
            }
            case SyncEntityKind.Outfit:
            {
                var snapshot = CatalogSnapshotMapper.Deserialize<OutfitSnapshot>(conflict.ReplacedPayloadJson);
                EnsureEntityId(conflict.EntityId, snapshot.Id);
                if (snapshot.IsDeleted)
                    DeleteRemoteOutfit(connection, transaction, snapshot.Id);
                else
                    WriteRemoteOutfit(connection, transaction, snapshot);
                AppendLocalMutation(
                    connection,
                    transaction,
                    SyncEntityKind.Outfit,
                    snapshot.Id,
                    snapshot.IsDeleted ? SyncOperationKind.Delete : SyncOperationKind.Upsert,
                    version => CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToOutfit(
                        new SavedOutfit(snapshot.Id, snapshot.Name, snapshot.ItemIds),
                        snapshot.IsDeleted,
                        version)));
                break;
            }
            case SyncEntityKind.Favorite:
            {
                var snapshot = CatalogSnapshotMapper.Deserialize<FavoriteSnapshot>(conflict.ReplacedPayloadJson);
                EnsureEntityId(conflict.EntityId, snapshot.ItemId);
                ApplyRemoteFavorite(connection, transaction, snapshot, snapshot.IsFavorite ? SyncOperationKind.Upsert : SyncOperationKind.Delete);
                AppendLocalMutation(
                    connection,
                    transaction,
                    SyncEntityKind.Favorite,
                    snapshot.ItemId,
                    snapshot.IsFavorite ? SyncOperationKind.Upsert : SyncOperationKind.Delete,
                    version => CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToFavorite(snapshot.ItemId, snapshot.IsFavorite, version)));
                break;
            }
            case SyncEntityKind.Wear:
            {
                var snapshot = CatalogSnapshotMapper.Deserialize<WearSnapshot>(conflict.ReplacedPayloadJson);
                EnsureEntityId(conflict.EntityId, WearEntityId(new WearEntry(snapshot.ItemId, snapshot.Date)));
                ApplyRemoteWear(connection, transaction, snapshot, snapshot.IsDeleted ? SyncOperationKind.Delete : SyncOperationKind.Upsert);
                var wear = new WearEntry(snapshot.ItemId, snapshot.Date);
                AppendLocalMutation(
                    connection,
                    transaction,
                    SyncEntityKind.Wear,
                    WearEntityId(wear),
                    snapshot.IsDeleted ? SyncOperationKind.Delete : SyncOperationKind.Upsert,
                    version => CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToWear(wear, snapshot.IsDeleted, version)));
                break;
            }
            default:
                throw new InvalidOperationException("La entidad del conflicto no es compatible.");
        }

        LocalSyncJournal.DeleteConflict(connection, transaction, serverRevision);
        transaction.Commit();
        return true;
    }

    private static void ApplyRemoteChange(SqliteConnection connection, SqliteTransaction transaction, SyncChange change)
    {
        switch (change.EntityKind)
        {
            case SyncEntityKind.Garment:
            {
                var snapshot = CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(change.PayloadJson);
                EnsureEntityId(change.EntityId, snapshot.Id);
                ApplyRemoteGarment(connection, transaction, snapshot, change);
                return;
            }
            case SyncEntityKind.Outfit:
            {
                var snapshot = CatalogSnapshotMapper.Deserialize<OutfitSnapshot>(change.PayloadJson);
                EnsureEntityId(change.EntityId, snapshot.Id);
                if (change.Kind == SyncOperationKind.Delete || snapshot.IsDeleted)
                    DeleteRemoteOutfit(connection, transaction, snapshot.Id);
                else
                    WriteRemoteOutfit(connection, transaction, snapshot);
                return;
            }
            case SyncEntityKind.Favorite:
            {
                var snapshot = CatalogSnapshotMapper.Deserialize<FavoriteSnapshot>(change.PayloadJson);
                EnsureEntityId(change.EntityId, snapshot.ItemId);
                ApplyRemoteFavorite(connection, transaction, snapshot, change.Kind);
                return;
            }
            case SyncEntityKind.Wear:
            {
                var snapshot = CatalogSnapshotMapper.Deserialize<WearSnapshot>(change.PayloadJson);
                EnsureEntityId(change.EntityId, WearEntityId(new WearEntry(snapshot.ItemId, snapshot.Date)));
                ApplyRemoteWear(connection, transaction, snapshot, change.Kind);
                return;
            }
            default:
                throw new InvalidOperationException("La entidad remota no es compatible.");
        }
    }

    private static void ApplyRemoteGarment(
        SqliteConnection connection,
        SqliteTransaction transaction,
        GarmentSnapshot snapshot,
        SyncChange change)
    {
        var isDeleted = change.Kind == SyncOperationKind.Delete || snapshot.IsDeleted;
        var existing = LoadItem(connection, transaction, snapshot.Id, includeDeleted: true);
        if (!isDeleted || snapshot.Photos.Count > 0 || existing is null)
        {
            var item = CatalogSnapshotMapper.ToClothingItem(snapshot);
            WriteItem(connection, transaction, item);
        }

        SetDeletedAtUtc(connection, transaction, snapshot.Id,
            isDeleted ? snapshot.DeletedAtUtc ?? change.AcceptedAtUtc : null);
    }

    private static void ApplyRemoteFavorite(
        SqliteConnection connection,
        SqliteTransaction transaction,
        FavoriteSnapshot snapshot,
        SyncOperationKind kind)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        if (kind == SyncOperationKind.Delete || !snapshot.IsFavorite)
        {
            command.CommandText = "DELETE FROM item_favorites WHERE item_id = $id;";
        }
        else
        {
            command.CommandText = """
                INSERT INTO item_favorites(item_id)
                SELECT id FROM clothing_items WHERE id = $id
                ON CONFLICT(item_id) DO NOTHING;
                """;
        }

        command.Parameters.AddWithValue("$id", snapshot.ItemId);
        command.ExecuteNonQuery();
    }

    private static void ApplyRemoteWear(
        SqliteConnection connection,
        SqliteTransaction transaction,
        WearSnapshot snapshot,
        SyncOperationKind kind)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$id", snapshot.ItemId);
        command.Parameters.AddWithValue("$date", snapshot.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        if (kind == SyncOperationKind.Delete || snapshot.IsDeleted)
        {
            command.CommandText = "DELETE FROM wear_history WHERE item_id = $id AND worn_date = $date;";
        }
        else
        {
            command.CommandText = """
                INSERT OR IGNORE INTO wear_history(item_id, worn_date)
                SELECT id, $date FROM clothing_items WHERE id = $id;
                """;
        }

        command.ExecuteNonQuery();
    }

    private static void WriteRemoteOutfit(SqliteConnection connection, SqliteTransaction transaction, OutfitSnapshot snapshot)
    {
        if (snapshot.ItemIds.Count == 0)
            throw new InvalidOperationException("El conjunto remoto no contiene prendas.");

        foreach (var itemId in snapshot.ItemIds)
        {
            using var exists = connection.CreateCommand();
            exists.Transaction = transaction;
            exists.CommandText = "SELECT COUNT(*) FROM clothing_items WHERE id = $id;";
            exists.Parameters.AddWithValue("$id", itemId);
            if (Convert.ToInt32(exists.ExecuteScalar(), CultureInfo.InvariantCulture) != 1)
                throw new InvalidOperationException("El conjunto remoto hace referencia a una prenda inexistente.");
        }

        DeleteRemoteOutfit(connection, transaction, snapshot.Id);
        using (var outfit = connection.CreateCommand())
        {
            outfit.Transaction = transaction;
            outfit.CommandText = "INSERT INTO outfits(id, name) VALUES ($id, $name);";
            outfit.Parameters.AddWithValue("$id", snapshot.Id);
            outfit.Parameters.AddWithValue("$name", snapshot.Name);
            outfit.ExecuteNonQuery();
        }

        for (var index = 0; index < snapshot.ItemIds.Count; index++)
        {
            using var item = connection.CreateCommand();
            item.Transaction = transaction;
            item.CommandText = "INSERT INTO outfit_items(outfit_id, item_id, position) VALUES ($outfit_id, $item_id, $position);";
            item.Parameters.AddWithValue("$outfit_id", snapshot.Id);
            item.Parameters.AddWithValue("$item_id", snapshot.ItemIds[index]);
            item.Parameters.AddWithValue("$position", index);
            item.ExecuteNonQuery();
        }
    }

    private static void DeleteRemoteOutfit(SqliteConnection connection, SqliteTransaction transaction, string id)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM outfits WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    private static void SetDeletedAtUtc(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string itemId,
        DateTimeOffset? deletedAtUtc)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE clothing_items SET deleted_at = $deleted_at WHERE id = $id;";
        command.Parameters.AddWithValue("$id", itemId);
        command.Parameters.AddWithValue("$deleted_at", deletedAtUtc?.ToString("O", CultureInfo.InvariantCulture) ?? (object)DBNull.Value);
        command.ExecuteNonQuery();
    }

    private static void EnsureEntityId(string expected, string actual)
    {
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
            throw new InvalidOperationException("La instantánea remota no coincide con la entidad solicitada.");
    }

    private static string WearEntityId(WearEntry wear) =>
        $"{wear.ItemId}|{wear.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";

    private static IReadOnlyList<ClothingItem> LoadAllItems(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT * FROM clothing_items ORDER BY id;";
        using var reader = command.ExecuteReader();
        var items = new List<ClothingItem>();
        while (reader.Read()) items.Add(ReadItem(reader));
        reader.Close();
        foreach (var item in items) LoadPhotos(connection, item, transaction);
        return items;
    }

    private static SavedOutfit? LoadOutfit(SqliteConnection connection, SqliteTransaction transaction, string id)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT name FROM outfits WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        var name = command.ExecuteScalar() as string;
        if (name is null) return null;

        using var items = connection.CreateCommand();
        items.Transaction = transaction;
        items.CommandText = "SELECT item_id FROM outfit_items WHERE outfit_id = $id ORDER BY position;";
        items.Parameters.AddWithValue("$id", id);
        using var rows = items.ExecuteReader();
        var itemIds = new List<string>();
        while (rows.Read()) itemIds.Add(rows.GetString(0));
        return new SavedOutfit(id, name, itemIds);
    }
}
