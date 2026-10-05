using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Domain.Tests;

public class GarmentColorCatalogTests
{
    [Theory]
    [InlineData("azul-cielo", ColorFamily.LightBlue)]
    [InlineData("azul-marino", ColorFamily.Navy)]
    [InlineData("marfil", ColorFamily.Cream)]
    [InlineData("oliva-oscuro", ColorFamily.Green)]
    [InlineData("oro", ColorFamily.Yellow)]
    public void ToneUsesExistingFamily(string id, ColorFamily family) =>
        Assert.Equal(family, GarmentColorCatalog.Get(id).Family);

    [Fact]
    public void InvalidToneCannotBeApplied() => Assert.Throws<ArgumentException>(() => GarmentColorCatalog.Get("inventado"));
}
