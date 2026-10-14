using System.Globalization;
using System.Text.RegularExpressions;
using Wardrobe.Contracts;

namespace Wardrobe.Web.State;

/// <summary>Lossless draft: only explicitly changed inputs are normalized.</summary>
public sealed class GarmentEditorSession
{
    private GarmentEditValues _original;
    private GarmentEditorSession(GarmentSnapshot source)
    {
        Source = source; Values = _original = GarmentEditValues.From(source); Colors = GarmentColorSelection.From(source);
    }
    public static GarmentEditorSession Open(GarmentSnapshot source) => new(source);
    public GarmentSnapshot Source { get; private set; }
    public GarmentEditValues Values { get; private set; }
    public GarmentColorSelection Colors { get; private set; }
    public BrandSelectionSession? Brands { get; private set; }
    public bool IsDirty => Values != _original || Colors.HasChanges || Brands is { HasChanges: true } or { HasUnresolvedSearch: true };
    public void EnableBrandSelection(IReadOnlyList<BrandSnapshot> catalog)
    {
        if (Brands is null) Brands = BrandSelectionSession.Open(Source, catalog);
        else Brands.Refresh(catalog);
    }
    public void Update(GarmentEditValues values) => Values = values;
    internal void MarkSaved(GarmentSnapshot saved)
    {
        Source = saved; Values = _original = GarmentEditValues.From(saved); Colors = GarmentColorSelection.From(saved);
        Brands = null;
    }
    public bool MatchesSource(GarmentSnapshot current) => Source with { Photos = current.Photos } == current && Source.Photos.SequenceEqual(current.Photos);

    internal bool RebaseBrandProjection(GarmentSnapshot current, IReadOnlyList<BrandSnapshot> catalog)
    {
        if (Source.BrandId is not { } id || current.BrandId != id || current.Version <= Source.Version ||
            BrandDisplayResolver.ResolveId(id, catalog.ToDictionary(b => b.Id)) is not { } brand || current.Brand != brand.DisplayName ||
            Source with { Brand = current.Brand, Version = current.Version, Photos = current.Photos } != current || !Source.Photos.SequenceEqual(current.Photos))
            return false;
        // Only the server's proven canonical name/version projection may move the baseline.
        // Any other metadata, laundry or photo change still requires explicit conflict review.
        if (Values.Brand == _original.Brand) Values = Values with { Brand = current.Brand };
        _original = _original with { Brand = current.Brand };
        Source = current;
        Brands?.Refresh(catalog);
        return true;
    }

    public GarmentSnapshot CaptureForSave(int currentYear)
    {
        if (string.IsNullOrWhiteSpace(Values.Category)) throw new ArgumentException("La categoría es obligatoria.", nameof(Values.Category));
        if (!Enum.IsDefined(Values.Condition) || !Enum.IsDefined(Values.Availability) || !Enum.IsDefined(Values.SleeveLength) || !Enum.IsDefined(Values.StyleProfile))
            throw new ArgumentException("Selecciona un estado, disponibilidad, mangas y estilo válidos.");
        var price = Source.Price;
        if (Values.PriceText != _original.PriceText)
        {
            var text = Values.PriceText.Trim();
            if (text.Length == 0) price = null;
            else if (!Regex.IsMatch(text, @"^\d+([.,]\d{1,2})?$", RegexOptions.CultureInvariant) ||
                !decimal.TryParse(text.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed))
                throw new ArgumentException("Precio: usa un importe positivo con coma o punto decimal, sin separadores de miles.", nameof(Values.PriceText));
            else price = parsed;
        }
        var year = Source.PurchaseYear;
        if (Values.PurchaseYearText != _original.PurchaseYearText)
        {
            var text = Values.PurchaseYearText.Trim();
            if (text.Length == 0) year = null;
            else if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed < 1900 || parsed > currentYear + 1)
                throw new ArgumentException($"Año: introduce un valor entre 1900 y {currentYear + 1}.", nameof(Values.PurchaseYearText));
            else year = parsed;
        }
        var brand = Changed(Values.Brand, _original.Brand);
        var brandChanged = brand != Source.Brand;
        var selection = Brands?.Capture();
        var selected = Brands?.HasChanges == true;
        if (selected) brand = selection!.DisplayName;
        return Colors.ApplyTo(Source with
        {
            Category = Values.Category == _original.Category ? Source.Category : Values.Category.Trim(),
            Subcategory = Changed(Values.Subcategory, _original.Subcategory), Brand = brand,
            BrandId = selected ? selection!.BrandId : brandChanged ? null : Source.BrandId,
            BrandSelectionProtocol = selected ? 1 : brandChanged ? brand is null ? 1 : 0 : Source.BrandSelectionProtocol,
            Model = Changed(Values.Model, _original.Model), Size = Changed(Values.Size, _original.Size),
            Materials = Changed(Values.Materials, _original.Materials), Fit = Changed(Values.Fit, _original.Fit),
            Season = Changed(Values.Season, _original.Season), Uses = Changed(Values.Uses, _original.Uses), Notes = Changed(Values.Notes, _original.Notes),
            Price = price, PurchaseYear = year, Condition = Values.Condition, Availability = Values.Availability,
            SleeveLength = Values.SleeveLength, StyleProfile = Values.StyleProfile
        });
    }
    private static string? Changed(string? value, string? original) => value == original ? original : string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
