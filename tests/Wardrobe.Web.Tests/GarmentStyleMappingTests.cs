using Wardrobe.Domain;
using Wardrobe.Web.State;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class GarmentStyleMappingTests
{
    [Theory]
    [InlineData(GarmentStyleProfile.Unknown)]
    [InlineData(GarmentStyleProfile.SmartCasual)]
    [InlineData(GarmentStyleProfile.Training)]
    public void WebMappingKeepsProfileAndLegacyUnknown(GarmentStyleProfile profile)
    {
        var source = WebFixtures.OutfitReadyWardrobe().Garments["W001"] with { StyleProfile = profile };
        var result = WebCatalogMapper.ToDomain(source);
        Assert.Equal(profile, result.StyleProfile);
        Assert.Equal("W001", result.Id); Assert.Equal("L", result.Size);
        Assert.Single(result.Photos);
    }
}
