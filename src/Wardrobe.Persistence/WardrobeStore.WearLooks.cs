using System.Globalization;
using Microsoft.Data.Sqlite;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Persistence.Sync;

namespace Wardrobe.Persistence;

public enum WearLookPhase { Pending, AwaitingRevision, NeedsReview, Accepted }
public sealed record WearLookStatus(WearLookSnapshot Look, WearLookPhase Phase,
    IReadOnlyList<Guid> SourceOperationIds, string? RejectionDetail, bool Hidden = false);

public sealed partial class WardrobeStore
{
    private static void InitializeWearLooks(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS wear_looks (
                id TEXT PRIMARY KEY, worn_date TEXT NOT NULL, source_outfit_id TEXT NULL,
                source_outfit_name TEXT NULL, version INTEGER NOT NULL DEFAULT 0,
                is_deleted INTEGER NOT NULL DEFAULT 0, phase INTEGER NOT NULL DEFAULT 0,
                hidden INTEGER NOT NULL DEFAULT 0, rejection_detail TEXT NULL);
            CREATE INDEX IF NOT EXISTS ix_wear_looks_date ON wear_looks(worn_date, id);
            CREATE TABLE IF NOT EXISTS wear_look_items (
                look_id TEXT NOT NULL REFERENCES wear_looks(id) ON DELETE CASCADE,
                item_id TEXT NOT NULL, position INTEGER NOT NULL,
                PRIMARY KEY(look_id, position), UNIQUE(look_id, item_id));
            CREATE TABLE IF NOT EXISTS wear_sources (
                operation_id TEXT PRIMARY KEY, device_id TEXT NOT NULL, entity_id TEXT NOT NULL,
                group_id TEXT NOT NULL, envelope_json TEXT NOT NULL, version INTEGER NOT NULL,
                is_current INTEGER NOT NULL DEFAULT 1, is_undone INTEGER NOT NULL DEFAULT 0,
                accepted_revision INTEGER NULL, undo_operation_id TEXT NULL, undo_revision INTEGER NULL,
                undo_releases_laundry INTEGER NOT NULL DEFAULT 0,
                observed_revision INTEGER NULL,
                rejection_detail TEXT NULL);
            CREATE INDEX IF NOT EXISTS ix_wear_sources_entity ON wear_sources(entity_id);
            """;
        command.ExecuteNonQuery();
    }

    private int RecordUsage(SqliteConnection db, SqliteTransaction tx, IReadOnlyList<string> ids,
        DateOnly day, string? outfitId, string? outfitName, bool strict)
    {
        var now = _timeProvider.GetUtcNow();
        if (day == default || day > DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime))
            throw new ArgumentException("No se pueden registrar usos futuros o sin fecha.");
        if (ids.Count is < 1 or > 100 || ids.Any(string.IsNullOrWhiteSpace) || ids.Distinct(StringComparer.Ordinal).Count() != ids.Count)
            throw new ArgumentException("La selección necesita entre 1 y 100 prendas únicas.");
        var newItems = new List<ClothingItem>();
        foreach (var id in ids)
        {
            var item = LoadItem(db, tx, id, false);
            var already = HasWear(db, tx, id, day);
            if (item is null || !already && LaundryPolicy.EffectiveAvailability(item.Availability, item.Laundry, now) != Availability.Available)
            {
                if (strict) throw new InvalidOperationException("El conjunto tiene prendas no disponibles.");
                return 0;
            }
            if (HasUsageReview(db, tx, id)) throw new InvalidOperationException("Revisa primero los cambios de esta prenda.");
            if (!already) newItems.Add(item);
        }
        if (newItems.Count == 0) return 0;
        EnsureUsagePrerequisites(db, tx, ids, day);
        var pending = LocalSyncJournal.GetPending(db, tx, includeAcknowledged: true);
        var groupId = Guid.NewGuid();
        var operationIds = newItems.Select(_ => Guid.NewGuid()).ToArray();
        // The reviewed API requires a canonical manifest; item order remains the user's order.
        var manifest = operationIds.OrderBy(id => id.ToString("N"), StringComparer.Ordinal).ToArray();
        var look = new WearLookSnapshot(groupId, day, ids, outfitId, outfitName, 0, false);
        WriteWearLook(db, tx, look, WearLookPhase.Pending);
        for (var index = 0; index < newItems.Count; index++)
        {
            var item = newItems[index];
            var wear = new WearEntry(item.Id, day);
            var entityId = WearEntityId(wear);
            var baseVersion = PlannedWearVersion(db, tx, entityId, pending);
            var envelope = new WearWithLaundrySnapshot(new(item.Id, day, false, baseVersion), groupId,
                manifest, PlannedGarmentVersion(db, tx, item, pending, now), now, now.AddHours(96))
            {
                Look = look,
                AppliesTimedLaundryHold = AutomaticLaundryPolicy.RequiresTimedLaundryHold(item.Category)
            };
            var operation = LocalSyncJournal.Append(db, tx, SyncEntityKind.Wear, entityId,
                SyncOperationKind.WearWithLaundry, _ => CatalogSnapshotMapper.Serialize(envelope), [],
                operationIds[index], baseVersion, now);
            ApplyRemoteWear(db, tx, envelope.Wear, SyncOperationKind.Upsert);
            if (envelope.HasTimedLaundryHold)
            {
                item.Availability = Availability.Laundry;
                item.Laundry = new(operation.OperationId, operation.OperationId, now, now.AddHours(96));
                WriteItem(db, tx, item);
            }
            using var source = db.CreateCommand();
            source.Transaction = tx;
            source.CommandText = """
                UPDATE wear_sources SET is_current = 0 WHERE entity_id = $entity;
                INSERT INTO wear_sources(operation_id, device_id, entity_id, group_id, envelope_json, version)
                VALUES($operation, $device, $entity, $group, $payload, $version);
                """;
            AddParameter(source, "$operation", operation.OperationId.ToString("D"));
            AddParameter(source, "$device", operation.DeviceId.ToString("D"));
            AddParameter(source, "$entity", entityId);
            AddParameter(source, "$group", groupId.ToString("D"));
            AddParameter(source, "$payload", operation.PayloadJson);
            AddParameter(source, "$version", baseVersion);
            source.ExecuteNonQuery();
        }
        return newItems.Count;
    }

    private static bool HasWear(SqliteConnection db, SqliteTransaction tx, string id, DateOnly day)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "SELECT COUNT(*) FROM wear_history WHERE item_id = $id AND worn_date = $date";
        AddParameter(command, "$id", id);
        AddParameter(command, "$date", day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        return (long)command.ExecuteScalar()! != 0;
    }

    private static bool HasUsageReview(SqliteConnection db, SqliteTransaction tx, string id)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            SELECT COUNT(*) FROM wear_sources s JOIN usage_receipts r
            ON r.operation_id = s.operation_id OR r.operation_id = s.undo_operation_id
            WHERE s.entity_id LIKE $prefix ESCAPE '\' AND r.status = 2;
            """;
        AddParameter(command, "$prefix", id.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "|%");
        return (long)command.ExecuteScalar()! != 0;
    }

