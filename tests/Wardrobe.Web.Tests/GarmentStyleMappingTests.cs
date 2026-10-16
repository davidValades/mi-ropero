using Wardrobe.Domain;
using Wardrobe.Web.State;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class GarmentStyleMappingTests
{
    [Fact]
    public void OptionalAttributesSurviveMappingWithoutReinterpretingOriginalText()
    {
        var source = WebFixtures.OutfitReadyWardrobe().Garments["W001"] with {
            Materials = "sin especificar", Fit = "texto original",
            StyleAttributes = OutfitStyleAttributes.Unknown with { Pattern = GarmentPattern.Stripes } };
        var item = WebCatalogMapper.ToDomain(source);
        Assert.Equal(source.StyleAttributes, item.StyleAttributes);
        Assert.Equal("sin especificar", item.Materials);
        Assert.Equal("texto original", item.Fit);
        Assert.Equal(OutfitStyleAttributes.Unknown, WebCatalogMapper.ToDomain(source with { StyleAttributes = null }).StyleAttributes);
    }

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
