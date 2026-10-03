using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class WardrobeRulesTests
{
    [Fact]
    public void CategoryTaxonomyGroupsPantsShirtsAndShoes()
    {
        Assert.Equal(CategoryGroup.Bottoms, GarmentTaxonomy.GroupFor("Pantalón"));
        Assert.Equal(CategoryGroup.Tops, GarmentTaxonomy.GroupFor("Camiseta"));
        Assert.Equal(CategoryGroup.Footwear, GarmentTaxonomy.GroupFor("Zapatillas"));
    }

    [Fact]
    public void OliveGreenTrousersPreferLightTopAndNeutralShoes()
    {
        var trousers = Create("W100", "Pantalón", "Verde oliva");
        var creamShirt = Create("W101", "Camisa", "Blanco crema");
        var whiteShoes = Create("W102", "Zapatillas", "Blancas");
        var purpleShirt = Create("W103", "Camiseta", "Morada");

        var suggestions = OutfitRecommendationEngine.GetFor(trousers, [trousers, creamShirt, whiteShoes, purpleShirt]);

        Assert.Contains(suggestions, suggestion => suggestion.Item.Id == "W101");
        Assert.Contains(suggestions, suggestion => suggestion.Item.Id == "W102");
        Assert.True(suggestions.First(suggestion => suggestion.Item.Id == "W101").Score > suggestions.First(suggestion => suggestion.Item.Id == "W103").Score);
    }

    [Fact]
    public void RecommendationExplainsTheColorRelationship()
    {
        var trousers = Create("W110", "Pantalón", "Verde oliva");
        var shirt = Create("W111", "Camiseta", "Blanca");

        var suggestion = OutfitRecommendationEngine.GetFor(trousers, [trousers, shirt]).Single();

        Assert.Contains("neutro", suggestion.Reason, StringComparison.OrdinalIgnoreCase);
    }

    private static ClothingItem Create(string id, string category, string colors)
    {
        var item = ClothingItem.Create(id, category);
        item.SetStyleProfile(GarmentStyleProfile.Casual);
        item.Colors = colors;
        return item;
    }
}