    private static long PlannedWearVersion(SqliteConnection db, SqliteTransaction tx, string entityId,
        IReadOnlyList<PendingSyncOperation> pending) =>
        LocalSyncJournal.GetEntityVersion(db, tx, SyncEntityKind.Wear, entityId) +
        pending.Count(p => p.Operation.EntityKind == SyncEntityKind.Wear && p.Operation.EntityId == entityId);

    private static long PlannedGarmentVersion(SqliteConnection db, SqliteTransaction tx, ClothingItem item,
        IReadOnlyList<PendingSyncOperation> pending, DateTimeOffset now)
    {
        var releasingUndos = ReadSources(db, tx).Where(s => s.UndoReleasesLaundry).Select(s => s.UndoOperationId).ToHashSet();
        var count = pending.Count(p => p.Operation.EntityKind == SyncEntityKind.Garment && p.Operation.EntityId == item.Id ||
            p.Operation.Kind == SyncOperationKind.WearWithLaundry &&
            CatalogSnapshotMapper.Deserialize<WearWithLaundrySnapshot>(p.Operation.PayloadJson) is { HasTimedLaundryHold: true } envelope &&
            envelope.Wear.ItemId == item.Id ||
            p.Operation.Kind == SyncOperationKind.UndoWear &&
            releasingUndos.Contains(p.Operation.OperationId) && CatalogSnapshotMapper.Deserialize<WearUndoSnapshot>(p.Operation.PayloadJson).ItemId == item.Id);
        var expiry = item.Availability == Availability.Laundry && item.Laundry is { IsValid: true } hold &&
            now >= hold.AvailableAtUtc && !LocalSyncJournal.GetPending(db, tx).Any(p => p.Operation.OperationId == hold.Id) ? 1 : 0;
        return LocalSyncJournal.GetEntityVersion(db, tx, SyncEntityKind.Garment, item.Id) + count + expiry;
    }

