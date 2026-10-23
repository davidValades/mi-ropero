using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Wardrobe.Domain;

namespace Wardrobe.App;

public partial class MainWindow
{
    private ColorFamily? _paletteColor;
    private bool _paletteNeedsRefresh = true;

    private void RefreshPalette()
    {
        if (_selectedItem is null) return;
        _paletteNeedsRefresh = false;
        var baseColor = GarmentColor.For(_selectedItem);
        var swatch = ColorGuideOptions.All.FirstOrDefault(c => c.Family == baseColor);
        PaletteBaseSwatch.Background = swatch?.Swatch ?? Brushes.Transparent;
        PaletteBaseText.Text = baseColor == ColorFamily.Unknown ? "Indica el color principal en la ficha" :
            $"Color base: {swatch?.Label}" + (_selectedItem.PrimaryColor is null ? " · automático" : "");
        PaletteHint.Text = "Pulsa un color para ver tus prendas compatibles, sin cambiar la prenda base. Los recuentos incluyen solo ropa disponible y tipos compatibles." +
            (_selectedItem.PrimaryColor is null ? " El color automático procede del texto: revísalo si hay logos o estampados." : "") +
            " Son sugerencias orientativas; revisa también el estilo y los estampados.";
        var wardrobe = _allRows.Select(r => r.Item).ToArray();
        var suggestions = OutfitRecommendationEngine.GetFor(_selectedItem, wardrobe);
        var counts = suggestions.GroupBy(s => GarmentColor.For(s.Item)).ToDictionary(g => g.Key, g => g.Count());
        PaletteGroups.ItemsSource = ContextualPalette.For(baseColor).GroupBy(c => c.Intent).Select(g => new PaletteGroupRow(
            g.Key switch { PaletteIntent.Balanced => "Fácil y equilibrada", PaletteIntent.Related => "Misma familia y tonos cercanos", _ => "Contraste y acento" },
            g.Key switch { PaletteIntent.Balanced => "Neutros que dejan destacar la prenda base.", PaletteIntent.Related => "Para un conjunto tonal o una transición suave.", _ => "Para dar protagonismo a una pieza del conjunto." },
            g.Select(c =>
            {
                var color = ColorGuideOptions.All.Single(option => option.Family == c.Color);
                return new PaletteChipRow(c.Color, color.Label, color.Swatch, counts.GetValueOrDefault(c.Color), c.Reason, _paletteColor == c.Color);
            }).ToList())).ToList();
        var matches = _paletteColor is ColorFamily selected ? suggestions.Where(s => GarmentColor.For(s.Item) == selected).ToList() : suggestions.ToList();
        RecommendationsList.ItemsSource = matches.Select(s => new SuggestionRow(s, _photosRoot)).ToList();
        ClearPaletteButton.Visibility = _paletteColor is null ? Visibility.Collapsed : Visibility.Visible;
        if (_selectedItem.Availability != Availability.Available)
            PaletteResultText.Text = "La prenda base no está disponible. Puedes consultar los colores orientativos; cambia su disponibilidad para obtener propuestas con tu ropa.";
        else if (_paletteColor is ColorFamily selectedColor)
        {
            var label = ColorGuideOptions.All.Single(c => c.Family == selectedColor).Label;
            PaletteResultText.Text = matches.Count == 0 ? $"{label}: No tienes prendas disponibles de este color y de un tipo compatible." :
                $"{label} · {matches.Count} prenda(s) compatible(s). Pulsa su foto para ampliar.";
        }
        else PaletteResultText.Text = matches.Count == 0 ? "No hay prendas disponibles de un tipo compatible." :
            $"Todas las sugerencias: {matches.Count} prendas compatibles. " +
            (baseColor == ColorFamily.Unknown ? "Indica el color principal para obtener una paleta personalizada." : "Elige un color para centrarte en ese tono.");
    }

    private void PaletteColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ColorFamily color }) return;
        _paletteColor = color;
        RefreshPalette();
    }

    private void ClearPalette_Click(object sender, RoutedEventArgs e) { _paletteColor = null; RefreshPalette(); }
    private void GoToPalette_Click(object sender, RoutedEventArgs e)
    { GarmentOutfitTab.IsChecked = true; ContextualPalettePanel.BringIntoView(new Rect(0, 0, ContextualPalettePanel.ActualWidth, 100)); }
}

public sealed record PaletteGroupRow(string Title, string Description, IReadOnlyList<PaletteChipRow> Colors);
public sealed record PaletteChipRow(ColorFamily Family, string Label, SolidColorBrush Swatch, int Count, string Reason, bool IsSelected)
{
    public string CountLabel => Count == 0 ? "No tienes prendas" : $"{Count} disponibles";
    public string AccessibleLabel => $"{Label} · {CountLabel}";
}
