using Wardrobe.Domain;
using Wardrobe.Web.State;
using Xunit;

namespace Wardrobe.Web.Tests;

public class GarmentEditorSessionTests
{
    [Theory]
    [InlineData("29,95", "29.95")]
    [InlineData("29.95", "29.95")]
    [InlineData("0", "0")]
    public void PriceAcceptsCommaAndDot(string input, string expected)
    {
        var session = Open();
        session.Update(session.Values with { PriceText = input });
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), session.CaptureForSave(2026).Price);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("1,234.56")]
    [InlineData("1.2.3")]
    public void InvalidPriceIsRejected(string input)
    {
        var session = Open(); session.Update(session.Values with { PriceText = input });
        Assert.Throws<ArgumentException>(() => session.CaptureForSave(2026));
    }

    [Fact]
    public void BlankPriceIsUnknownAndZeroIsValid()
    {
        var session = Open(); session.Update(session.Values with { PriceText = "" });
        Assert.Null(session.CaptureForSave(2026).Price);
        session.Update(session.Values with { PriceText = "0" });
        Assert.Equal(0m, session.CaptureForSave(2026).Price);
    }

    [Fact]
    public void OnlyChangedFieldsAreReplaced()
    {
        var source = Open().Source with { Colors = "verde botella con dibujo", Season = "verano tropical", Notes = "  bordado  " };
        var session = GarmentEditorSession.Open(source);
        session.Update(session.Values with { Size = " XL " });
        var saved = session.CaptureForSave(2026);
        Assert.Equal(source with { Size = "XL" }, saved);
        Assert.Same(source.Photos, saved.Photos);
    }

    [Theory]
    [InlineData("Zara", "Zara", 0)]
    [InlineData("  Zara  ", "Zara", 0)]
    [InlineData("Mi Marca", "Mi Marca", 0)]
    [InlineData("", null, 1)]
    [InlineData("  ", null, 1)]
    [InlineData(null, null, 1)]
    public void ManualBrandEditDetachesMigratedReference(string? input, string? expected, int protocol)
    {
        var source = Open().Source with { Brand = "Scalpers", BrandId = Guid.Parse("ed901001-a714-4000-8000-000000000003"),
            BrandSelectionProtocol = 1 };
        var session = GarmentEditorSession.Open(source);
        session.Update(session.Values with { Brand = input });
        var saved = session.CaptureForSave(2026);
        Assert.Equal(expected, saved.Brand);
        Assert.Null(saved.BrandId);
        Assert.Equal(protocol, saved.BrandSelectionProtocol);
        Assert.Equal(source.Size, saved.Size);
        Assert.Same(source.Photos, saved.Photos);
    }

    [Theory]
    [InlineData("Scalpers")]
    [InlineData("  Scalpers  ")]
    public void UnchangedBrandKeepsCatalogSelectionWhenEditingSize(string brand)
    {
        var source = Open().Source with { Brand = "Scalpers", BrandId = Guid.Parse("ed901001-a714-4000-8000-000000000003"),
            BrandSelectionProtocol = 1 };
        var session = GarmentEditorSession.Open(source);
        session.Update(session.Values with { Size = "XL", Brand = brand });
        var saved = session.CaptureForSave(2026);
        Assert.Equal(source.BrandId, saved.BrandId);
        Assert.Equal("Scalpers", saved.Brand);
        Assert.Equal(1, saved.BrandSelectionProtocol);
        Assert.Equal("XL", saved.Size);
    }

    [Fact]
    public void LocalChangeWithoutVersionChangeIsDetected()
    {
        var session = Open();
        Assert.False(session.MatchesSource(session.Source with { Size = "M" }));
        Assert.True(session.MatchesSource(session.Source with { Photos = session.Source.Photos.ToArray() }));
    }

    [Fact]
    public void LegacyTagsAndColorsArePreserved()
    {
        var tags = GarmentTagSelection.From("verano tropical,  Invierno", GarmentEditValues.SeasonOptions);
        Assert.Equal("verano tropical,  Invierno", tags.ToText());
        tags.Select("Todo el año", true);
        Assert.DoesNotContain("Invierno", tags.ToText());
        Assert.Contains("verano tropical", tags.ToText());
    }

    [Theory]
    [InlineData("1900", true)]
    [InlineData("2027", true)]
    [InlineData("2028", false)]
    public void YearHasDomainBounds(string input, bool valid)
    {
        var session = Open(); session.Update(session.Values with { PurchaseYearText = input });
        if (valid) Assert.Equal(int.Parse(input), session.CaptureForSave(2026).PurchaseYear);
        else Assert.Throws<ArgumentException>(() => session.CaptureForSave(2026));
    }

    private static GarmentEditorSession Open() => GarmentEditorSession.Open(WebFixtures.OutfitReadyWardrobe().Garments["W001"]);
}
