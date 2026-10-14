using Wardrobe.Contracts;
using Wardrobe.Domain.Brands;

namespace Wardrobe.Web.State;

/// <summary>A reversible selection, not a persistent catalogue mutation.</summary>
public sealed class BrandSelectionSession
{
    private readonly BrandSelectionSnapshot _original;
    private IReadOnlyList<BrandSnapshot> _catalog;
    private bool _searched;
    private BrandSelectionSession(GarmentSnapshot garment, IReadOnlyList<BrandSnapshot> brands)
    {
        _original = new(garment.BrandId, garment.Brand);
        Selected = _original;
        SearchText = garment.Brand ?? "";
        _catalog = brands;
        Refresh(brands);
    }

    public static BrandSelectionSession Open(GarmentSnapshot garment, IReadOnlyList<BrandSnapshot> brands) => new(garment, brands);
    public string SearchText { get; private set; }
    public BrandSelectionSnapshot? Selected { get; private set; }
    public BrandSnapshot? PendingNewBrand { get; private set; }
    public bool HasUnresolvedSearch => _searched;
    public bool HasChanges { get; private set; }
    private IReadOnlyList<BrandDefinition> Definitions => _catalog.Where(b => b.MergedIntoId is null)
        .Select(b => new BrandDefinition(b.Id, b.DisplayName, b.Aliases)).ToArray();
    public IReadOnlyList<BrandSnapshot> Suggestions => BrandSearch.Suggest(SearchText, Definitions)
        .Select(b => _catalog.Single(s => s.Id == b.Id)).ToArray();
    public IReadOnlyList<BrandSnapshot> Find(IReadOnlyDictionary<Guid, int> usage) => BrandSearch.Find(SearchText, Definitions, usage)
        .Select(b => _catalog.Single(s => s.Id == b.Id)).ToArray();

    public void Search(string text) { SearchText = text; _searched = true; }
    public void Select(BrandSnapshot brand)
    {
        if (brand.MergedIntoId is not null) throw new ArgumentException("Selecciona la marca de destino.", "Brand");
        Selected = new(brand.Id, brand.DisplayName); SearchText = brand.DisplayName; _searched = false;
        PendingNewBrand = PendingNewBrand?.Id == brand.Id ? PendingNewBrand :
            brand.Version == 0 && !BrandCatalog.Seeds.Any(b => b.Id == brand.Id) ? brand : null;
        HasChanges = Selected != _original;
    }
    public void Clear()
    {
        Selected = new(null, null); SearchText = ""; _searched = false; PendingNewBrand = null;
        HasChanges = _original.BrandId is not null || !string.IsNullOrWhiteSpace(_original.DisplayName);
    }
    public void ConfirmNew(string displayName)
    {
        var name = displayName.Trim(); var key = BrandCatalog.NormalizeKey(name);
        if (name.Length > 128 || key.Length == 0) throw new ArgumentException("Introduce una marca de hasta 128 caracteres.", "Brand");
        var exact = BrandCatalog.ResolveExact(name, Definitions);
        if (exact is not null) { Select(_catalog.Single(b => b.Id == exact.Id)); return; }
        var brand = new BrandSnapshot(Guid.NewGuid(), name, key, [], 0);
        Select(brand); PendingNewBrand = brand;
    }
    public BrandSelectionSnapshot Capture()
    {
        if (HasUnresolvedSearch) throw new ArgumentException("Selecciona una marca, confirma una nueva o elige Sin marca.", "Brand");
        return Selected ?? new(null, null);
    }
    public void Refresh(IReadOnlyList<BrandSnapshot> brands)
    {
        _catalog = brands;
        if (Selected?.BrandId is not { } id) return;
        var resolved = BrandDisplayResolver.ResolveId(id, brands.ToDictionary(b => b.Id));
        if (resolved is null) return;
        Selected = new(resolved.Id, resolved.DisplayName);
        if (!_searched) SearchText = resolved.DisplayName;
    }
}
