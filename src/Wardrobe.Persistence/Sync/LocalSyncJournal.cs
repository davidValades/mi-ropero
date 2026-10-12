using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Wardrobe.Contracts;

namespace Wardrobe.Persistence.Sync;

public static class LocalSyncJournal
{
    public static void Initialize(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        using var transaction = connection.BeginTransaction();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS sync_state (
                    id INTEGER PRIMARY KEY CHECK (id = 1), device_id TEXT NOT NULL,
                    cursor INTEGER NOT NULL DEFAULT 0, migration_completed_at TEXT NULL);
                CREATE TABLE IF NOT EXISTS sync_initial_migration (
                    id INTEGER PRIMARY KEY CHECK (id = 1), backup_path TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS sync_outbox (
                    operation_id TEXT PRIMARY KEY, entity_kind INTEGER NOT NULL, entity_id TEXT NOT NULL,
                    kind INTEGER NOT NULL, base_version INTEGER NOT NULL, client_changed_at TEXT NOT NULL,
                    payload_json TEXT NOT NULL, photo_paths_json TEXT NOT NULL, created_at TEXT NOT NULL,
                    acknowledged_revision INTEGER NULL, queue_order INTEGER NOT NULL DEFAULT 0);
                CREATE TABLE IF NOT EXISTS sync_entity_versions (
                    entity_kind INTEGER NOT NULL, entity_id TEXT NOT NULL, version INTEGER NOT NULL,
                    PRIMARY KEY (entity_kind, entity_id));
                CREATE TABLE IF NOT EXISTS sync_conflicts (
                    server_revision INTEGER PRIMARY KEY, entity_kind INTEGER NOT NULL, entity_id TEXT NOT NULL,
                    replaced_payload_json TEXT NOT NULL, recorded_at TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS usage_receipts (
                    operation_id TEXT PRIMARY KEY, status INTEGER NOT NULL,
                    server_revision INTEGER NOT NULL, detail TEXT NULL);
                """;
            command.ExecuteNonQuery();
        }

        using (var inspect = connection.CreateCommand())
        {
            inspect.Transaction = transaction;
            inspect.CommandText = "SELECT COUNT(*) FROM pragma_table_info('sync_outbox') WHERE name = 'queue_order'";
            if ((long)inspect.ExecuteScalar()! == 0)
            {
                using var upgrade = connection.CreateCommand();
                upgrade.Transaction = transaction;
                // Retain the legacy queue's established order; future appends have
                // durable sequence numbers independent of clock/GUID ordering.
                upgrade.CommandText = """
                    ALTER TABLE sync_outbox ADD COLUMN queue_order INTEGER NOT NULL DEFAULT 0;
                    WITH ordered AS (SELECT operation_id, ROW_NUMBER() OVER(ORDER BY created_at, operation_id) AS position FROM sync_outbox)
                    UPDATE sync_outbox SET queue_order = (SELECT position FROM ordered WHERE ordered.operation_id = sync_outbox.operation_id);
                    """;
                upgrade.ExecuteNonQuery();
            }
        }

        using (var state = connection.CreateCommand())
        {
            state.Transaction = transaction;
            state.CommandText = """
                INSERT INTO sync_state(id, device_id, cursor, migration_completed_at)
                VALUES (1, $device_id, 0, NULL)
                ON CONFLICT(id) DO NOTHING;
                """;
            AddParameter(state, "$device_id", Guid.NewGuid().ToString("D"));
            state.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public static LocalSyncState GetState(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT device_id, cursor, migration_completed_at FROM sync_state WHERE id = 1;";
        using var reader = command.ExecuteReader();
        if (!reader.Read()) throw new InvalidOperationException("El diario de sincronización no está inicializado.");

        var deviceId = Guid.Parse(reader.GetString(0));
        var cursor = reader.GetInt64(1);
        DateTimeOffset? completedAt = reader.IsDBNull(2) ? null : ParseTimestamp(reader.GetString(2));
        reader.Close();

        using var versions = connection.CreateCommand();
        versions.CommandText = "SELECT entity_kind, entity_id, version FROM sync_entity_versions;";
        using var versionRows = versions.ExecuteReader();
        var entityVersions = new Dictionary<(SyncEntityKind Kind, string Id), long>();
        while (versionRows.Read())
        {
            entityVersions[((SyncEntityKind)versionRows.GetInt32(0), versionRows.GetString(1))] = versionRows.GetInt64(2);
        }

        return new LocalSyncState(deviceId, cursor, completedAt, entityVersions);
    }

    public static IReadOnlyList<PendingSyncOperation> GetPending(SqliteConnection connection, SqliteTransaction? transaction = null,
        bool includeAcknowledged = false)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT operation_id, entity_kind, entity_id, kind, base_version, client_changed_at, payload_json, photo_paths_json
            FROM sync_outbox
            WHERE ($include = 1 OR acknowledged_revision IS NULL)
              AND NOT EXISTS(SELECT 1 FROM usage_receipts r WHERE r.operation_id = sync_outbox.operation_id
                AND r.status = 2 AND sync_outbox.kind IN (3,4))
            ORDER BY queue_order, rowid;
            """;
        AddParameter(command, "$include", includeAcknowledged ? 1 : 0);
        using var reader = command.ExecuteReader();
        var pending = new List<PendingSyncOperation>();
        while (reader.Read())
        {
            var paths = JsonSerializer.Deserialize<string[]>(reader.GetString(7), CatalogSnapshotMapper.JsonOptions) ?? [];
            var operation = new SyncOperation(
                Guid.Parse(reader.GetString(0)),
                GetDeviceId(connection, transaction),
                (SyncEntityKind)reader.GetInt32(1),
                reader.GetString(2),
                (SyncOperationKind)reader.GetInt32(3),
                reader.GetInt64(4),
                ParseTimestamp(reader.GetString(5)),
                reader.GetString(6));
            pending.Add(new PendingSyncOperation(operation, paths));
        }

        return pending;
    }

    public static IReadOnlyList<SyncConflict> GetConflicts(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT server_revision, entity_kind, entity_id, replaced_payload_json, recorded_at
            FROM sync_conflicts ORDER BY server_revision DESC;
            """;
        using var reader = command.ExecuteReader();
        var conflicts = new List<SyncConflict>();
        while (reader.Read())
        {
            conflicts.Add(new SyncConflict(
                reader.GetInt64(0),
                (SyncEntityKind)reader.GetInt32(1),
                reader.GetString(2),
                reader.GetString(3),
                ParseTimestamp(reader.GetString(4))));
        }

        return conflicts;
    }

    internal static SyncOperation Append(
        SqliteConnection connection,
        SqliteTransaction transaction,
        SyncEntityKind entityKind,
        string entityId,
        SyncOperationKind kind,
        Func<long, string> payloadForVersion,
        IReadOnlyList<string>? photoRelativePaths,
        Guid? operationId = null,
        long? plannedBaseVersion = null,
        DateTimeOffset? changedAtUtc = null,
        Guid? beforeOperationId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entityId);
        ArgumentNullException.ThrowIfNull(payloadForVersion);

        var baseVersion = plannedBaseVersion ?? GetEntityVersion(connection, transaction, entityKind, entityId);
        var timestamp = changedAtUtc ?? DateTimeOffset.UtcNow;
        var operation = new SyncOperation(
            operationId ?? Guid.NewGuid(),
            GetDeviceId(connection, transaction),
            entityKind,
            entityId,
            kind,
            baseVersion,
            timestamp,
            payloadForVersion(baseVersion));
        var paths = (photoRelativePaths ?? [])
            .Select(CatalogSnapshotMapper.NormalizeRelativePath)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO sync_outbox(
                operation_id, entity_kind, entity_id, kind, base_version, client_changed_at,
                payload_json, photo_paths_json, created_at, acknowledged_revision, queue_order)
            VALUES (
                $operation_id, $entity_kind, $entity_id, $kind, $base_version, $client_changed_at,
                $payload_json, $photo_paths_json, $created_at, NULL, (SELECT COALESCE(MAX(queue_order), 0) + 1 FROM sync_outbox));
            """;
        AddParameter(command, "$operation_id", operation.OperationId.ToString("D"));
        AddParameter(command, "$entity_kind", (int)operation.EntityKind);
        AddParameter(command, "$entity_id", operation.EntityId);
        AddParameter(command, "$kind", (int)operation.Kind);
        AddParameter(command, "$base_version", operation.BaseVersion);
        AddParameter(command, "$client_changed_at", FormatTimestamp(operation.ClientChangedAtUtc));
        AddParameter(command, "$payload_json", operation.PayloadJson);
        AddParameter(command, "$photo_paths_json", JsonSerializer.Serialize(paths, CatalogSnapshotMapper.JsonOptions));
        AddParameter(command, "$created_at", FormatTimestamp(timestamp));
        command.ExecuteNonQuery();
        if (beforeOperationId is { } before)
        {
            using var position = connection.CreateCommand();
            position.Transaction = transaction;
            position.CommandText = "SELECT queue_order FROM sync_outbox WHERE operation_id = $before AND acknowledged_revision IS NULL";
            AddParameter(position, "$before", before.ToString("D"));
            if (position.ExecuteScalar() is long order)
            {
                using var move = connection.CreateCommand();
                move.Transaction = transaction;
                move.CommandText = """
                    UPDATE sync_outbox SET queue_order = queue_order + 1 WHERE queue_order >= $order AND operation_id != $id;
                    UPDATE sync_outbox SET queue_order = $order WHERE operation_id = $id;
                    """;
                AddParameter(move, "$order", order);
                AddParameter(move, "$id", operation.OperationId.ToString("D"));
                move.ExecuteNonQuery();
            }
        }
        return operation;
    }

    internal static void MarkAcknowledged(
        SqliteConnection connection,
        SqliteTransaction transaction,
        IEnumerable<SyncOperationReceipt> receipts)
    {
        foreach (var receipt in receipts)
        {
            if (receipt.Status is not (SyncApplyStatus.Applied or SyncApplyStatus.AlreadyApplied)) continue;
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                UPDATE sync_outbox SET acknowledged_revision = $revision
                WHERE operation_id = $operation_id AND acknowledged_revision IS NULL;
                """;
            AddParameter(command, "$revision", receipt.ServerRevision);
            AddParameter(command, "$operation_id", receipt.OperationId.ToString("D"));
            command.ExecuteNonQuery();
        }
    }

    internal static void ResolveIncomingChange(
        SqliteConnection connection,
        SqliteTransaction transaction,
        SyncChange change)
    {
        var operations = ReadOutboxForEntity(connection, transaction, change.EntityKind, change.EntityId);
        if (operations.Count == 0) return;

        var directlyAcknowledged = operations.FirstOrDefault(operation => operation.AcknowledgedRevision == change.ServerRevision);
        if (directlyAcknowledged is not null)
        {
            DeleteOutboxOperation(connection, transaction, directlyAcknowledged.OperationId);
            return;
        }

        if (operations.Any(operation => operation.AcknowledgedRevision is long revision && revision > change.ServerRevision))
            return;

        var replaced = operations.LastOrDefault(operation => operation.AcknowledgedRevision is null);
        if (replaced is null) return;

        // Usage envelopes are indivisible and carry undo provenance. A remote wear
        // cannot turn one member into a generic, restorable conflict or remove it.
        using (var usage = connection.CreateCommand())
        {
            usage.Transaction = transaction;
            usage.CommandText = """
                SELECT COUNT(*) FROM sync_outbox
                WHERE entity_kind = $kind AND entity_id = $id AND kind IN (3,4);
                """;
            AddParameter(usage, "$kind", (int)change.EntityKind);
            AddParameter(usage, "$id", change.EntityId);
            if ((long)usage.ExecuteScalar()! > 0) return;
        }

        using (var conflict = connection.CreateCommand())
        {
            conflict.Transaction = transaction;
            conflict.CommandText = """
                INSERT INTO sync_conflicts(server_revision, entity_kind, entity_id, replaced_payload_json, recorded_at)
                VALUES ($server_revision, $entity_kind, $entity_id, $payload, $recorded_at)
                ON CONFLICT(server_revision) DO UPDATE SET
                    entity_kind = excluded.entity_kind,
                    entity_id = excluded.entity_id,
                    replaced_payload_json = excluded.replaced_payload_json,
                    recorded_at = excluded.recorded_at;
                """;
            AddParameter(conflict, "$server_revision", change.ServerRevision);
            AddParameter(conflict, "$entity_kind", (int)change.EntityKind);
            AddParameter(conflict, "$entity_id", change.EntityId);
            AddParameter(conflict, "$payload", replaced.PayloadJson);
            AddParameter(conflict, "$recorded_at", FormatTimestamp(DateTimeOffset.UtcNow));
            conflict.ExecuteNonQuery();
        }

        foreach (var operation in operations.Where(operation => operation.AcknowledgedRevision is null))
            DeleteOutboxOperation(connection, transaction, operation.OperationId);
    }

    internal static SyncConflict? GetConflict(SqliteConnection connection, SqliteTransaction transaction, long serverRevision)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT server_revision, entity_kind, entity_id, replaced_payload_json, recorded_at
            FROM sync_conflicts WHERE server_revision = $server_revision;
            """;
        AddParameter(command, "$server_revision", serverRevision);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        return new SyncConflict(
            reader.GetInt64(0),
            (SyncEntityKind)reader.GetInt32(1),
            reader.GetString(2),
            reader.GetString(3),
            ParseTimestamp(reader.GetString(4)));
    }

    internal static void DeleteConflict(SqliteConnection connection, SqliteTransaction transaction, long serverRevision)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM sync_conflicts WHERE server_revision = $server_revision;";
        AddParameter(command, "$server_revision", serverRevision);
        command.ExecuteNonQuery();
    }

    internal static void SetEntityVersion(
        SqliteConnection connection,
        SqliteTransaction transaction,
        SyncEntityKind entityKind,
        string entityId,
        long version)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO sync_entity_versions(entity_kind, entity_id, version)
            VALUES ($entity_kind, $entity_id, $version)
            ON CONFLICT(entity_kind, entity_id) DO UPDATE SET version = MAX(version, excluded.version);
            """;
        AddParameter(command, "$entity_kind", (int)entityKind);
        AddParameter(command, "$entity_id", entityId);
        AddParameter(command, "$version", version);
        command.ExecuteNonQuery();
    }

    internal static void SetCursor(SqliteConnection connection, SqliteTransaction transaction, long cursor)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE sync_state SET cursor = MAX(cursor, $cursor) WHERE id = 1;";
        AddParameter(command, "$cursor", cursor);
        command.ExecuteNonQuery();
    }

    internal static long GetEntityVersion(
        SqliteConnection connection,
        SqliteTransaction transaction,
        SyncEntityKind entityKind,
        string entityId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT version FROM sync_entity_versions WHERE entity_kind = $entity_kind AND entity_id = $entity_id;";
        AddParameter(command, "$entity_kind", (int)entityKind);
        AddParameter(command, "$entity_id", entityId);
        var value = command.ExecuteScalar();
        return value is null or DBNull ? 0 : Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }

    private static Guid GetDeviceId(SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT device_id FROM sync_state WHERE id = 1;";
        return Guid.Parse((string?)command.ExecuteScalar() ?? throw new InvalidOperationException("El diario de sincronización no está inicializado."));
    }

    private static IReadOnlyList<OutboxRecord> ReadOutboxForEntity(
        SqliteConnection connection,
        SqliteTransaction transaction,
        SyncEntityKind entityKind,
        string entityId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT operation_id, payload_json, created_at, acknowledged_revision
            FROM sync_outbox
            WHERE entity_kind = $entity_kind AND entity_id = $entity_id
            ORDER BY queue_order, rowid;
            """;
        AddParameter(command, "$entity_kind", (int)entityKind);
        AddParameter(command, "$entity_id", entityId);
        using var reader = command.ExecuteReader();
        var operations = new List<OutboxRecord>();
        while (reader.Read())
        {
            operations.Add(new OutboxRecord(
                reader.GetString(0),
                reader.GetString(1),
                ParseTimestamp(reader.GetString(2)),
                reader.IsDBNull(3) ? null : reader.GetInt64(3)));
        }

        return operations;
    }

    private static void DeleteOutboxOperation(SqliteConnection connection, SqliteTransaction transaction, string operationId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM sync_outbox WHERE operation_id = $operation_id;";
        AddParameter(command, "$operation_id", operationId);
        command.ExecuteNonQuery();
    }

    private static DateTimeOffset ParseTimestamp(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static string FormatTimestamp(DateTimeOffset value) => value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static void AddParameter(SqliteCommand command, string name, object? value) =>
        command.Parameters.AddWithValue(name, value ?? DBNull.Value);

    private sealed record OutboxRecord(string OperationId, string PayloadJson, DateTimeOffset CreatedAtUtc, long? AcknowledgedRevision);
}
