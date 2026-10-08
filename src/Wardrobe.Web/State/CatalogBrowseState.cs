using Wardrobe.Contracts;
using Wardrobe.Domain;

namespace Wardrobe.Web.State;

public enum WardrobeFamily { Tops, Bottoms, Footwear, Outerwear, Swimwear, Other }
public sealed record CatalogFamilyTile(WardrobeFamily Family, string Label, int Count, GarmentSnapshot? Representative);

public sealed class CatalogBrowseState(TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private bool _showAll;
    public string? Query { get; set; }
    public string? Category { get; set; }
    public WardrobeFamily? Family { get; private set; }
    public bool AvailableOnly { get; set; }
    public bool ShowsFamilies => !_showAll && Family is null && string.IsNullOrWhiteSpace(Query);
    public void SelectFamily(WardrobeFamily family) { Family = family; Category = null; Query = null; _showAll = false; }
    public void ShowAll() { Family = null; Category = null; _showAll = true; }
    public void BackToFamilies() { Family = null; Category = null; Query = null; _showAll = false; }
    public IReadOnlyList<CatalogFamilyTile> Families(IEnumerable<GarmentSnapshot> garments, IReadOnlyDictionary<WardrobeFamily, string?>? covers = null) => Enum.GetValues<WardrobeFamily>()
        .Select(f => (Family: f, Members: Eligible(garments).Where(g => FamilyFor(g.Category) == f).OrderBy(g => g.Id, StringComparer.Ordinal).ToArray()))
        .Where(g => g.Members.Length > 0)
        .Select(g => new CatalogFamilyTile(g.Family, Label(g.Family), g.Members.Length,
            covers is not null ? g.Members.FirstOrDefault(i => covers.TryGetValue(g.Family, out var id) && i.Id == id) :
            g.Members.FirstOrDefault(i => i.Photos.Any(p => p.Role == PhotoRole.Front && !string.IsNullOrWhiteSpace(p.Sha256))) ?? g.Members[0])).ToArray();
    public IReadOnlyList<GarmentSnapshot> Filter(IEnumerable<GarmentSnapshot> garments) => Scoped(garments)
        .Where(g => new CatalogFilter(Query, Category).Matches(WebCatalogMapper.ToDomain(g)))
        .OrderBy(g => g.Category, StringComparer.CurrentCulture).ThenBy(g => g.Id, StringComparer.Ordinal).ToArray();
    public IReadOnlyList<string> Categories(IEnumerable<GarmentSnapshot> garments) => Scoped(garments).Select(g => g.Category)
        .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCulture).ToArray();
    private IEnumerable<GarmentSnapshot> Scoped(IEnumerable<GarmentSnapshot> garments) => Eligible(garments).Where(g => Family is null || FamilyFor(g.Category) == Family);
    private IEnumerable<GarmentSnapshot> Eligible(IEnumerable<GarmentSnapshot> garments) => garments.Where(g => !g.IsDeleted &&
        (!AvailableOnly || LaundryPolicy.EffectiveAvailability(g.Availability, g.Laundry, _clock.GetUtcNow()) == Availability.Available && FamilyFor(g.Category) != WardrobeFamily.Other));
    public static WardrobeFamily FamilyFor(string category) => GarmentTaxonomy.GroupFor(category) switch
    {
        CategoryGroup.Tops => WardrobeFamily.Tops, CategoryGroup.Bottoms => WardrobeFamily.Bottoms,
        CategoryGroup.Footwear => WardrobeFamily.Footwear, CategoryGroup.Outerwear => WardrobeFamily.Outerwear,
        CategoryGroup.Swimwear => WardrobeFamily.Swimwear, _ => WardrobeFamily.Other
    };
    public static string Label(WardrobeFamily family) => family switch
    {
        WardrobeFamily.Tops => "Arriba", WardrobeFamily.Bottoms => "Pantalones", WardrobeFamily.Footwear => "Calzado",
        WardrobeFamily.Outerwear => "Abrigos", WardrobeFamily.Swimwear => "Baño", _ => "Otros"
    };
}
