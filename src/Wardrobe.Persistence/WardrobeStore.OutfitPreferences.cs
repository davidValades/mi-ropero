using Microsoft.Data.Sqlite;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Persistence.Sync;

namespace Wardrobe.Persistence;

public sealed partial class WardrobeStore
{
    private static void InitializeOutfitPreferences(SqliteConnection db)
    {
        using var command = db.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS outfit_preferences (key TEXT PRIMARY KEY, payload_json TEXT NOT NULL, version INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS outfit_preference_catalog (id INTEGER PRIMARY KEY CHECK(id=1), revision INTEGER NOT NULL);
            """;
        command.ExecuteNonQuery();
    }

    public bool IsOutfitPreferenceCatalogInitialized
    {
        get { using var db = OpenConnection(); using var command = db.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM outfit_preference_catalog"; return (long)command.ExecuteScalar()! > 0; }
    }

    public IReadOnlyList<OutfitPreferenceSnapshot> GetOutfitPreferences()
    {
        using var db = OpenConnection(); using var tx = db.BeginTransaction();
        var values = ReadOutfitPreferences(db, tx);
        foreach (var pending in LocalSyncJournal.GetPending(db, tx, includeAcknowledged: true))
            if (pending.Operation.EntityKind == SyncEntityKind.OutfitPreference)
            {
                var value = CatalogSnapshotMapper.Deserialize<OutfitPreferenceSnapshot>(pending.Operation.PayloadJson);
                values[value.Key] = value;
            }
        tx.Commit();
        return Array.AsReadOnly(values.Values.OrderBy(v => v.Key, StringComparer.Ordinal).ToArray());
    }

    public void SetOutfitPreference(IReadOnlyList<string> itemIds, OutfitPreferenceValue? value)
    {
        if (value is { } reaction && !Enum.IsDefined(reaction)) throw new ArgumentOutOfRangeException(nameof(value));
        var key = OutfitPreferenceKey.Create(itemIds);
        if (itemIds.Count > 12) throw new ArgumentException("Demasiadas prendas.", nameof(itemIds));
        var ids = itemIds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        using var db = OpenConnection(); using var tx = db.BeginTransaction();
        foreach (var id in ids)
            if (LoadItem(db, tx, id, includeDeleted: value is null) is null) throw new ArgumentException("La prenda no está disponible.");
        var previous = LocalSyncJournal.GetPending(db, tx, includeAcknowledged: true)
            .LastOrDefault(p => p.Operation.EntityKind == SyncEntityKind.OutfitPreference && p.Operation.EntityId == key);
        var version = previous is null ? LocalSyncJournal.GetEntityVersion(db, tx, SyncEntityKind.OutfitPreference, key)
            : previous.Operation.BaseVersion + 1;
        AppendLocalMutation(db, tx, SyncEntityKind.OutfitPreference, key,
            value is null ? SyncOperationKind.Delete : SyncOperationKind.Upsert,
            v => CatalogSnapshotMapper.Serialize(new OutfitPreferenceSnapshot(key, Array.AsReadOnly(ids), value, value is null, v)),
            plannedBaseVersion: version);
        tx.Commit();
    }

    public void ApplyOutfitPreferenceCatalog(OutfitPreferenceCatalogSnapshot catalog)
    {
        if (catalog.Revision < 0) throw new ArgumentException("Revisión no válida.");
        using var db = OpenConnection(); using var tx = db.BeginTransaction();
        foreach (var value in catalog.Preferences)
        {
            WriteOutfitPreference(db, tx, value, refreshIntensity: true);
            LocalSyncJournal.SetEntityVersion(db, tx, SyncEntityKind.OutfitPreference, value.Key, value.Version);
        }
        using var command = db.CreateCommand(); command.Transaction = tx;
        command.CommandText = "INSERT INTO outfit_preference_catalog VALUES(1,$revision) ON CONFLICT(id) DO UPDATE SET revision=MAX(revision,excluded.revision)";
        AddParameter(command, "$revision", catalog.Revision); command.ExecuteNonQuery(); tx.Commit();
    }

    private static Dictionary<string, OutfitPreferenceSnapshot> ReadOutfitPreferences(SqliteConnection db, SqliteTransaction tx)
    {
        using var command = db.CreateCommand(); command.Transaction = tx;
        command.CommandText = "SELECT payload_json FROM outfit_preferences ORDER BY key";
        using var reader = command.ExecuteReader(); var values = new Dictionary<string, OutfitPreferenceSnapshot>(StringComparer.Ordinal);
        while (reader.Read()) { var value = CatalogSnapshotMapper.Deserialize<OutfitPreferenceSnapshot>(reader.GetString(0)); values.Add(value.Key, value); }
        return values;
    }

    private static void WriteOutfitPreference(SqliteConnection db, SqliteTransaction tx, OutfitPreferenceSnapshot value, bool refreshIntensity = false)
    {
        if (value.Version < 0 || OutfitPreferenceKey.Create(value.ItemIds) != value.Key ||
            (value.IsDeleted ? value.Value is not null : value.Value is null || !Enum.IsDefined(value.Value.Value)) ||
            value.IsSuperLike && (value.IsDeleted || value.Value != OutfitPreferenceValue.Like))
            throw new ArgumentException("Preferencia no válida.");
        using var command = db.CreateCommand(); command.Transaction = tx;
        command.CommandText = """
            INSERT INTO outfit_preferences(key,payload_json,version) VALUES($key,$payload,$version)
            ON CONFLICT(key) DO UPDATE SET payload_json=excluded.payload_json,version=excluded.version
            WHERE excluded.version > outfit_preferences.version OR
                ($refresh=1 AND excluded.version=outfit_preferences.version AND
                json_extract(excluded.payload_json,'$.value') IS json_extract(outfit_preferences.payload_json,'$.value') AND
                json_extract(excluded.payload_json,'$.isDeleted') IS json_extract(outfit_preferences.payload_json,'$.isDeleted'))
            """;
        AddParameter(command, "$key", value.Key); AddParameter(command, "$payload", CatalogSnapshotMapper.Serialize(value));
        AddParameter(command, "$version", value.Version); AddParameter(command, "$refresh", refreshIntensity ? 1 : 0); command.ExecuteNonQuery();
    }

    private static void ApplyRemoteOutfitPreference(SqliteConnection db, SqliteTransaction tx, SyncChange change)
    {
        var value = CatalogSnapshotMapper.Deserialize<OutfitPreferenceSnapshot>(change.PayloadJson);
        EnsureEntityId(change.EntityId, value.Key);
        WriteOutfitPreference(db, tx, value with { Version = change.EntityVersion });
        LocalSyncJournal.SetEntityVersion(db, tx, SyncEntityKind.OutfitPreference, value.Key, change.EntityVersion);
        // A confirmed later decision supersedes earlier reactions to this exact combination.
        // Without its acknowledgement, retain pending changes for review; never discard later edits.
        using var command = db.CreateCommand(); command.Transaction = tx;
        command.CommandText = """
            DELETE FROM sync_outbox WHERE entity_kind=$kind AND entity_id=$key AND queue_order <= (
                SELECT MAX(queue_order) FROM sync_outbox
                WHERE entity_kind=$kind AND entity_id=$key AND acknowledged_revision=$revision)
            """;
        AddParameter(command, "$kind", (int)SyncEntityKind.OutfitPreference); AddParameter(command, "$key", value.Key);
        AddParameter(command, "$revision", change.ServerRevision); command.ExecuteNonQuery();
    }
}
