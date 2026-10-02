using System.Text.Json;
using System.Text.Json.Nodes;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Contracts.Tests;

public sealed class SyncContractTests
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);
    private static GarmentSnapshot StyleSnapshot() => new("W1", "Camisa", null, "Prueba", null,
        "L", "Algodón", null, "Azul", ColorFamily.Navy, null, null, null, 29.95m, null,
        Condition.New, Availability.Available, SleeveLength.Long, null, false, null, 0,
        [new("W1/front.webp", PhotoRole.Front, "front.jpeg", "W1/originals/front.jpeg", null, null, null)]);

    [Fact]
    public void LegacyGarmentWithoutStyleDeserializesAsUnknown()
    {
        var legacy = JsonSerializer.SerializeToNode(StyleSnapshot(), WebJson)!.AsObject();
        legacy.Remove("styleProfile");
        var result = JsonSerializer.Deserialize<GarmentSnapshot>(legacy.ToJsonString(), WebJson)!;
        var payload = JsonSerializer.SerializeToNode(result, WebJson)!;
        Assert.Equal(0, payload["styleProfile"]?.GetValue<int>());
        Assert.Equal("W1", result.Id);
        Assert.Equal("W1/front.webp", Assert.Single(result.Photos).RelativePath);
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    public void StyleProfileRoundTripsWithStableNumericValues(int style)
    {
        var incoming = JsonSerializer.SerializeToNode(StyleSnapshot(), WebJson)!.AsObject();
        incoming["styleProfile"] = style;
        var garment = JsonSerializer.Deserialize<GarmentSnapshot>(incoming.ToJsonString(), WebJson)!;
        var outgoing = JsonSerializer.SerializeToNode(garment, WebJson)!;
        Assert.Equal(style, outgoing["styleProfile"]?.GetValue<int>());
        Assert.Equal("L", garment.Size);
        Assert.Equal(29.95m, garment.Price);
        Assert.Equal("front.jpeg", Assert.Single(garment.Photos).SourceFileName);
    }

    [Fact]
    public void SyncOperationRoundTripsWithoutChangingItsIdempotencyKey()
    {
        var operation = SyncFixtures.GarmentOperation();

        var json = JsonSerializer.Serialize(operation);
        var roundTripped = JsonSerializer.Deserialize<SyncOperation>(json);

        Assert.Equal(operation, roundTripped);
        Assert.Equal(Guid.Parse("11111111-1111-1111-1111-111111111111"), roundTripped!.OperationId);
    }

    [Fact]
    public void PushRequestRejectsDuplicateOperationIds()
    {
        var operation = SyncFixtures.GarmentOperation();

        Assert.Throws<ArgumentException>(() => new SyncPushRequest([operation, operation]));
    }

    [Fact]
    public void PhotoSnapshotKeepsSeparateStudioAndOriginalChecksumMetadata()
    {
        var photo = new PhotoSnapshot(
            "W001/front.jpg",
            Wardrobe.Domain.PhotoRole.Front,
            "front.jpg",
            "original/W001/front.jpg",
            "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
            1200,
            "image/jpeg",
            "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
            2400,
            "image/jpeg");

        var roundTripped = JsonSerializer.Deserialize<PhotoSnapshot>(JsonSerializer.Serialize(photo));

        Assert.Equal("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", roundTripped!.Sha256);
        Assert.Equal("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", roundTripped.SourceSha256);
        Assert.Equal(2400, roundTripped.SourceBytes);
    }
}
