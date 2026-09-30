using System.Text.Json;
using Wardrobe.Contracts;
using Xunit;

namespace Wardrobe.Contracts.Tests;

public sealed class SyncContractTests
{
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
