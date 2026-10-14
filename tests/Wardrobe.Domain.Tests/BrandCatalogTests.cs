using Wardrobe.Domain.Brands;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class BrandCatalogTests
{
    [Theory]
    [InlineData(" SCALPERS. ", "scalpers")]
    [InlineData("Massimo  Dutti", "massimodutti")]
    [InlineData("Ｓｃａｌｐｅｒｓ", "scalpers")]
    [InlineData(null, "")]
    [InlineData(" . - ", "")]
    public void NormalizesOnlyCaseUnicodeSpacingAndPunctuation(string? input, string expected)
        => Assert.Equal(expected, BrandCatalog.NormalizeKey(input));

    [Fact]
    public void ExplicitAliasResolvesWithoutTreatingEverySuffixAsEquivalent()
    {
        var scalpers = BrandCatalog.ResolveExact("Scalpers", BrandCatalog.Seeds)!;
        Assert.Equal(Guid.Parse("ed901001-a714-4000-8000-000000000003"), scalpers.Id);
        Assert.Equal(scalpers.Id, BrandCatalog.ResolveExact(" SCALPERS CO. ", BrandCatalog.Seeds)!.Id);
        Assert.Null(BrandCatalog.ResolveExact("Scalpers Studio", BrandCatalog.Seeds));
        Assert.Null(BrandCatalog.ResolveExact("...", BrandCatalog.Seeds));
    }

    [Fact]
    public void ExactMatchesPrecedePrefixesAndUsageBreaksTies()
    {
        var exact = new BrandDefinition(Guid.NewGuid(), "Sca", []);
        var scalpers = BrandCatalog.ResolveExact("Scalpers", BrandCatalog.Seeds)!;
        var other = new BrandDefinition(Guid.NewGuid(), "Scandinavian", []);
        var brands = new[] { other, scalpers, exact };
        var results = BrandSearch.Find("sca", brands, new Dictionary<Guid, int> { [scalpers.Id] = 9, [other.Id] = 2 });
        Assert.Equal(new[] { exact.Id, scalpers.Id, other.Id }, results.Select(b => b.Id));
        Assert.Single(BrandSearch.Find("Scalpers Co", brands, new Dictionary<Guid, int>()));
        Assert.Empty(BrandSearch.Find("missing", brands, new Dictionary<Guid, int>()));
    }

    [Fact]
    public void EmptySearchPrioritizesUsedBrandsAndLimitsToSix()
    {
        var nike = BrandCatalog.ResolveExact("Nike", BrandCatalog.Seeds)!;
        var results = BrandSearch.Find("", BrandCatalog.Seeds, new Dictionary<Guid, int> { [nike.Id] = 5 });
        Assert.Equal(6, results.Count);
        Assert.Equal(nike.Id, results[0].Id);
        Assert.Equal(6, results.Select(x => x.Id).Distinct().Count());
    }

    [Fact]
    public void TypoOnlySuggestsAndNeverResolvesAutomatically()
    {
        Assert.Null(BrandCatalog.ResolveExact("Scaplers", BrandCatalog.Seeds));
        Assert.Equal("Scalpers", Assert.Single(BrandSearch.Suggest("Scaplers", BrandCatalog.Seeds)).DisplayName);
        Assert.Empty(BrandSearch.Suggest("sca", BrandCatalog.Seeds));
        Assert.Empty(BrandSearch.Suggest("Scalpers Co.", BrandCatalog.Seeds));
        Assert.Empty(BrandSearch.Suggest("zzzz", BrandCatalog.Seeds));
    }

    [Fact]
    public void SuggestionDistanceRespectsLengthBoundaryAndMaximumThree()
    {
        var brands = new[] { "Zara", "Zoro", "Zarq", "Zari", "Zera", "Zora", "Zura" }
            .Select(name => new BrandDefinition(Guid.NewGuid(), name, [])).ToArray();
        Assert.DoesNotContain(BrandSearch.Suggest("Zaro", brands), b => b.DisplayName == "Zera");
        Assert.Equal(3, BrandSearch.Suggest("Zaro", brands).Count);
        Assert.Empty(BrandSearch.Suggest("Zar", brands));
    }

    [Fact]
    public void AmbiguousAliasNeverChoosesAnArbitraryBrand()
    {
        var brands = new[] { new BrandDefinition(Guid.NewGuid(), "Marca Uno", ["Común"]),
            new BrandDefinition(Guid.NewGuid(), "Marca Dos", ["Común"]) };
        Assert.Null(BrandCatalog.ResolveExact("Común", brands));
    }

    [Fact]
    public void OversizedSearchDoesNotAllocateAnUnboundedDistanceMatrix()
        => Assert.Empty(BrandSearch.Suggest(new string('a', 129), BrandCatalog.Seeds));
}