    private static void WriteWearLook(SqliteConnection db, SqliteTransaction tx, WearLookSnapshot look, WearLookPhase phase)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            INSERT INTO wear_looks(id, worn_date, source_outfit_id, source_outfit_name, version, is_deleted, phase)
            VALUES($id, $date, $outfit, $name, $version, $deleted, $phase);
            """;
        AddParameter(command, "$id", look.Id.ToString("D"));
        AddParameter(command, "$date", look.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        AddParameter(command, "$outfit", look.SourceOutfitId);
        AddParameter(command, "$name", look.SourceOutfitName);
        AddParameter(command, "$version", look.Version);
        AddParameter(command, "$deleted", look.IsDeleted ? 1 : 0);
        AddParameter(command, "$phase", (int)phase);
        command.ExecuteNonQuery();
        for (var i = 0; i < look.ItemIds.Count; i++)
        {
            using var item = db.CreateCommand();
            item.Transaction = tx;
            item.CommandText = "INSERT INTO wear_look_items(look_id, item_id, position) VALUES($look, $item, $position)";
            AddParameter(item, "$look", look.Id.ToString("D"));
            AddParameter(item, "$item", look.ItemIds[i]);
            AddParameter(item, "$position", i);
            item.ExecuteNonQuery();
        }
    }

    public IReadOnlyList<WearLookSnapshot> GetWearLooks(DateOnly from, DateOnly to) =>
        GetWearLookStatuses(from, to).Where(s => !s.Hidden).Select(s => s.Look).ToArray();

    public IReadOnlyList<SyncOperationReceipt> GetUsageSyncRejections()
    {
        using var db = OpenConnection();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT operation_id, server_revision, detail FROM usage_receipts WHERE status = 2 ORDER BY rowid";
        using var reader = command.ExecuteReader();
        var result = new List<SyncOperationReceipt>();
        while (reader.Read()) result.Add(new(Guid.Parse(reader.GetString(0)), SyncApplyStatus.Rejected, reader.GetInt64(1), reader.IsDBNull(2) ? null : reader.GetString(2)));
        return result;
    }

    private static void RecordUsageReceipts(SqliteConnection db, SqliteTransaction tx, IReadOnlyList<SyncOperationReceipt> receipts)
    {
        foreach (var receipt in receipts)
        {
            var sources = ReadSources(db, tx);
            var source = sources.SingleOrDefault(s => s.OperationId == receipt.OperationId || s.UndoOperationId == receipt.OperationId);
            if (source is null) continue;
            var rejected = receipt.Status == SyncApplyStatus.Rejected;
            var undo = source.UndoOperationId == receipt.OperationId;
            if (rejected ? receipt.ServerRevision != 0 :
                receipt.Status is not (SyncApplyStatus.Applied or SyncApplyStatus.AlreadyApplied) || receipt.ServerRevision <= 0)
                throw new InvalidDataException("La respuesta del uso no es válida.");
            using (var previous = db.CreateCommand())
            {
                previous.Transaction = tx;
                previous.CommandText = "SELECT status, server_revision, detail FROM usage_receipts WHERE operation_id = $id";
                AddParameter(previous, "$id", receipt.OperationId.ToString("D"));
                using var row = previous.ExecuteReader();
                if (row.Read() && ((row.GetInt32(0) == (int)SyncApplyStatus.Rejected) != rejected ||
                    row.GetInt64(1) != receipt.ServerRevision ||
                    (row.IsDBNull(2) ? null : row.GetString(2)) != receipt.Detail))
                    throw new InvalidDataException("La respuesta contradice la confirmación guardada del uso.");
            }
            using var command = db.CreateCommand();
            command.Transaction = tx;
            command.CommandText = """
                INSERT INTO usage_receipts(operation_id, status, server_revision, detail) VALUES($id, $status, $revision, $detail)
                ON CONFLICT(operation_id) DO NOTHING;
                """;
            AddParameter(command, "$id", receipt.OperationId.ToString("D"));
            AddParameter(command, "$status", (int)receipt.Status);
            AddParameter(command, "$revision", receipt.ServerRevision);
            AddParameter(command, "$detail", receipt.Detail);
            command.ExecuteNonQuery();
            if (!rejected && source.ObservedRevision == receipt.ServerRevision &&
                sources.Last(s => s.EntityId == source.EntityId).OperationId == source.OperationId)
            {
                using var recover = db.CreateCommand();
                recover.Transaction = tx;
                recover.CommandText = """
                    UPDATE wear_sources SET is_current = 1, is_undone = $undone WHERE operation_id = $source;
                    DELETE FROM sync_outbox WHERE operation_id = $id;
                    """;
                AddParameter(recover, "$undone", undo || source.IsUndone ? 1 : 0);
                AddParameter(recover, "$source", source.OperationId.ToString("D"));
                AddParameter(recover, "$id", receipt.OperationId.ToString("D"));
                recover.ExecuteNonQuery();
            }
            command.Parameters.Clear();
            command.CommandText = undo
                ? rejected ? "UPDATE wear_sources SET is_undone = 0, rejection_detail = $detail WHERE operation_id = $source"
                    : "UPDATE wear_sources SET undo_revision = $revision WHERE operation_id = $source"
                : rejected ? "UPDATE wear_sources SET is_current = 0, is_undone = 0, rejection_detail = $detail WHERE operation_id = $source"
                    : "UPDATE wear_sources SET accepted_revision = $revision WHERE operation_id = $source";
            AddParameter(command, "$source", source.OperationId.ToString("D"));
            AddParameter(command, "$detail", receipt.Detail ?? (rejected ? "usage_rejected" : null));
            AddParameter(command, "$revision", receipt.ServerRevision);
            command.ExecuteNonQuery();
            command.Parameters.Clear();
            command.CommandText = """
                UPDATE wear_looks SET phase = $phase, rejection_detail = $detail, hidden = CASE WHEN $rejected = 1 THEN 0 ELSE hidden END
                WHERE id = $group AND ($rejected = 1 OR version = 0 AND phase != 2);
                """;
            AddParameter(command, "$phase", (int)(rejected ? WearLookPhase.NeedsReview : WearLookPhase.AwaitingRevision));
            AddParameter(command, "$detail", receipt.Detail);
            AddParameter(command, "$rejected", rejected ? 1 : 0);
            AddParameter(command, "$group", source.GroupId.ToString("D"));
            command.ExecuteNonQuery();
            if (undo && rejected && source.IsCurrent &&
                LocalSyncJournal.GetEntityVersion(db, tx, SyncEntityKind.Wear, source.EntityId) == source.Version)
            {
                ApplyRemoteWear(db, tx, source.Envelope.Wear, SyncOperationKind.Upsert);
                var item = LoadItem(db, tx, source.Envelope.Wear.ItemId, false);
                if (item?.Availability == Availability.Available && item.Laundry is null &&
                    LocalSyncJournal.GetEntityVersion(db, tx, SyncEntityKind.Garment, item.Id) <= source.Envelope.GarmentBaseVersion + 1)
                {
                    item.Availability = Availability.Laundry;
                    item.Laundry = new(source.OperationId, source.OperationId, source.Envelope.StartedAtUtc, source.Envelope.AvailableAtUtc);
                    WriteItem(db, tx, item);
                }
            }
        }
        RefreshHiddenLooks(db, tx);
    }

    public IReadOnlyList<WearLookStatus> GetWearLookStatuses(DateOnly from, DateOnly to)
    {
        if (from > to) throw new ArgumentException("El intervalo de fechas no es válido.");
        using var db = OpenConnection();
        using var tx = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "SELECT id, phase, rejection_detail, hidden FROM wear_looks WHERE worn_date BETWEEN $from AND $to AND is_deleted = 0 ORDER BY worn_date DESC, rowid";
        AddParameter(command, "$from", from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        AddParameter(command, "$to", to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        var headers = new List<(string Id, WearLookPhase Phase, string? Detail, bool Hidden)>();
        using (var reader = command.ExecuteReader())
            while (reader.Read()) headers.Add((reader.GetString(0), (WearLookPhase)reader.GetInt32(1),
                reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetInt32(3) != 0));
        var sources = ReadSources(db, tx).ToLookup(s => s.GroupId.ToString("D"));
        return headers.Select(h => new WearLookStatus(ReadWearLook(db, tx, h.Id)!, h.Phase,
            sources[h.Id].Select(s => s.OperationId).ToArray(), h.Detail, h.Hidden)).ToArray();
    }

    private static WearLookSnapshot? ReadWearLook(SqliteConnection db, SqliteTransaction tx, string id)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "SELECT worn_date, source_outfit_id, source_outfit_name, version, is_deleted FROM wear_looks WHERE id = $id";
        AddParameter(command, "$id", id);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        var date = DateOnly.ParseExact(reader.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var outfitId = reader.IsDBNull(1) ? null : reader.GetString(1);
        var name = reader.IsDBNull(2) ? null : reader.GetString(2);
        var version = reader.GetInt64(3);
        var deleted = reader.GetInt32(4) != 0;
        reader.Close();
        using var items = db.CreateCommand();
        items.Transaction = tx;
        items.CommandText = "SELECT item_id FROM wear_look_items WHERE look_id = $id ORDER BY position";
        AddParameter(items, "$id", id);
        using var rows = items.ExecuteReader();
        var ids = new List<string>();
        while (rows.Read()) ids.Add(rows.GetString(0));
        return new(Guid.Parse(id), date, ids, outfitId, name, version, deleted);
    }

    private static void ApplyRemoteWearLook(SqliteConnection db, SqliteTransaction tx, SyncChange change)
    {
        var look = CatalogSnapshotMapper.Deserialize<WearLookSnapshot>(change.PayloadJson);
        if (look.Id == Guid.Empty || change.EntityId != look.Id.ToString("D") || look.Date == default ||
            change.EntityVersion is < 1 or > 2 || look.Version != change.EntityVersion ||
            look.IsDeleted != (change.Kind == SyncOperationKind.Delete) || look.IsDeleted != (look.Version == 2) ||
            look.ItemIds.Count is < 1 or > 100 || look.ItemIds.Any(string.IsNullOrWhiteSpace) ||
            look.ItemIds.Distinct(StringComparer.Ordinal).Count() != look.ItemIds.Count)
            throw new InvalidDataException("La revisión del look no es válida.");
        var existing = ReadWearLook(db, tx, change.EntityId);
        if (existing is null) { WriteWearLook(db, tx, look, WearLookPhase.Accepted); return; }
        if (look.Version < existing.Version) return;
        if (existing.Date != look.Date || existing.SourceOutfitId != look.SourceOutfitId ||
            existing.SourceOutfitName != look.SourceOutfitName || !existing.ItemIds.SequenceEqual(look.ItemIds, StringComparer.Ordinal) ||
            existing.Version == look.Version && existing.IsDeleted != look.IsDeleted)
            throw new InvalidDataException("La revisión intenta modificar un look inmutable.");
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "UPDATE wear_looks SET version = $version, is_deleted = $deleted, phase = $phase, hidden = 0, rejection_detail = NULL WHERE id = $id";
        AddParameter(command, "$version", look.Version);
        AddParameter(command, "$deleted", look.IsDeleted ? 1 : 0);
        AddParameter(command, "$phase", (int)WearLookPhase.Accepted);
        AddParameter(command, "$id", change.EntityId);
        command.ExecuteNonQuery();
    }

    private sealed record UsageSource(Guid OperationId, Guid DeviceId, string EntityId, Guid GroupId,
        WearWithLaundrySnapshot Envelope, long Version, bool IsCurrent, bool IsUndone,
        long? AcceptedRevision, Guid? UndoOperationId, long? UndoRevision, string? RejectionDetail, bool UndoReleasesLaundry, long? ObservedRevision);

    private static IReadOnlyList<UsageSource> ReadSources(SqliteConnection db, SqliteTransaction tx)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "SELECT operation_id, device_id, entity_id, group_id, envelope_json, version, is_current, is_undone, accepted_revision, undo_operation_id, undo_revision, rejection_detail, undo_releases_laundry, observed_revision FROM wear_sources ORDER BY rowid";
        using var reader = command.ExecuteReader();
        var result = new List<UsageSource>();
        while (reader.Read()) result.Add(new(Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)), reader.GetString(2), Guid.Parse(reader.GetString(3)),
            CatalogSnapshotMapper.Deserialize<WearWithLaundrySnapshot>(reader.GetString(4)), reader.GetInt64(5), reader.GetInt32(6) != 0, reader.GetInt32(7) != 0,
            reader.IsDBNull(8) ? null : reader.GetInt64(8), reader.IsDBNull(9) ? null : Guid.Parse(reader.GetString(9)), reader.IsDBNull(10) ? null : reader.GetInt64(10),
            reader.IsDBNull(11) ? null : reader.GetString(11), reader.GetInt32(12) != 0, reader.IsDBNull(13) ? null : reader.GetInt64(13)));
        return result;
    }

    public bool CanUndoWear(string itemId, DateOnly day)
    {
        using var db = OpenConnection();
        using var tx = db.BeginTransaction();
        var source = ReadSources(db, tx).LastOrDefault(s => s.EntityId == WearEntityId(new(itemId, day)));
        return CanUndoWear(db, tx, itemId, day, source);
    }

    private static bool CanUndoWear(SqliteConnection db, SqliteTransaction tx, string id, DateOnly day, UsageSource? source)
    {
        if (!HasWear(db, tx, id, day)) return false;
        if (source is not null) return source.IsCurrent && !source.IsUndone && source.RejectionDetail is null &&
            MatchesWearSourceVersion(db, tx, source);
        if (LoadItem(db, tx, id, true)?.Laundry is not null) return false;
        return !HasKnownWearLook(db, tx, id, day);
    }

    private static bool MatchesWearSourceVersion(SqliteConnection db, SqliteTransaction tx, UsageSource source)
    {
        var observedVersion = LocalSyncJournal.GetEntityVersion(db, tx, SyncEntityKind.Wear, source.EntityId);
        if (source.ObservedRevision is not null) return observedVersion == source.Version;
        // An unobserved source carries a planned base, not server authority.
        // Its preceding unresolved wear/undo operations account for offline
        // cycles and acknowledged prefixes whose revisions have not been pulled.
        var unresolved = LocalSyncJournal.GetPending(db, tx, includeAcknowledged: true);
        var preceding = 0;
        foreach (var pending in unresolved)
        {
            if (pending.Operation.OperationId == source.OperationId)
                return observedVersion + preceding == source.Envelope.Wear.Version;
            if (pending.Operation.EntityKind == SyncEntityKind.Wear && pending.Operation.EntityId == source.EntityId) preceding++;
        }
        return false; // Neither a queued source nor observed proof authorizes undo.
    }

    private static bool HasKnownWearLook(SqliteConnection db, SqliteTransaction tx, string id, DateOnly day)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "SELECT COUNT(*) FROM wear_looks l JOIN wear_look_items i ON i.look_id = l.id WHERE i.item_id = $id AND l.worn_date = $date";
        AddParameter(command, "$id", id);
        AddParameter(command, "$date", day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        return (long)command.ExecuteScalar()! != 0;
    }

    private bool? TryRemoveUsage(SqliteConnection db, SqliteTransaction tx, string id, DateOnly day)
    {
        var entity = WearEntityId(new(id, day));
        var source = ReadSources(db, tx).LastOrDefault(s => s.EntityId == entity);
        if (!CanUndoWear(db, tx, id, day, source)) return false;
        if (source is null) return null; // Only genuinely legacy wears use plain Delete.
        var version = LocalSyncJournal.GetEntityVersion(db, tx, SyncEntityKind.Wear, entity);
        var operation = LocalSyncJournal.Append(db, tx, SyncEntityKind.Wear, entity, SyncOperationKind.UndoWear,
            _ => CatalogSnapshotMapper.Serialize(new WearUndoSnapshot(id, day, source.OperationId)), [],
            plannedBaseVersion: PlannedWearVersion(db, tx, entity, LocalSyncJournal.GetPending(db, tx, includeAcknowledged: true)), changedAtUtc: _timeProvider.GetUtcNow());
        ApplyRemoteWear(db, tx, new(id, day, true, version), SyncOperationKind.Delete);
        var item = LoadItem(db, tx, id, true);
        var releasesLaundry = source.Envelope.HasTimedLaundryHold && item?.Availability == Availability.Laundry && item.Laundry?.SourceWearOperationId == source.OperationId;
        // An already-expired, unsent group will be accepted with no active hold.
        // Its undo therefore adds no garment revision. An accepted expired hold
        // instead contributes the server's expiry reconciliation revision.
        var plansGarmentRevision = releasesLaundry &&
            (_timeProvider.GetUtcNow() < item!.Laundry!.AvailableAtUtc || source.AcceptedRevision is not null);
        if (releasesLaundry)
        {
            item!.Availability = Availability.Available;
            item.Laundry = null;
            WriteItem(db, tx, item);
        }
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "UPDATE wear_sources SET is_undone = 1, undo_operation_id = $undo, undo_releases_laundry = $release WHERE operation_id = $source";
        AddParameter(command, "$release", plansGarmentRevision ? 1 : 0);
        AddParameter(command, "$undo", operation.OperationId.ToString("D"));
        AddParameter(command, "$source", source.OperationId.ToString("D"));
        command.ExecuteNonQuery();
        RefreshHiddenLooks(db, tx);
        return true;
    }

    private static void EnsureUsagePrerequisites(SqliteConnection db, SqliteTransaction tx, IReadOnlyList<string> ids, DateOnly day)
    {
        var outstanding = LocalSyncJournal.GetPending(db, tx, includeAcknowledged: true);
        var unsent = LocalSyncJournal.GetPending(db, tx);
        foreach (var id in ids)
        {
            if (LocalSyncJournal.GetEntityVersion(db, tx, SyncEntityKind.Garment, id) == 0 &&
                !outstanding.Any(p => p.Operation.EntityKind == SyncEntityKind.Garment && p.Operation.EntityId == id))
            {
                var item = LoadItem(db, tx, id, false)!;
                if (item.Laundry is not null) throw new InvalidOperationException("Sincroniza primero el origen del lavado de esta prenda.");
                var dependent = unsent.FirstOrDefault(p => p.Operation.EntityKind == SyncEntityKind.Outfit &&
                    p.Operation.Kind is SyncOperationKind.Upsert or SyncOperationKind.Restore &&
                    CatalogSnapshotMapper.Deserialize<OutfitSnapshot>(p.Operation.PayloadJson).ItemIds.Contains(id, StringComparer.Ordinal));
                LocalSyncJournal.Append(db, tx, SyncEntityKind.Garment, id, SyncOperationKind.Upsert,
                    version => CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToGarment(item, false, null, version)), CatalogSnapshotMapper.PhotoRelativePaths(item),
                    beforeOperationId: dependent?.Operation.OperationId);
            }
            var wearId = WearEntityId(new(id, day));
            if (HasWear(db, tx, id, day) && LocalSyncJournal.GetEntityVersion(db, tx, SyncEntityKind.Wear, wearId) == 0 &&
                !outstanding.Any(p => p.Operation.EntityKind == SyncEntityKind.Wear && p.Operation.EntityId == wearId))
                LocalSyncJournal.Append(db, tx, SyncEntityKind.Wear, wearId, SyncOperationKind.Upsert,
                    version => CatalogSnapshotMapper.Serialize(new WearSnapshot(id, day, false, version)), []);
        }
    }

    private static void RefreshHiddenLooks(SqliteConnection db, SqliteTransaction tx)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            UPDATE wear_looks SET hidden = CASE WHEN phase != 2
              AND EXISTS(SELECT 1 FROM wear_sources s WHERE s.group_id = wear_looks.id)
              AND NOT EXISTS(SELECT 1 FROM wear_sources s WHERE s.group_id = wear_looks.id AND (s.is_current = 0 OR s.is_undone = 0))
              THEN 1 ELSE 0 END WHERE is_deleted = 0;
            """;
        command.ExecuteNonQuery();
    }

    private static void UpdateUsageSourceFromRevision(SqliteConnection db, SqliteTransaction tx, SyncChange change)
    {
        if (change.EntityKind != SyncEntityKind.Wear) return;
        var sources = ReadSources(db, tx).Where(s => s.EntityId == change.EntityId).ToArray();
        for (var index = 0; index < sources.Length; index++)
        {
            var source = sources[index];
            var ownWear = source.AcceptedRevision == change.ServerRevision;
            var ownUndo = source.UndoRevision == change.ServerRevision;
            if (!ownWear && !ownUndo && change.EntityVersion <= source.Version)
            {
                // Older known local queue members may arrive before this planned
                // source. A numerically small foreign revision is not that proof.
                if (source.ObservedRevision is not null || sources.Take(index).Any(s =>
                    s.AcceptedRevision == change.ServerRevision || s.UndoRevision == change.ServerRevision)) continue;
            }
            using var command = db.CreateCommand();
            command.Transaction = tx;
            command.CommandText = "UPDATE wear_sources SET version = $version, observed_revision = $revision, is_current = $current, is_undone = $undone WHERE operation_id = $id";
            AddParameter(command, "$revision", change.ServerRevision);
            AddParameter(command, "$version", change.EntityVersion);
            AddParameter(command, "$current", (ownWear || ownUndo) && source.IsCurrent ? 1 : 0);
            AddParameter(command, "$undone", ownUndo || ownWear && source.IsUndone ? 1 : 0);
            AddParameter(command, "$id", source.OperationId.ToString("D"));
            command.ExecuteNonQuery();
        }
    }

    private void ProjectPendingUsage(SqliteConnection db, SqliteTransaction tx)
    {
        var sources = ReadSources(db, tx);
        foreach (var pending in LocalSyncJournal.GetPending(db, tx))
        {
            var operation = pending.Operation;
            if (operation.Kind == SyncOperationKind.WearWithLaundry)
            {
                var source = sources.SingleOrDefault(s => s.OperationId == operation.OperationId);
                if (source is null || !source.IsCurrent || source.RejectionDetail is not null || !MatchesWearSourceVersion(db, tx, source)) continue;
                var envelope = source.Envelope;
                if (LocalSyncJournal.GetEntityVersion(db, tx, SyncEntityKind.Wear, operation.EntityId) <= operation.BaseVersion)
                    ApplyRemoteWear(db, tx, envelope.Wear, SyncOperationKind.Upsert);
                if (!envelope.HasTimedLaundryHold) continue;
                var item = LoadItem(db, tx, envelope.Wear.ItemId, false);
                if (item is null || LocalSyncJournal.GetEntityVersion(db, tx, SyncEntityKind.Garment, item.Id) > envelope.GarmentBaseVersion ||
                    item.Availability is not (Availability.Available or Availability.Laundry) ||
                    item.Laundry?.Id != operation.OperationId &&
                    LaundryPolicy.EffectiveAvailability(item.Availability, item.Laundry, _timeProvider.GetUtcNow()) != Availability.Available) continue;
                item.Laundry = new(operation.OperationId, operation.OperationId, envelope.StartedAtUtc, envelope.AvailableAtUtc);
                item.Availability = Availability.Laundry;
                WriteItem(db, tx, item);
            }
            else if (operation.Kind == SyncOperationKind.UndoWear)
            {
                var undo = CatalogSnapshotMapper.Deserialize<WearUndoSnapshot>(operation.PayloadJson);
                var source = sources.SingleOrDefault(s => s.OperationId == undo.OriginalOperationId);
                if (source is not { IsCurrent: true, IsUndone: true } || !MatchesWearSourceVersion(db, tx, source)) continue;
                ApplyRemoteWear(db, tx, new(undo.ItemId, undo.Date, true, source.Version), SyncOperationKind.Delete);
                if (!source.Envelope.HasTimedLaundryHold) continue;
                var item = LoadItem(db, tx, undo.ItemId, false);
                if (item?.Availability != Availability.Laundry || item.Laundry?.SourceWearOperationId != undo.OriginalOperationId) continue;
                item.Availability = Availability.Available;
                item.Laundry = null;
                WriteItem(db, tx, item);
            }
        }
        RefreshHiddenLooks(db, tx);
    }
}
