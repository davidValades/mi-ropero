using System.Text.Json;
using System.Text.Json.Nodes;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Contracts.Tests;

public sealed class BrandContractTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static GarmentSnapshot Garment() => new("W001", "Camisa", null, "Scalpers", null, "L", null, null,
        null, null, null, null, null, null, null, Condition.New, Availability.Available, SleeveLength.Long,
        null, false, null, 4, []);

    [Fact]
    public void LegacyGarmentOmitsSelectionWithoutRequestingClear()
    {
        var wire = JsonSerializer.SerializeToNode(Garment(), Json)!.AsObject();
        wire.Remove("brandId"); wire.Remove("brandSelectionProtocol");
        var restored = wire.Deserialize<GarmentSnapshot>(Json)!;
        Assert.Null(restored.BrandId);
        Assert.Equal(0, restored.BrandSelectionProtocol);
        Assert.Equal("Scalpers", restored.Brand);
        Assert.Equal("L", restored.Size);
    }

    [Fact]
    public void ExplicitClearDiffersFromLegacyOmission()
    {
        var cleared = Garment() with { Brand = null, BrandId = null, BrandSelectionProtocol = 1 };
        var restored = JsonSerializer.Deserialize<GarmentSnapshot>(JsonSerializer.Serialize(cleared, Json), Json)!;
        Assert.Equal(1, restored.BrandSelectionProtocol);
        Assert.Null(restored.BrandId); Assert.Null(restored.Brand);
    }

    [Fact]
    public void ReferencedBrandAndRedirectRoundTrip()
    {
        var id = Guid.Parse("ed901001-a714-4000-8000-000000000003");
        var target = Guid.Parse("ed901001-a714-4000-8000-000000000002");
        var brand = new BrandSnapshot(id, "Scalpers", "scalpers", ["Scalpers Co."], 7, target);
        var wire = JsonSerializer.Serialize(new BrandCatalogSnapshot(18, [brand]), Json);
        var restored = JsonSerializer.Deserialize<BrandCatalogSnapshot>(wire, Json)!;
        Assert.Equal(18, restored.Revision);
        var actual = Assert.Single(restored.Brands);
        Assert.Equal(id, actual.Id); Assert.Equal(target, actual.MergedIntoId);
        Assert.Equal("Scalpers Co.", Assert.Single(actual.Aliases));
        var garment = Garment() with { BrandId = id, BrandSelectionProtocol = 1 };
        Assert.Equal(id, JsonSerializer.Deserialize<GarmentSnapshot>(JsonSerializer.Serialize(garment, Json), Json)!.BrandId);
    }

    [Fact]
    public void MissingCapabilityDefaultsToLegacyAndExplicitCapabilityRoundTrips()
    {
        var legacy = JsonSerializer.Deserialize<SyncCapabilities>("{\"wearUndoProtocol\":1,\"outfitLaundryProtocol\":2}", Json)!;
        Assert.Equal(0, legacy.BrandCatalogProtocol);
        var request = new SyncPushRequest([SyncFixtures.GarmentOperation()]) { BrandCatalogProtocol = 1 };
        Assert.Equal(1, JsonSerializer.Deserialize<SyncPushRequest>(JsonSerializer.Serialize(request, Json), Json)!.BrandCatalogProtocol);
        Assert.Equal(0, new SyncPushRequest([SyncFixtures.GarmentOperation()]).BrandCatalogProtocol);
    }

    [Fact]
    public void CanonicalResolutionSurvivesReceiptsAndLegacyReceiptsRemainValid()
    {
        var id = Guid.Parse("ed901001-a714-4000-8000-000000000003");
        var receipt = new SyncOperationReceipt(Guid.NewGuid(), SyncApplyStatus.Applied, 9, null, new(id, "Scalpers"));
        var actual = JsonSerializer.Deserialize<SyncOperationReceipt>(JsonSerializer.Serialize(receipt, Json), Json)!;
        Assert.Equal(id, actual.BrandResolution!.BrandId);
        var wire = JsonSerializer.SerializeToNode(receipt, Json)!.AsObject(); wire.Remove("brandResolution");
        Assert.Null(wire.Deserialize<SyncOperationReceipt>(Json)!.BrandResolution);
        Assert.Equal(5, (int)SyncEntityKind.Brand);
        Assert.Equal(0, (int)SyncEntityKind.Garment); Assert.Equal(4, (int)SyncEntityKind.WearLook);
    }
}
