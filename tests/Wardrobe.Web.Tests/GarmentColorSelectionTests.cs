using Wardrobe.Domain;
using Wardrobe.Web.State;
using Xunit;

namespace Wardrobe.Web.Tests;

public class GarmentColorSelectionTests
{
    [Fact]
    public void MultipleLegacyColorsWithoutSecondaryRolesStayVisible()
    {
        var source = WebFixtures.OutfitReadyWardrobe().Garments["W001"] with { Colors = "Verde, Blanco", SecondaryColors = null };
        var selection = GarmentColorSelection.From(source);
        Assert.Contains("Verde, Blanco", selection.LegacyText);
        Assert.Equal(source, selection.ApplyTo(source));
    }
    [Fact]
    public void UnknownLegacyTextSurvivesUnrelatedSave()
    {
        var source = WebFixtures.OutfitReadyWardrobe().Garments["W001"] with
        { Colors = "verde botella con dibujo", SecondaryColors = "puntitos dorados" };
        var colors = GarmentColorSelection.From(source);
        Assert.False(colors.HasChanges);
        Assert.Contains("verde botella con dibujo", colors.LegacyText);
        var saved = colors.ApplyTo(source with { Size = "XL" });
        Assert.Equal(source.Colors, saved.Colors);
        Assert.Equal(source.PrimaryColor, saved.PrimaryColor);
        Assert.Equal(source.SecondaryColors, saved.SecondaryColors);
        Assert.Equal("XL", saved.Size);
    }

    [Fact]
    public void SecondaryOnlyDoesNotBecomePrimary()
    {
        var source = WebFixtures.OutfitReadyWardrobe().Garments["W001"];
        var colors = GarmentColorSelection.From(source);
        colors.SelectPrimary(null);
        colors.ToggleSecondary("blanco");
        var saved = colors.ApplyTo(source);
        Assert.Equal(ColorFamily.Unknown, saved.PrimaryColor);
        Assert.Equal("Blanco", saved.Colors);
        Assert.Equal("Blanco", saved.SecondaryColors);
    }

    [Fact]
    public void PrimaryAndSecondaryCannotRepeat()
    {
        var source = WebFixtures.OutfitReadyWardrobe().Garments["W001"];
        var colors = GarmentColorSelection.From(source);
        colors.SelectPrimary("azul-cielo");
        colors.ToggleSecondary("azul-cielo");
        Assert.Empty(colors.SecondaryIds);
        colors.ToggleSecondary("blanco");
        colors.SelectPrimary("blanco");
        Assert.Empty(colors.SecondaryIds);
        Assert.Equal(ColorFamily.White, colors.ApplyTo(source).PrimaryColor);
    }
}
