using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.State;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class CatalogBrowseStateTests
{
    private static GarmentSnapshot[] Catalog()
    {
        var sample = WebFixtures.EditingWardrobe().Garments.Values.ToList();
        sample.Add(sample[0] with { Id = "U1", Category = "Inventado", Availability = Availability.Laundry });
        sample.Add(sample[0] with { Id = "D1", IsDeleted = true });
        return sample.ToArray();
    }
    [Fact] public void FamiliesIncludeUnknownAndUnavailableButExcludeDeleted()
    {
        var catalog = Catalog(); var tiles = new CatalogBrowseState().Families(catalog);
        Assert.Equal(["Arriba", "Pantalones", "Calzado", "Abrigos", "Baño", "Otros"], tiles.Select(t => t.Label));
        Assert.Equal(catalog.Count(i => !i.IsDeleted), tiles.Sum(t => t.Count));
        Assert.Equal(2, tiles.Single(t => t.Family == WardrobeFamily.Other).Count);
    }
    [Fact] public void SearchFromFamiliesIsGlobalAndClearingRestoresFamilies()
    {
        var browse = new CatalogBrowseState { Query = "camisa" };
        Assert.False(browse.ShowsFamilies);
        Assert.Single(browse.Filter(Catalog()));
        browse.Query = ""; Assert.True(browse.ShowsFamilies);
    }
    [Fact] public void FamilySearchStaysScoped()
    {
        var browse = new CatalogBrowseState(); browse.SelectFamily(WardrobeFamily.Bottoms); browse.Query = "camisa";
        Assert.Empty(browse.Filter(Catalog()));
        browse.Query = ""; Assert.False(browse.ShowsFamilies);
        Assert.Single(browse.Filter(Catalog()));
        browse.BackToFamilies(); Assert.True(browse.ShowsFamilies); Assert.Null(browse.Category);
    }
    [Fact] public void BasePickerOnlyShowsAvailableSupportedGarments()
    {
        var browse = new CatalogBrowseState { AvailableOnly = true }; browse.ShowAll();
        Assert.DoesNotContain(browse.Filter(Catalog()), i => i.Availability != Availability.Available || GarmentTaxonomy.GroupFor(i.Category) is CategoryGroup.Unknown or CategoryGroup.Accessories);
    }
}
