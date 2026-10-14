using System.Text.Json;
using Microsoft.Data.Sqlite;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Persistence.Sync;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class DesktopBrandSyncTests
{
    [Fact]
    public void ExplicitSelectionPersistsAndNewBrandPrecedesGarmentAtomically()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        var brand = new BrandSnapshot(Guid.NewGuid(), "Mi Marca", "mimarca", [], 0);
        var item = ClothingItem.Create("W901", "Camisa");
        item.BrandId = brand.Id; item.Brand = brand.DisplayName; item.BrandSelectionProtocol = 1;
        store.SaveWithBrand(item, brand);
        Assert.Equal(brand.Id, store.GetById(item.Id)!.BrandId);
        var pending = store.GetPendingSyncOperations().Select(p => p.Operation).ToArray();
        Assert.Equal(new[] { SyncEntityKind.Brand, SyncEntityKind.Garment }, pending.Select(p => p.EntityKind));
        Assert.Equal(brand.Id, CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(pending[1].PayloadJson).BrandId);
    }

    [Fact]
    public void FullCatalogUpgradeDoesNotMoveGarmentCursorAndOlderVersionsCannotReplaceIt()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        store.ApplyRemoteSnapshot(new(42, []));
        var brand = new BrandSnapshot(Guid.NewGuid(), "Scalpers", "scalpers", [], 3);
        store.ApplyBrandCatalog(new(70, [brand]));
        Assert.Equal(42, store.GetLocalSyncState().Cursor);
        Assert.True(store.IsBrandCatalogInitialized);
        store.ApplyBrandCatalog(new(1, [brand with { DisplayName = "Antigua", NormalizedKey = "antigua", Version = 1 }]));
        Assert.Equal("Scalpers", store.GetBrands().Single(b => b.Id == brand.Id).DisplayName);
    }

    [Fact]
    public void MigrationCreatesRecoverableBackupPreservesDataAndCanBeRepeated()
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        var item = ClothingItem.Create("W901", "Camisa"); item.Brand = "Scalpers Co."; item.Size = "XL"; item.Price = 29.95m;
        store.Save(item);
        var review = store.PrepareBrandMigration();
        Assert.Equal("Scalpers", Assert.Single(review.Entries).TargetName);
        var applied = store.ApplyBrandMigration(review.Id);
        Assert.True(applied.Applied); Assert.True(File.Exists(applied.BackupId));
        Assert.StartsWith(Path.GetFullPath(root), Path.GetFullPath(applied.BackupId!));
        using var backup = new SqliteConnection($"Data Source={applied.BackupId};Mode=ReadOnly;Pooling=False"); backup.Open();
        using var command = backup.CreateCommand(); command.CommandText = "SELECT brand FROM clothing_items WHERE id = 'W901'";
        Assert.Equal("Scalpers Co.", command.ExecuteScalar());
        var saved = store.GetById("W901")!;
        Assert.NotNull(saved.BrandId); Assert.Equal("Scalpers", saved.Brand); Assert.Equal("XL", saved.Size); Assert.Equal(29.95m, saved.Price);
        var operations = store.GetPendingSyncOperations().Select(p => p.Operation.OperationId).ToArray();
        store.ApplyBrandMigration(review.Id);
        Assert.Equal(operations, store.GetPendingSyncOperations().Select(p => p.Operation.OperationId));
    }

    [Fact]
    public void CanonicalReceiptRemapsPendingGarmentWithoutChangingItsOperationId()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        var alias = new BrandSnapshot(Guid.NewGuid(), "Scalpers Co.", "scalpersco", [], 0);
        var item = ClothingItem.Create("W901", "Camisa"); item.Brand = alias.DisplayName; item.BrandId = alias.Id; item.BrandSelectionProtocol = 1;
        store.SaveWithBrand(item, alias);
        var pending = store.GetPendingSyncOperations().Select(p => p.Operation).ToArray();
        var canonical = Guid.Parse("ed901001-a714-4000-8000-000000000003");
        store.MarkSyncAcknowledged([new(pending[0].OperationId, SyncApplyStatus.Applied, 1, null, new(canonical, "Scalpers"))]);
        var garmentOp = store.GetPendingSyncOperations().Single(p => p.Operation.EntityKind == SyncEntityKind.Garment).Operation;
        Assert.Equal(pending[1].OperationId, garmentOp.OperationId);
        Assert.Equal(canonical, CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(garmentOp.PayloadJson).BrandId);
        Assert.Equal(canonical, store.GetById("W901")!.BrandId);
    }

    [Fact]
    public void InvalidDraftRollsBackBrandGarmentAndQueue()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        var invalid = new BrandSnapshot(Guid.NewGuid(), "...", "", [], 0);
        var item = ClothingItem.Create("W901", "Camisa"); item.BrandId = invalid.Id; item.BrandSelectionProtocol = 1;
        Assert.Throws<ArgumentException>(() => store.SaveWithBrand(item, invalid));
        Assert.Null(store.GetById("W901")); Assert.Empty(store.GetPendingSyncOperations());
        Assert.DoesNotContain(store.GetBrands(), b => b.Id == invalid.Id);
    }

    [Fact]
    public void CanonicalReceiptLeavesOneSelectableCustomBrand()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        var alias = new BrandSnapshot(Guid.NewGuid(), "Mi Marca", "mimarca", [], 0);
        var item = ClothingItem.Create("W901", "Camisa"); item.Brand = alias.DisplayName; item.BrandId = alias.Id; item.BrandSelectionProtocol = 1;
        store.SaveWithBrand(item, alias);
        var create = store.GetPendingSyncOperations().Single(p => p.Operation.EntityKind == SyncEntityKind.Brand).Operation;
        var canonical = Guid.NewGuid();
        store.MarkSyncAcknowledged([new(create.OperationId, SyncApplyStatus.Applied, 1, null, new(canonical, "Mi Marca"))]);
        var selected = Assert.Single(store.GetBrands(), b => b.DisplayName == "Mi Marca" && b.MergedIntoId is null);
        Assert.Equal(canonical, selected.Id);
        Assert.Equal(canonical, store.GetBrands().Single(b => b.Id == alias.Id).MergedIntoId);
    }
}
