using Microsoft.Data.Sqlite;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Persistence.Sync;

namespace Wardrobe.Persistence;

public sealed partial class WardrobeStore
{
    private readonly string _databasePath;
    private readonly TimeProvider _timeProvider;

    public WardrobeStore(string databasePath, TimeProvider? timeProvider = null)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
            throw new ArgumentException("La ruta de la base de datos es obligatoria.", nameof(databasePath));

        _databasePath = databasePath;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public void Initialize()
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(_databasePath));
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);

        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS clothing_items (
                id TEXT PRIMARY KEY,
                category TEXT NOT NULL,
                subcategory TEXT NULL,
                brand TEXT NULL,
                model TEXT NULL,
                size TEXT NULL,
                materials TEXT NULL,
                colors TEXT NULL,
                season TEXT NULL,
                uses TEXT NULL,
                price REAL NULL,
                purchase_year INTEGER NULL,
                condition INTEGER NOT NULL,
                notes TEXT NULL
            );
            CREATE TABLE IF NOT EXISTS clothing_photos (
                relative_path TEXT PRIMARY KEY,
                item_id TEXT NOT NULL REFERENCES clothing_items(id) ON DELETE CASCADE,
                role INTEGER NOT NULL,
                source_file_name TEXT NOT NULL,
                source_relative_path TEXT NOT NULL
            );
            """;
        command.ExecuteNonQuery();
        InitializeFeatures(connection);
        LocalSyncJournal.Initialize(connection);
        InitializeWearLooks(connection);
        InitializeBrands(connection);
        InitializeStyleAttributes(connection);
        InitializeOutfitPreferences(connection);
    }

    public void Save(ClothingItem item) => SaveCore(item, null, allowLegacyBrandEdit: true);
    public void SaveWithBrand(ClothingItem item, BrandSnapshot? draftBrand) => SaveCore(item, draftBrand, allowLegacyBrandEdit: false);
    private void SaveCore(ClothingItem item, BrandSnapshot? draftBrand, bool allowLegacyBrandEdit)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.PrimaryColor is ColorFamily primary && !Enum.IsDefined(primary)) throw new ArgumentException("Color principal no válido.");
        if (item.Laundry is { IsValid: false }) throw new ArgumentException("El plazo de lavado no es válido.");
        if (!Enum.IsDefined(item.Availability) || !Enum.IsDefined(item.SleeveLength))
            throw new ArgumentException("Disponibilidad o manga no válida.");
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();

        var existing = LoadItem(connection, transaction, item.Id, includeDeleted: true);
        // The transitional desktop editor changes free text while retaining the
        // migrated reference. Explicit selection continues to use the catalog.
        if (allowLegacyBrandEdit && existing is not null && existing.BrandSelectionProtocol is 0 or 1 &&
            item.BrandSelectionProtocol is 0 or 1 && item.BrandId == existing.BrandId &&
            !string.Equals(item.Brand?.Trim(), existing.Brand?.Trim(), StringComparison.Ordinal))
        {
            item.BrandId = null;
            item.BrandSelectionProtocol = string.IsNullOrWhiteSpace(item.Brand) ? 1 : 0;
        }
        PrepareBrandForSave(connection, transaction, item, draftBrand);
        if (existing?.Laundry is not null)
            item = CatalogSnapshotMapper.ToClothingItem(CatalogSnapshotMapper.ToGarment(item, false, null, 0) with {
                Laundry = existing.Laundry, Availability = existing.Availability });
        WriteItem(connection, transaction, item);
        var deletedAtUtc = GetDeletedAtUtc(connection, transaction, item.Id);
        var isDeleted = deletedAtUtc is not null;
        var outstanding = LocalSyncJournal.GetPending(connection, transaction, includeAcknowledged: true);
        // Metadata following usage must name the garment revision that usage
        // will create. Keep the raw hold/availability; only its base advances.
        var usagePending = outstanding.Any(p =>
            p.Operation.Kind == SyncOperationKind.WearWithLaundry &&
                CatalogSnapshotMapper.Deserialize<WearWithLaundrySnapshot>(p.Operation.PayloadJson) is { HasTimedLaundryHold: true } envelope &&
                envelope.Wear.ItemId == item.Id ||
            p.Operation.Kind == SyncOperationKind.UndoWear &&
                CatalogSnapshotMapper.Deserialize<WearUndoSnapshot>(p.Operation.PayloadJson).ItemId == item.Id);
        long? plannedVersion = usagePending
            ? PlannedGarmentVersion(connection, transaction, item, outstanding, _timeProvider.GetUtcNow()) : null;
        AppendLocalMutation(
            connection,
            transaction,
            SyncEntityKind.Garment,
            item.Id,
            isDeleted ? SyncOperationKind.Delete : SyncOperationKind.Upsert,
            version => CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToGarment(item, isDeleted, deletedAtUtc, version)),
            CatalogSnapshotMapper.PhotoRelativePaths(item), plannedVersion);

        transaction.Commit();
    }

    private static void WriteItem(SqliteConnection connection, SqliteTransaction transaction, ClothingItem item)
    {
        ArgumentNullException.ThrowIfNull(item.StyleAttributes);
        item.StyleAttributes.Validate();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO clothing_items
                    (id, category, subcategory, brand, model, size, materials, colors, season, uses, price, purchase_year, condition, notes, availability, sleeve_length, primary_color, secondary_colors, fit, style_profile, laundry_json, brand_id, brand_selection_protocol)
                VALUES
                    ($id, $category, $subcategory, $brand, $model, $size, $materials, $colors, $season, $uses, $price, $purchase_year, $condition, $notes, $availability, $sleeve, $primary, $secondary, $fit, $style, $laundry, $brand_id, $brand_protocol)
                ON CONFLICT(id) DO UPDATE SET
                    category = excluded.category,
                    subcategory = excluded.subcategory,
                    brand = excluded.brand,
                    brand_id = excluded.brand_id,
                    brand_selection_protocol = excluded.brand_selection_protocol,
                    model = excluded.model,
                    size = excluded.size,
                    materials = excluded.materials,
                    fit = excluded.fit,
                    colors = excluded.colors,
                    season = excluded.season,
                    uses = excluded.uses,
                    price = excluded.price,
                    purchase_year = excluded.purchase_year,
                    condition = excluded.condition,
                    notes = excluded.notes,
                    availability = excluded.availability,
                    sleeve_length = excluded.sleeve_length,
                    primary_color = excluded.primary_color,
                    secondary_colors = excluded.secondary_colors,
                    style_profile = excluded.style_profile,
                    laundry_json = excluded.laundry_json;
                """;
            AddParameter(command, "$id", item.Id);
            AddParameter(command, "$category", item.Category);
            AddParameter(command, "$subcategory", item.Subcategory);
            AddParameter(command, "$brand", item.Brand);
            AddParameter(command, "$brand_id", item.BrandId?.ToString("D"));
            AddParameter(command, "$brand_protocol", item.BrandSelectionProtocol);
            AddParameter(command, "$model", item.Model);
            AddParameter(command, "$size", item.Size);
            AddParameter(command, "$materials", item.Materials);
            AddParameter(command, "$fit", item.Fit);
            AddParameter(command, "$colors", item.Colors);
            AddParameter(command, "$season", item.Season);
            AddParameter(command, "$uses", item.Uses);
            AddParameter(command, "$price", item.Price);
            AddParameter(command, "$purchase_year", item.PurchaseYear);
            AddParameter(command, "$condition", (int)item.Condition);
            AddParameter(command, "$notes", item.Notes);
            AddParameter(command, "$availability", (int)item.Availability);
            AddParameter(command, "$primary", item.PrimaryColor is ColorFamily color ? (int)color : null);
            AddParameter(command, "$secondary", item.SecondaryColors);
            AddParameter(command, "$sleeve", (int)item.SleeveLength);
            AddParameter(command, "$style", (int)item.StyleProfile);
            AddParameter(command, "$laundry", SerializeLaundry(item.Laundry));
            command.ExecuteNonQuery();
        }

        WriteStyleAttributes(connection, transaction, item);
        using (var deletePhotos = connection.CreateCommand())
        {
            deletePhotos.Transaction = transaction;
            deletePhotos.CommandText = "DELETE FROM clothing_photos WHERE item_id = $item_id;";
            AddParameter(deletePhotos, "$item_id", item.Id);
            deletePhotos.ExecuteNonQuery();
        }

        foreach (var photo in item.Photos)
        {
            using var photoCommand = connection.CreateCommand();
            photoCommand.Transaction = transaction;
            photoCommand.CommandText = """
                INSERT INTO clothing_photos
                    (relative_path, item_id, role, source_file_name, source_relative_path)
                VALUES ($relative_path, $item_id, $role, $source_file_name, $source_relative_path);
                """;
            AddParameter(photoCommand, "$relative_path", photo.RelativePath);
            AddParameter(photoCommand, "$item_id", item.Id);
            AddParameter(photoCommand, "$role", (int)photo.Role);
            AddParameter(photoCommand, "$source_file_name", photo.SourceFileName);
            AddParameter(photoCommand, "$source_relative_path", photo.SourceRelativePath);
            photoCommand.ExecuteNonQuery();
        }
    }

    public ClothingItem? GetById(string id, bool includeDeleted = false)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM clothing_items WHERE id = $id AND ($include = 1 OR deleted_at IS NULL);";
        AddParameter(command, "$id", id);
        AddParameter(command, "$include", includeDeleted ? 1 : 0);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;

        var item = ReadItem(reader);
        reader.Close();
        LoadPhotos(connection, item);
        item.Availability = LaundryPolicy.EffectiveAvailability(item.Availability, item.Laundry, _timeProvider.GetUtcNow());
        return item;
    }

    public IReadOnlyList<ClothingItem> GetAll(bool includeDeleted = false)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM clothing_items WHERE $include = 1 OR deleted_at IS NULL ORDER BY id;";
        AddParameter(command, "$include", includeDeleted ? 1 : 0);
        using var reader = command.ExecuteReader();
        var items = new List<ClothingItem>();
        while (reader.Read()) items.Add(ReadItem(reader));
        reader.Close();
        var now = _timeProvider.GetUtcNow();
        foreach (var item in items)
        {
            LoadPhotos(connection, item);
            item.Availability = LaundryPolicy.EffectiveAvailability(item.Availability, item.Laundry, now);
        }
        return items;
    }

    public bool Delete(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("El identificador es obligatorio.", nameof(id));

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        var existing = LoadItem(connection, transaction, id.Trim(), includeDeleted: true);
        if (existing is null) return false;
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM clothing_items WHERE id = $id;";
        AddParameter(command, "$id", id.Trim());
        if (command.ExecuteNonQuery() == 0) return false;

        var deletedAtUtc = DateTimeOffset.UtcNow;
        AppendLocalMutation(
            connection,
            transaction,
            SyncEntityKind.Garment,
            existing.Id,
            SyncOperationKind.Delete,
            version => CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToGarment(existing, true, deletedAtUtc, version, includePhotos: false)),
            []);
        transaction.Commit();
        return true;
    }

    public IReadOnlyList<PendingSyncOperation> GetPendingSyncOperations()
    {
        using var connection = OpenConnection();
        return LocalSyncJournal.GetPending(connection);
    }

    public LocalSyncState GetLocalSyncState()
    {
        using var connection = OpenConnection();
        return LocalSyncJournal.GetState(connection);
    }

    public void BindSyncDevice(Guid deviceId)
    {
        if (deviceId == Guid.Empty) throw new ArgumentException("El dispositivo autorizado es obligatorio.", nameof(deviceId));
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE sync_state SET device_id = $device_id WHERE id = 1;";
        AddParameter(command, "$device_id", deviceId.ToString("D"));
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidOperationException("El diario de sincronización no está inicializado.");
    }

    public Guid? RenewRejectedSyncOperation(SyncOperationReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        // Never change the idempotency key of an accepted or uncertain operation.
        // A durable invalid_operation rejection proves that nothing was applied.
        if (receipt.Status != SyncApplyStatus.Rejected || receipt.Detail != "invalid_operation" || receipt.ServerRevision != 0)
            return null;
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        var pending = LocalSyncJournal.GetPending(connection, transaction).SingleOrDefault(candidate => candidate.Operation.OperationId == receipt.OperationId);
        if (pending is null || pending.Operation.EntityKind == SyncEntityKind.WearLook ||
            pending.Operation.Kind is SyncOperationKind.WearWithLaundry or SyncOperationKind.UndoWear or SyncOperationKind.SetLaundryAvailability ||
            pending.Operation.DeviceId == Guid.Empty ||
            !Enum.IsDefined(pending.Operation.EntityKind) || !Enum.IsDefined(pending.Operation.Kind) ||
            string.IsNullOrWhiteSpace(pending.Operation.EntityId) || pending.Operation.BaseVersion < 0)
            return null;
        var replacementId = Guid.NewGuid();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE sync_outbox SET operation_id = $replacement WHERE operation_id = $rejected AND acknowledged_revision IS NULL;";
        AddParameter(command, "$replacement", replacementId.ToString("D"));
        AddParameter(command, "$rejected", receipt.OperationId.ToString("D"));
        var changed = command.ExecuteNonQuery();
        transaction.Commit();
        return changed == 1 ? replacementId : null;
    }

    public IReadOnlyList<SyncConflict> GetSyncConflicts()
    {
        using var connection = OpenConnection();
        return LocalSyncJournal.GetConflicts(connection);
    }

    public void MarkSyncAcknowledged(IEnumerable<SyncOperationReceipt> receipts)
    {
        ArgumentNullException.ThrowIfNull(receipts);
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        var received = receipts.ToArray();
        ApplyBrandResolutions(connection, transaction, received);
        LaundryReceiptValidation.EnsureCompleteGroups(LocalSyncJournal.GetPending(connection, transaction).Select(p => p.Operation).ToArray(), received);
        RecordUsageReceipts(connection, transaction, received);
        LocalSyncJournal.MarkAcknowledged(connection, transaction, received);
        transaction.Commit();
    }

    public Task MarkSyncAcknowledged(IEnumerable<SyncOperationReceipt> receipts, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        MarkSyncAcknowledged(receipts);
        return Task.CompletedTask;
    }

    public void ApplyRemoteSnapshot(SyncPullResponse pull)
    {
        ArgumentNullException.ThrowIfNull(pull);
        using var connection = OpenConnection();
        var appliedCursor = LocalSyncJournal.GetState(connection).Cursor;
        using var transaction = connection.BeginTransaction();
        foreach (var change in pull.Changes.OrderBy(change => change.ServerRevision))
        {
            if (change.ServerRevision <= appliedCursor) continue;
            if (change.EntityKind == SyncEntityKind.OutfitPreference)
            {
                ApplyRemoteOutfitPreference(connection, transaction, change);
                LocalSyncJournal.SetCursor(connection, transaction, change.ServerRevision);
                appliedCursor = change.ServerRevision;
                continue;
            }
            UpdateUsageSourceFromRevision(connection, transaction, change);
            LocalSyncJournal.ResolveIncomingChange(connection, transaction, change);
            ApplyRemoteChange(connection, transaction, change);
            LocalSyncJournal.SetEntityVersion(connection, transaction, change.EntityKind, change.EntityId, change.EntityVersion);
            LocalSyncJournal.SetCursor(connection, transaction, change.ServerRevision);
            appliedCursor = change.ServerRevision;
        }

        LocalSyncJournal.SetCursor(connection, transaction, pull.Cursor);
        ProjectPendingUsage(connection, transaction);
        transaction.Commit();
    }

    internal SyncOperation AppendLocalMutation(
        SqliteConnection connection,
        SqliteTransaction transaction,
        SyncEntityKind entityKind,
        string entityId,
        SyncOperationKind kind,
        Func<long, string> payloadForVersion,
        IReadOnlyList<string>? photoRelativePaths = null,
        long? plannedBaseVersion = null) =>
        LocalSyncJournal.Append(connection, transaction, entityKind, entityId, kind, payloadForVersion, photoRelativePaths,
            plannedBaseVersion: plannedBaseVersion);

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection($"Data Source={_databasePath};Pooling=False");
        connection.Open();
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON;";
        pragma.ExecuteNonQuery();
        return connection;
    }

    private static ClothingItem ReadItem(SqliteDataReader reader)
    {
        var item = ClothingItem.Create(reader.GetString(reader.GetOrdinal("id")), reader.GetString(reader.GetOrdinal("category")));
        item.Subcategory = ReadString(reader, "subcategory");
        item.Brand = ReadString(reader, "brand");
        item.BrandId = Guid.TryParse(ReadString(reader, "brand_id"), out var brandId) ? brandId : null;
        item.BrandSelectionProtocol = reader.GetInt32(reader.GetOrdinal("brand_selection_protocol"));
        item.Model = ReadString(reader, "model");
        item.Size = ReadString(reader, "size");
        item.Materials = ReadString(reader, "materials");
        item.Fit = ReadString(reader, "fit");
        item.Colors = ReadString(reader, "colors");
        item.Season = ReadString(reader, "season");
        item.Uses = ReadString(reader, "uses");
        item.Price = reader.IsDBNull(reader.GetOrdinal("price")) ? null : reader.GetDecimal(reader.GetOrdinal("price"));
        item.SetPurchaseYear(reader.IsDBNull(reader.GetOrdinal("purchase_year")) ? null : reader.GetInt32(reader.GetOrdinal("purchase_year")));
        item.SetCondition((Condition)reader.GetInt32(reader.GetOrdinal("condition")));
        item.Notes = ReadString(reader, "notes");
        item.PrimaryColor = reader.IsDBNull(reader.GetOrdinal("primary_color")) ? null : (ColorFamily)reader.GetInt32(reader.GetOrdinal("primary_color"));
        item.SecondaryColors = ReadString(reader, "secondary_colors");
        item.Availability = (Availability)reader.GetInt32(reader.GetOrdinal("availability"));
        item.SleeveLength = (SleeveLength)reader.GetInt32(reader.GetOrdinal("sleeve_length"));
        item.SetStyleProfile((GarmentStyleProfile)reader.GetInt32(reader.GetOrdinal("style_profile")));
        item.StyleAttributes = ReadStyleAttributes(reader);
        item.Laundry = ReadLaundry(reader);
        return item;
    }

    private static void LoadPhotos(SqliteConnection connection, ClothingItem item)
        => LoadPhotos(connection, item, null);

    private static void LoadPhotos(SqliteConnection connection, ClothingItem item, SqliteTransaction? transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT relative_path, role, source_file_name, source_relative_path FROM clothing_photos WHERE item_id = $item_id ORDER BY relative_path;";
        AddParameter(command, "$item_id", item.Id);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            item.AddPhoto(new ClothingPhoto(
                reader.GetString(0),
                (PhotoRole)reader.GetInt32(1),
                reader.GetString(2),
                reader.GetString(3)));
        }
    }

    private static ClothingItem? LoadItem(SqliteConnection connection, SqliteTransaction transaction, string id, bool includeDeleted)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT * FROM clothing_items WHERE id = $id AND ($include = 1 OR deleted_at IS NULL);";
        AddParameter(command, "$id", id);
        AddParameter(command, "$include", includeDeleted ? 1 : 0);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        var item = ReadItem(reader);
        reader.Close();
        LoadPhotos(connection, item, transaction);
        return item;
    }

    private static DateTimeOffset? GetDeletedAtUtc(SqliteConnection connection, SqliteTransaction transaction, string id)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT deleted_at FROM clothing_items WHERE id = $id;";
        AddParameter(command, "$id", id);
        var value = command.ExecuteScalar();
        return value is null or DBNull ? null : DateTimeOffset.Parse((string)value, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.RoundtripKind);
    }

    private static string? ReadString(SqliteDataReader reader, string column)
    {
        var index = reader.GetOrdinal(column);
        return reader.IsDBNull(index) ? null : reader.GetString(index);
    }

    private static void AddParameter(SqliteCommand command, string name, object? value)
    {
        command.Parameters.AddWithValue(name, value ?? DBNull.Value);
    }
}
