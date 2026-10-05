using System.Globalization;
using Wardrobe.Contracts;
using Wardrobe.Domain;

namespace Wardrobe.Web.State;

public sealed record GarmentEditValues(string Category, string? Subcategory, string? Brand, string? Model,
    string? Size, string? Materials, string? Fit, string? Season, string? Uses, string? Notes,
    string PriceText, string PurchaseYearText, Condition Condition, Availability Availability,
    SleeveLength SleeveLength, GarmentStyleProfile StyleProfile)
{
    public static IReadOnlyList<string> SeasonOptions { get; } = Array.AsReadOnly(new[] { "Primavera", "Verano", "Otoño", "Invierno", "Todo el año" });
    public static IReadOnlyList<string> OccasionOptions { get; } = Array.AsReadOnly(new[] { "Casual", "Trabajo", "Arreglado", "Deporte", "Playa/piscina" });
    public static GarmentEditValues From(GarmentSnapshot x) => new(x.Category, x.Subcategory, x.Brand, x.Model,
        x.Size, x.Materials, x.Fit, x.Season, x.Uses, x.Notes,
        x.Price?.ToString(CultureInfo.InvariantCulture) ?? "", x.PurchaseYear?.ToString(CultureInfo.InvariantCulture) ?? "",
        x.Condition, x.Availability, x.SleeveLength, x.StyleProfile);
}

public sealed class GarmentTagSelection
{
    private readonly string? _raw;
    private readonly IReadOnlyList<string> _known;
    private readonly List<string> _additional = [];
    private readonly HashSet<string> _selected = new(StringComparer.OrdinalIgnoreCase);
    private bool _changed;
    private GarmentTagSelection(string? raw, IReadOnlyList<string> known)
    {
        _raw = raw; _known = known;
        foreach (var token in (raw ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var found = known.FirstOrDefault(x => string.Equals(x, token.Trim(), StringComparison.OrdinalIgnoreCase));
            if (found is null) _additional.Add(token.Trim()); else _selected.Add(found);
        }
    }
    public static GarmentTagSelection From(string? raw, IReadOnlyList<string> known) => new(raw, known);
    public bool IsSelected(string label) => _selected.Contains(label);
    public string AdditionalText => string.Join(", ", _additional);
    public void SetAdditional(string? text)
    {
        _additional.Clear(); _additional.AddRange((text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        _changed = true;
    }
    public void Select(string label, bool enabled)
    {
        if (!_known.Contains(label)) throw new ArgumentException("Opción desconocida.", nameof(label));
        if (enabled)
        {
            if (label == "Todo el año") _selected.Clear(); else _selected.Remove("Todo el año");
            _selected.Add(label);
        }
        else _selected.Remove(label);
        _changed = true;
    }
    public string? ToText()
    {
        if (!_changed) return _raw;
        var text = string.Join(", ", _known.Where(_selected.Contains).Concat(_additional));
        return text.Length == 0 ? null : text;
    }
}
