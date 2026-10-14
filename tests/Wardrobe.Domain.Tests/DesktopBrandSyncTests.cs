using System.Text.Json;
using Microsoft.Data.Sqlite;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Persistence.Sync;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class DesktopBrandSyncTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OrdinaryClearAfterTransitionalSelectionIsExplicit(bool synchronizedReference)
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        var item = ClothingItem.Create("W901", "Camisa"); item.Brand = "Scalpers Co.";
        store.Save(item);
        store.ApplyBrandMigration(store.PrepareBrandMigration().Id);
        var edited = store.GetById(item.Id)!;
        edited.Brand = synchronizedReference ? "Zara" : "Mi Marca Nueva";
        store.Save(edited);
        if (synchronizedReference)
        {
            var remote = CatalogSnapshotMapper.ToGarment(store.GetById(item.Id)!, false, null, 7) with {
                BrandId = Guid.Parse("ed901001-a714-4000-8000-000000000001"), BrandSelectionProtocol = 0 };
            store.ApplyRemoteSnapshot(new(7, [new(7, SyncEntityKind.Garment, item.Id, SyncOperationKind.Upsert,
                7, DateTimeOffset.UtcNow, CatalogSnapshotMapper.Serialize(remote))]));
        }
        edited = store.GetById(item.Id)!;
        Assert.Equal(0, edited.BrandSelectionProtocol);
        Assert.Equal(synchronizedReference, edited.BrandId is not null);
        edited.Brand = null;
        store.Save(edited);
        var saved = store.GetById(item.Id)!;
        Assert.Null(saved.Brand); Assert.Null(saved.BrandId); Assert.Equal(1, saved.BrandSelectionProtocol);
        var pending = CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(store.GetPendingSyncOperations().Last().Operation.PayloadJson);
        Assert.Null(pending.Brand); Assert.Null(pending.BrandId); Assert.Equal(1, pending.BrandSelectionProtocol);
    }

    [Theory]
    [InlineData("Zara", "Zara", 0)]
    [InlineData("Mi Marca Nueva", "Mi Marca Nueva", 0)]
    [InlineData("", null, 1)]
    [InlineData("   ", null, 1)]
    [InlineData(null, null, 1)]
    public void OrdinarySaveAfterMigrationHonorsChangedBrandText(string? enteredBrand, string? expectedBrand, int expectedProtocol)
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        var item = ClothingItem.Create("W901", "Camisa");
        item.Brand = "Scalpers Co.";
        item.Size = "XL";
        item.Price = 29.95m;
        item.AddPhoto(new ClothingPhoto("W901/front.jpg", PhotoRole.Front, "front.jpg", "camera/front.jpg"));
        store.Save(item);
        Assert.True(store.ApplyBrandMigration(store.PrepareBrandMigration().Id).Applied);
        var edited = store.GetById(item.Id)!;
        Assert.NotNull(edited.BrandId);
        Assert.Equal("Scalpers", edited.Brand);
        Assert.Equal(1, edited.BrandSelectionProtocol);
        var priorOperations = store.GetPendingSyncOperations().Select(p => p.Operation.OperationId).ToHashSet();

        edited.Brand = enteredBrand;
        edited.Notes = "Desktop metadata edit";
        store.Save(edited);

        var saved = store.GetById(item.Id)!;
        Assert.Equal(expectedBrand, saved.Brand);
        Assert.Null(saved.BrandId);
        Assert.Equal(expectedProtocol, saved.BrandSelectionProtocol);
        Assert.Equal("Desktop metadata edit", saved.Notes);
        Assert.Equal("XL", saved.Size);
        Assert.Equal(29.95m, saved.Price);
        var photo = Assert.Single(saved.Photos);
        Assert.Equal("W901/front.jpg", photo.RelativePath);
        Assert.Equal(PhotoRole.Front, photo.Role);
        Assert.Equal("front.jpg", photo.SourceFileName);
        Assert.Equal("camera/front.jpg", photo.SourceRelativePath);
        var operation = Assert.Single(store.GetPendingSyncOperations(), p => !priorOperations.Contains(p.Operation.OperationId)).Operation;
        Assert.Equal(SyncEntityKind.Garment, operation.EntityKind);
        Assert.Equal(SyncOperationKind.Upsert, operation.Kind);
        var queued = CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(operation.PayloadJson);
        Assert.Equal("W901", queued.Id);
        Assert.Equal("Camisa", queued.Category);
        Assert.Equal(expectedBrand, queued.Brand);
        Assert.Null(queued.BrandId);
        Assert.Equal(expectedProtocol, queued.BrandSelectionProtocol);
        Assert.Equal("Desktop metadata edit", queued.Notes);
        Assert.Equal("XL", queued.Size);
        Assert.Equal(29.95m, queued.Price);
        Assert.Equal(new PhotoSnapshot("W901/front.jpg", PhotoRole.Front, "front.jpg", "camera/front.jpg", null, null, null), Assert.Single(queued.Photos));
    }

    [Theory]
    [InlineData("Scalpers")]
    [InlineData("  Scalpers  ")]
    public void OrdinarySaveAfterMigrationPreservesUnchangedBrandReference(string enteredBrand)
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        var item = ClothingItem.Create("W901", "Camisa");
        item.Brand = "Scalpers Co.";
        store.Save(item);
        Assert.True(store.ApplyBrandMigration(store.PrepareBrandMigration().Id).Applied);
        var edited = store.GetById(item.Id)!;
        var migratedBrandId = edited.BrandId;
        Assert.NotNull(migratedBrandId);
        edited.Brand = enteredBrand;
        edited.Notes = "Other metadata changed";

        store.Save(edited);

        var saved = store.GetById(item.Id)!;
        Assert.Equal("Scalpers", saved.Brand);
        Assert.Equal(migratedBrandId, saved.BrandId);
        Assert.Equal(1, saved.BrandSelectionProtocol);
        Assert.Equal("Other metadata changed", saved.Notes);
        var queued = CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(store.GetPendingSyncOperations().Last().Operation.PayloadJson);
        Assert.Equal("Scalpers", queued.Brand);
        Assert.Equal(migratedBrandId, queued.BrandId);
        Assert.Equal(1, queued.BrandSelectionProtocol);
    }

    [Fact]
    public void ExplicitSaveWithBrandAfterMigrationKeepsCanonicalSelectionWhenTextDiffers()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        var item = ClothingItem.Create("W901", "Camisa");
        item.Brand = "Scalpers Co.";
        store.Save(item);
        Assert.True(store.ApplyBrandMigration(store.PrepareBrandMigration().Id).Applied);
        var edited = store.GetById(item.Id)!;
        var migratedBrandId = edited.BrandId;
        Assert.NotNull(migratedBrandId);
        edited.Brand = "Mi Marca Nueva";

        store.SaveWithBrand(edited, null);

        var saved = store.GetById(item.Id)!;
        Assert.Equal("Scalpers", saved.Brand);
        Assert.Equal(migratedBrandId, saved.BrandId);
        Assert.Equal(1, saved.BrandSelectionProtocol);
        var queued = CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(store.GetPendingSyncOperations().Last().Operation.PayloadJson);
        Assert.Equal("Scalpers", queued.Brand);
        Assert.Equal(migratedBrandId, queued.BrandId);
        Assert.Equal(1, queued.BrandSelectionProtocol);
    }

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
