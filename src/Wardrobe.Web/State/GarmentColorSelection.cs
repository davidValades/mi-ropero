using Wardrobe.Contracts;
using Wardrobe.Domain;

namespace Wardrobe.Web.State;

public sealed class GarmentColorSelection
{
    private readonly string? _initialPrimary;
    private readonly string[] _initialSecondary;
    private readonly List<string> _secondary = [];
    private bool _touched;
    private GarmentColorSelection(string? primary, IEnumerable<string> secondary, string? legacy)
    {
        PrimaryId = _initialPrimary = primary;
        _secondary.AddRange(secondary.Where(x => x != primary).Distinct());
        _initialSecondary = _secondary.ToArray();
        LegacyText = legacy;
    }

    public string? PrimaryId { get; private set; }
    public IReadOnlyList<string> SecondaryIds => _secondary.AsReadOnly();
    public string? LegacyText { get; }
    public bool HasChanges => _touched && (LegacyText is not null || PrimaryId != _initialPrimary || !_secondary.SequenceEqual(_initialSecondary));

    public static GarmentColorSelection From(GarmentSnapshot source)
    {
        var colors = Parse(source.Colors);
        var secondary = Parse(source.SecondaryColors);
        var primary = colors?.FirstOrDefault(x => secondary is null || !secondary.Contains(x));
        if (primary is not null && source.PrimaryColor is { } family && family != GarmentColorCatalog.Get(primary).Family)
            primary = null;
        var known = colors is not null && secondary is not null && colors.All(x => x == primary || secondary.Contains(x)) &&
            (primary is not null || source.PrimaryColor is null or ColorFamily.Unknown);
        var legacy = known ? null : string.Join(" · ", new[] { source.Colors, source.SecondaryColors }
            .Where(x => !string.IsNullOrWhiteSpace(x)));
        if (!known && string.IsNullOrEmpty(legacy) && source.PrimaryColor is { } f && f != ColorFamily.Unknown)
            legacy = $"Familia registrada: {GarmentLabels.Family(f)}";
        return new(primary, secondary ?? [], string.IsNullOrEmpty(legacy) ? null : legacy);
    }

    public void SelectPrimary(string? id)
    {
        if (id is not null) GarmentColorCatalog.Get(id);
        PrimaryId = id;
        _secondary.RemoveAll(x => x == id);
        _touched = true;
    }

    public void ToggleSecondary(string id)
    {
        GarmentColorCatalog.Get(id);
        if (id == PrimaryId) return;
        if (!_secondary.Remove(id)) _secondary.Add(id);
        _touched = true;
    }

    public GarmentSnapshot ApplyTo(GarmentSnapshot target)
    {
        if (!HasChanges) return target;
        var ids = (PrimaryId is null ? Enumerable.Empty<string>() : new[] { PrimaryId }).Concat(_secondary);
        return target with
        {
            PrimaryColor = PrimaryId is null ? ColorFamily.Unknown : GarmentColorCatalog.Get(PrimaryId).Family,
            Colors = Labels(ids), SecondaryColors = Labels(_secondary)
        };
    }

    private static string? Labels(IEnumerable<string> ids)
    {
        var text = string.Join(", ", ids.Select(x => GarmentColorCatalog.Get(x).Label));
        return text.Length == 0 ? null : text;
    }

    private static string[]? Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return [];
        var result = new List<string>();
        foreach (var token in raw.Split(','))
        {
            var color = GarmentColorCatalog.All.FirstOrDefault(x => string.Equals(x.Label, token.Trim(), StringComparison.OrdinalIgnoreCase));
            if (color is null) return null;
            result.Add(color.Id);
        }
        return result.Distinct().ToArray();
    }
}
