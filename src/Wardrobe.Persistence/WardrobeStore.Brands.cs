using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Domain.Brands;
using Wardrobe.Persistence.Sync;

namespace Wardrobe.Persistence;

public sealed partial class WardrobeStore
{
    private static void InitializeBrands(SqliteConnection connection)
    {
        using var tx = connection.BeginTransaction();
        using (var inspect = connection.CreateCommand())
        {
            inspect.Transaction = tx; inspect.CommandText = "SELECT name FROM pragma_table_info('clothing_items')";
            var columns = new HashSet<string>(); using (var rows = inspect.ExecuteReader()) while (rows.Read()) columns.Add(rows.GetString(0));
            foreach (var (name, type) in new[] { ("brand_id", "TEXT NULL"), ("brand_selection_protocol", "INTEGER NOT NULL DEFAULT 0") })
                if (!columns.Contains(name))
                {
                    using var alter = connection.CreateCommand(); alter.Transaction = tx;
                    alter.CommandText = $"ALTER TABLE clothing_items ADD COLUMN {name} {type}"; alter.ExecuteNonQuery();
                }
        }
        using var command = connection.CreateCommand(); command.Transaction = tx;
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS brands (id TEXT PRIMARY KEY, payload_json TEXT NOT NULL, version INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS brand_catalog_state (id INTEGER PRIMARY KEY CHECK(id = 1), revision INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS brand_migration_reports (id TEXT PRIMARY KEY, report_json TEXT NOT NULL, fingerprint TEXT NOT NULL);
            """;
        command.ExecuteNonQuery(); tx.Commit();
    }

    public IReadOnlyList<BrandSnapshot> GetBrands()
    { using var db = OpenConnection(); return ReadBrands(db, null); }

    public bool IsBrandCatalogInitialized
    {
        get { using var db = OpenConnection(); using var cmd = db.CreateCommand(); cmd.CommandText = "SELECT COUNT(*) FROM brand_catalog_state"; return (long)cmd.ExecuteScalar()! > 0; }
    }

    public void ApplyBrandCatalog(BrandCatalogSnapshot catalog)
    {
        if (catalog.Revision < 0) throw new ArgumentException("Revisión no válida.");
        using var db = OpenConnection(); using var tx = db.BeginTransaction();
        foreach (var brand in catalog.Brands) WriteBrand(db, tx, brand);
        using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO brand_catalog_state VALUES(1,$revision) ON CONFLICT(id) DO UPDATE SET revision = MAX(revision,excluded.revision)";
        AddParameter(cmd, "$revision", catalog.Revision); cmd.ExecuteNonQuery(); tx.Commit();
    }

    private static IReadOnlyList<BrandSnapshot> ReadBrands(SqliteConnection db, SqliteTransaction? tx)
    {
        using var cmd = db.CreateCommand(); cmd.Transaction = tx; cmd.CommandText = "SELECT payload_json FROM brands ORDER BY id";
        var result = new List<BrandSnapshot>(); using (var rows = cmd.ExecuteReader())
            while (rows.Read()) result.Add(CatalogSnapshotMapper.Deserialize<BrandSnapshot>(rows.GetString(0)));
        result.AddRange(BrandCatalog.Seeds.Where(s => result.All(b => b.Id != s.Id)).Select(s =>
            new BrandSnapshot(s.Id, s.DisplayName, BrandCatalog.NormalizeKey(s.DisplayName), s.Aliases, 0)));
        return result;
    }

    private static void WriteBrand(SqliteConnection db, SqliteTransaction tx, BrandSnapshot brand)
    {
        if (brand.Id == Guid.Empty || brand.Version < 0 || brand.Aliases is null || string.IsNullOrWhiteSpace(brand.DisplayName) ||
            brand.DisplayName.Length > 128 || string.IsNullOrEmpty(brand.NormalizedKey) ||
            brand.NormalizedKey != BrandCatalog.NormalizeKey(brand.DisplayName) || brand.MergedIntoId == brand.Id)
            throw new ArgumentException("Marca no válida.");
        using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO brands(id,payload_json,version) VALUES($id,$payload,$version)
            ON CONFLICT(id) DO UPDATE SET payload_json=excluded.payload_json,version=excluded.version
            WHERE excluded.version >= brands.version
            """;
        AddParameter(cmd, "$id", brand.Id.ToString("D")); AddParameter(cmd, "$payload", CatalogSnapshotMapper.Serialize(brand));
        AddParameter(cmd, "$version", brand.Version); cmd.ExecuteNonQuery();
    }

    private void PrepareBrandForSave(SqliteConnection db, SqliteTransaction tx, ClothingItem item, BrandSnapshot? draft)
    {
        if (item.BrandSelectionProtocol == 0) return;
        if (item.BrandSelectionProtocol != 1) throw new ArgumentException("Selección de marca no válida.");
        if (item.BrandId is null) { item.Brand = null; return; }
        var catalog = ReadBrands(db, tx);
        var selected = catalog.SingleOrDefault(b => b.Id == item.BrandId);
        if (selected is null)
        {
            if (draft?.Id != item.BrandId || string.IsNullOrWhiteSpace(draft.DisplayName) || draft.DisplayName.Length > 128)
                throw new ArgumentException("Elige una marca del catálogo.");
            var exact = BrandCatalog.ResolveExact(draft.DisplayName, catalog.Where(b => b.MergedIntoId is null)
                .Select(b => new BrandDefinition(b.Id, b.DisplayName, b.Aliases)).ToArray());
            selected = exact is null ? draft : catalog.Single(b => b.Id == exact.Id);
        }
        var seen = new HashSet<Guid>();
        while (selected.MergedIntoId is { } target)
        {
            if (!seen.Add(selected.Id)) throw new ArgumentException("La marca contiene una referencia circular.");
            selected = catalog.SingleOrDefault(b => b.Id == target) ?? throw new ArgumentException("La marca necesita sincronizarse.");
        }
        item.BrandId = selected.Id; item.Brand = selected.DisplayName;
        using var exists = db.CreateCommand(); exists.Transaction = tx;
        exists.CommandText = "SELECT COUNT(*) FROM brands WHERE id=$id"; AddParameter(exists, "$id", selected.Id.ToString("D"));
        if ((long)exists.ExecuteScalar()! == 0)
        {
            WriteBrand(db, tx, selected);
            AppendLocalMutation(db, tx, SyncEntityKind.Brand, selected.Id.ToString("D"), SyncOperationKind.Upsert,
                version => CatalogSnapshotMapper.Serialize(new BrandWriteSnapshot(selected with { Version = version })));
        }
    }

    public BrandMigrationReport PrepareBrandMigration()
    {
        using var db = OpenConnection(); using var tx = db.BeginTransaction();
        var brands = ReadBrands(db, tx).Where(b => b.MergedIntoId is null).Select(b => new BrandDefinition(b.Id, b.DisplayName, b.Aliases)).ToArray();
        var entries = new List<BrandMigrationEntry>(); var unknown = new Dictionary<string, (Guid Id, string Name)>();
        foreach (var item in LoadAllItems(db, tx).Where(i => i.BrandId is null && !string.IsNullOrWhiteSpace(i.Brand)))
        {
            var exact = BrandCatalog.ResolveExact(item.Brand, brands);
            if (exact is not null) entries.Add(new(item.Id, item.Brand, exact.Id, exact.DisplayName, true));
            else if (item.Brand!.Length > 128 || BrandCatalog.NormalizeKey(item.Brand).Length == 0 || BrandSearch.Suggest(item.Brand, brands).Count > 0)
                entries.Add(new(item.Id, item.Brand, null, null, false));
            else
            {
                var key = BrandCatalog.NormalizeKey(item.Brand);
                if (!unknown.TryGetValue(key, out var candidate)) unknown[key] = candidate = (Guid.NewGuid(), item.Brand.Trim());
                entries.Add(new(item.Id, item.Brand, candidate.Id, candidate.Name, true));
            }
        }
        var report = new BrandMigrationReport(Guid.NewGuid(), LocalSyncJournal.GetState(db).Cursor, entries, null);
        using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO brand_migration_reports VALUES($id,$json,$fingerprint)";
        AddParameter(cmd, "$id", report.Id.ToString("D")); AddParameter(cmd, "$json", CatalogSnapshotMapper.Serialize(report));
        AddParameter(cmd, "$fingerprint", BrandMigrationFingerprint(db, tx)); cmd.ExecuteNonQuery(); tx.Commit(); return report;
    }

    public BrandMigrationReport ApplyBrandMigration(Guid reportId)
    {
        using var db = OpenConnection();
        string raw, fingerprint;
        using (var inspect = db.CreateCommand())
        {
            inspect.CommandText = "SELECT report_json,fingerprint FROM brand_migration_reports WHERE id=$id";
            AddParameter(inspect, "$id", reportId.ToString("D")); using var rows = inspect.ExecuteReader();
            if (!rows.Read()) throw new ArgumentException("No existe esta revisión."); raw = rows.GetString(0); fingerprint = rows.GetString(1);
        }
        var report = CatalogSnapshotMapper.Deserialize<BrandMigrationReport>(raw);
        if (report.Applied) return report;
        var backupPath = Path.GetFullPath(_databasePath) + $".brands-{reportId:N}.backup.db";
        if (File.Exists(backupPath)) throw new IOException("Ya existe una copia para esta revisión. Conserva esa copia y genera otra revisión.");
        using (var backup = new SqliteConnection($"Data Source={backupPath};Pooling=False"))
        {
            backup.Open(); db.BackupDatabase(backup);
            using var verify = backup.CreateCommand(); verify.CommandText = "PRAGMA integrity_check";
            if (!string.Equals(verify.ExecuteScalar() as string, "ok", StringComparison.Ordinal)) throw new IOException("No se pudo verificar la copia del armario.");
        }
        using var tx = db.BeginTransaction();
        if (BrandMigrationFingerprint(db, tx) != fingerprint) throw new InvalidOperationException("El armario ha cambiado. Revisa de nuevo las marcas.");
        foreach (var entry in report.Entries.Where(e => e.IsSafe && e.TargetBrandId is not null))
        {
            var item = LoadItem(db, tx, entry.GarmentId, true)!;
            var seed = BrandCatalog.Seeds.SingleOrDefault(s => s.Id == entry.TargetBrandId);
            item.BrandId = entry.TargetBrandId; item.BrandSelectionProtocol = 1;
            PrepareBrandForSave(db, tx, item, new(entry.TargetBrandId!.Value, entry.TargetName!, BrandCatalog.NormalizeKey(entry.TargetName), seed?.Aliases ?? [], 0));
            // Change only the two brand columns; do not rewrite photos or effective availability.
            using var update = db.CreateCommand(); update.Transaction = tx;
            update.CommandText = "UPDATE clothing_items SET brand=$brand,brand_id=$brand_id,brand_selection_protocol=1 WHERE id=$id";
            AddParameter(update, "$brand", item.Brand); AddParameter(update, "$brand_id", item.BrandId?.ToString("D")); AddParameter(update, "$id", item.Id); update.ExecuteNonQuery();
            var deleted = GetDeletedAtUtc(db, tx, item.Id);
            AppendLocalMutation(db, tx, SyncEntityKind.Garment, item.Id, deleted is null ? SyncOperationKind.Upsert : SyncOperationKind.Delete,
                version => CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToGarment(item, deleted is not null, deleted, version)), CatalogSnapshotMapper.PhotoRelativePaths(item));
        }
        report = report with { Applied = true, BackupId = backupPath };
        using var done = db.CreateCommand(); done.Transaction = tx;
        done.CommandText = "UPDATE brand_migration_reports SET report_json=$json WHERE id=$id";
        AddParameter(done, "$json", CatalogSnapshotMapper.Serialize(report)); AddParameter(done, "$id", reportId.ToString("D")); done.ExecuteNonQuery(); tx.Commit(); return report;
    }

    private static string BrandMigrationFingerprint(SqliteConnection db, SqliteTransaction tx) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        CatalogSnapshotMapper.Serialize(new { Items = LoadAllItems(db, tx), Pending = LocalSyncJournal.GetPending(db, tx, true) }))));

    private static void ApplyBrandResolutions(SqliteConnection db, SqliteTransaction tx, IReadOnlyList<SyncOperationReceipt> receipts)
    {
        foreach (var receipt in receipts.Where(r => r.BrandResolution?.BrandId is not null && r.Status is SyncApplyStatus.Applied or SyncApplyStatus.AlreadyApplied))
        {
            var source = LocalSyncJournal.GetPending(db, tx, true).SingleOrDefault(p => p.Operation.OperationId == receipt.OperationId);
            if (source?.Operation.EntityKind != SyncEntityKind.Brand || !Guid.TryParse(source.Operation.EntityId, out var alias)) continue;
            var canonical = receipt.BrandResolution!;
            var catalog = ReadBrands(db, tx);
            var originalBrand = catalog.SingleOrDefault(b => b.Id == alias);
            if (alias != canonical.BrandId && originalBrand is not null)
                WriteBrand(db, tx, originalBrand with { MergedIntoId = canonical.BrandId });
            if (catalog.All(b => b.Id != canonical.BrandId))
                WriteBrand(db, tx, new(canonical.BrandId!.Value, canonical.DisplayName!, BrandCatalog.NormalizeKey(canonical.DisplayName), [], 0));
            using (var update = db.CreateCommand())
            {
                update.Transaction = tx; update.CommandText = "UPDATE clothing_items SET brand_id=$target,brand=$name WHERE brand_id=$alias";
                AddParameter(update, "$target", canonical.BrandId!.Value.ToString("D")); AddParameter(update, "$name", canonical.DisplayName);
                AddParameter(update, "$alias", alias.ToString("D")); update.ExecuteNonQuery();
            }
            foreach (var pending in LocalSyncJournal.GetPending(db, tx).Where(p => p.Operation.EntityKind == SyncEntityKind.Garment && p.Operation.Kind is SyncOperationKind.Upsert or SyncOperationKind.Delete or SyncOperationKind.Restore))
            {
                var item = CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(pending.Operation.PayloadJson);
                if (item.BrandId != alias) continue;
                using var update = db.CreateCommand(); update.Transaction = tx;
                update.CommandText = "UPDATE sync_outbox SET payload_json=$json WHERE operation_id=$id AND acknowledged_revision IS NULL";
                AddParameter(update, "$json", CatalogSnapshotMapper.Serialize(item with { BrandId = canonical.BrandId, Brand = canonical.DisplayName }));
                AddParameter(update, "$id", pending.Operation.OperationId.ToString("D")); update.ExecuteNonQuery();
            }
        }
    }
}
