using System.Text.Json;
using Wardrobe.Api.Application;
using Wardrobe.Contracts;
using Wardrobe.Domain.Brands;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class BrandSyncTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateTimeOffset Now = new(2026, 10, 14, 10, 0, 0, TimeSpan.Zero);
    private static BrandSnapshot Brand(string name, Guid? id = null) => new(id ?? Guid.NewGuid(), name, BrandCatalog.NormalizeKey(name), [], 0);
    private static SyncOperation Operation(Guid device, BrandSnapshot brand, Guid? target = null, long version = 0) =>
        new(Guid.NewGuid(), device, SyncEntityKind.Brand, brand.Id.ToString("D"), SyncOperationKind.Upsert, version, Now,
            JsonSerializer.Serialize(new BrandWriteSnapshot(brand, target), Json));

    [Fact]
    public async Task AliasCreationReturnsCanonicalIdAndSurvivesReceiptRetry()
    {
        await using var h = await Fakes.GarmentSyncHarness.CreateAsync(Now);
        var op = Operation(h.DeviceId, Brand("Scalpers Co."));
        var request = new SyncPushRequest([op]) { BrandCatalogProtocol = 1 };
        var receipt = Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId, request, default));
        Assert.Equal(SyncApplyStatus.Applied, receipt.Status);
        Assert.Equal(Guid.Parse("ed901001-a714-4000-8000-000000000003"), receipt.BrandResolution!.BrandId);
        var retry = Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId, request, default));
        Assert.Equal(receipt.BrandResolution, retry.BrandResolution);
        var brands = await new BrandCatalogService(h.Db).GetAsync(h.OwnerId, default);
        Assert.Single(brands.Brands, b => b.DisplayName == "Scalpers" && b.MergedIntoId is null);
        Assert.Equal(receipt.BrandResolution.BrandId, brands.Brands.Single(b => b.Id == op.EntityIdAsGuid()).MergedIntoId);
    }

    [Fact]
    public async Task NewBrandRequiresCapabilityAndNormalizationPreventsDuplicates()
    {
        await using var h = await Fakes.GarmentSyncHarness.CreateAsync(Now);
        var legacy = Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([Operation(h.DeviceId, Brand("Mi Marca"))]), default));
        Assert.Equal(SyncApplyStatus.Rejected, legacy.Status);
        var first = Operation(h.DeviceId, Brand("Mi Marca"));
        var second = Operation(h.DeviceId, Brand(" MI. MARCA "));
        var receipts = await h.Service.PushAsync(h.OwnerId, h.DeviceId,
            new([first, second]) { BrandCatalogProtocol = 1 }, default);
        Assert.All(receipts, r => Assert.Equal(SyncApplyStatus.Applied, r.Status));
        Assert.Equal(receipts[0].BrandResolution!.BrandId, receipts[1].BrandResolution!.BrandId);
    }

    [Fact]
    public async Task PullFiltersBrandsForLegacyClientsButStillAdvancesCursor()
    {
        await using var h = await Fakes.GarmentSyncHarness.CreateAsync(Now);
        var receipt = Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId,
            new([Operation(h.DeviceId, Brand("Mi Marca"))]) { BrandCatalogProtocol = 1 }, default));
        var legacy = await h.Service.PullAsync(h.OwnerId, 0, default);
        Assert.Empty(legacy.Changes); Assert.Equal(receipt.ServerRevision, legacy.Cursor);
        var modern = await h.Service.PullAsync(h.OwnerId, 0, default, brandCatalogProtocol: 1);
        Assert.Contains(modern.Changes, c => c.EntityKind == SyncEntityKind.Brand);
        Assert.Equal(legacy.Cursor, modern.Cursor);
    }

    [Fact]
    public async Task LegacyMetadataPreservesReferenceWhileExplicitClearRemovesIt()
    {
        await using var h = await Fakes.GarmentSyncHarness.CreateAsync(Now);
        var op = SyncFixtures.GarmentOperation(h.DeviceId, changedAt: Now);
        var item = JsonSerializer.Deserialize<GarmentSnapshot>(op.PayloadJson)! with {
            Brand = "Scalpers", BrandId = Guid.Parse("ed901001-a714-4000-8000-000000000003"), BrandSelectionProtocol = 1 };
        op = op with { PayloadJson = JsonSerializer.Serialize(item, Json) };
        Assert.Equal(SyncApplyStatus.Applied, Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([op]) { BrandCatalogProtocol = 1 }, default)).Status);
        var legacy = op with { OperationId = Guid.NewGuid(), BaseVersion = 1, ClientChangedAtUtc = Now.AddMinutes(1),
            PayloadJson = JsonSerializer.Serialize(item with { BrandId = null, BrandSelectionProtocol = 0, Size = "XL" }, Json) };
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([legacy]), default);
        var saved = JsonSerializer.Deserialize<GarmentSnapshot>(h.Db.EntityStates.Single().PayloadJson, Json)!;
        Assert.Equal(item.BrandId, saved.BrandId); Assert.Equal("XL", saved.Size);
        var clear = legacy with { OperationId = Guid.NewGuid(), BaseVersion = 2, ClientChangedAtUtc = Now.AddMinutes(2),
            PayloadJson = JsonSerializer.Serialize(saved with { BrandId = null, Brand = null, BrandSelectionProtocol = 1 }, Json) };
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([clear]) { BrandCatalogProtocol = 1 }, default);
        var cleared = JsonSerializer.Deserialize<GarmentSnapshot>(h.Db.EntityStates.Single().PayloadJson, Json)!;
        Assert.Null(cleared.BrandId); Assert.Null(cleared.Brand); Assert.Equal("XL", cleared.Size);
    }

    [Fact]
    public async Task ForeignReferenceAndMalformedBrandAreRejected()
    {
        await using var h = await Fakes.GarmentSyncHarness.CreateAsync(Now);
        var garment = SyncFixtures.GarmentOperation(h.DeviceId, changedAt: Now);
        var item = JsonSerializer.Deserialize<GarmentSnapshot>(garment.PayloadJson)! with { BrandId = Guid.NewGuid(), BrandSelectionProtocol = 1 };
        var receipt = Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId,
            new([garment with { PayloadJson = JsonSerializer.Serialize(item, Json) }]) { BrandCatalogProtocol = 1 }, default));
        Assert.Equal(SyncApplyStatus.Rejected, receipt.Status);
        Assert.Empty(h.Db.EntityStates);
        foreach (var name in new[] { "...", new string('a', 129) })
            Assert.Equal(SyncApplyStatus.Rejected, Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId,
                new([Operation(h.DeviceId, Brand(name))]) { BrandCatalogProtocol = 1 }, default)).Status);
    }

    [Fact]
    public async Task RenameUpdatesLegacyNameWithoutLosingOtherGarmentFields()
    {
        await using var h = await Fakes.GarmentSyncHarness.CreateAsync(Now);
        var brand = Brand("Mi Marca");
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([Operation(h.DeviceId, brand)]) { BrandCatalogProtocol = 1 }, default);
        var garment = SyncFixtures.GarmentOperation(h.DeviceId, changedAt: Now);
        var item = JsonSerializer.Deserialize<GarmentSnapshot>(garment.PayloadJson)! with { Brand = "Mi Marca", BrandId = brand.Id, BrandSelectionProtocol = 1, Size = "XL", Price = 29.95m };
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([garment with { PayloadJson = JsonSerializer.Serialize(item, Json) }]) { BrandCatalogProtocol = 1 }, default);
        var receipt = Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId,
            new([Operation(h.DeviceId, brand with { DisplayName = "Marca Nueva", NormalizedKey = "marcanueva" }, version: 1)]) { BrandCatalogProtocol = 1 }, default));
        Assert.Equal(SyncApplyStatus.Applied, receipt.Status);
        var saved = JsonSerializer.Deserialize<GarmentSnapshot>(h.Db.EntityStates.Single().PayloadJson, Json)!;
        Assert.Equal("Marca Nueva", saved.Brand); Assert.Equal("XL", saved.Size); Assert.Equal(29.95m, saved.Price);
        Assert.Equal(2, saved.Version);
    }

    [Fact]
    public async Task MergeCannotCreateRedirectCycleAndRejectionLeavesCanonicalIntact()
    {
        await using var h = await Fakes.GarmentSyncHarness.CreateAsync(Now);
        var first = Brand("Marca Uno"); var second = Brand("Marca Dos");
        await h.Service.PushAsync(h.OwnerId, h.DeviceId,
            new([Operation(h.DeviceId, first), Operation(h.DeviceId, second)]) { BrandCatalogProtocol = 1 }, default);
        var merge = Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId,
            new([Operation(h.DeviceId, first, second.Id, 1)]) { BrandCatalogProtocol = 1 }, default));
        Assert.Equal(SyncApplyStatus.Applied, merge.Status);
        var cycle = Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId,
            new([Operation(h.DeviceId, second, first.Id, 2)]) { BrandCatalogProtocol = 1 }, default));
        Assert.Equal(SyncApplyStatus.Rejected, cycle.Status);
        var catalog = await new BrandCatalogService(h.Db).GetAsync(h.OwnerId, default);
        Assert.Null(catalog.Brands.Single(b => b.Id == second.Id).MergedIntoId);
        Assert.Equal(second.Id, catalog.Brands.Single(b => b.Id == first.Id).MergedIntoId);
        Assert.Equal(2, catalog.Brands.Single(b => b.Id == second.Id).Version);
    }
}

internal static class BrandTestIdentity
{
    public static Guid EntityIdAsGuid(this SyncOperation op) => Guid.Parse(op.EntityId);
}
