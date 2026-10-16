using System.Text.Json;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Contracts.Tests;

public sealed class RecommendationContractsTests
{
    [Fact]
    public void LegacyJsonReadsUnknownAttributes()
    {
        var legacy = JsonSerializer.Deserialize<GarmentSnapshot>("{\"Id\":\"W1\",\"Category\":\"Camisa\",\"Photos\":[]}")!;
        Assert.Null(legacy.StyleAttributes);
        var attributes = new OutfitStyleAttributes(FootwearProfile.Minimalist, GarmentPattern.Solid, PatternPresence.Subtle, GarmentFitProfile.Regular);
        var restored = JsonSerializer.Deserialize<GarmentSnapshot>(JsonSerializer.Serialize(legacy with { StyleAttributes = attributes }))!;
        Assert.Equal(attributes, restored.StyleAttributes);
        Assert.Equal(0, new SyncPushRequest([SyncFixtures.GarmentOperation()]).RecommendationProtocol);
    }
}
