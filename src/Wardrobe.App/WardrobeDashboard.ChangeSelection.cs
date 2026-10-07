using System.IO;
using System.Windows;
using System.Windows.Controls;
using Wardrobe.Domain;
using Wardrobe.Persistence;
namespace Wardrobe.App;
public partial class WardrobeDashboard
{
    private readonly HashSet<OutfitSlot> _markedPieces = [];
    private PaletteIntent _builderIntent = PaletteIntent.Balanced;
    private bool _renderingPalette;
    private void ApplyInitialBuilderPreferences()
    {
        var store = new DesktopPreferencesStore(Path.GetDirectoryName(_photosRoot)!); var preferences = store.Read();
        // A saved user choice wins. Without one, retain the established garment-context
        // occasion; blank/manual drafts still begin with the Daily default.
        if (store.HasSavedPreferences || _composer?.Reference is null) _composer?.SetOccasion(preferences.Occasion);
        _builderIntent = preferences.Palette; _markedPieces.Clear();
    }
    private bool CanMark(OutfitSlot slot) => _composer is not null && !_composer.IsLocked(slot) && _composer.Selected(slot) is { } item && item.Id != _composer.Reference?.Id;
    private void AddChangeChoice(Panel body, OutfitSlot slot)
    {
        if (!CanMark(slot)) _markedPieces.Remove(slot);
        var choice = new CheckBox { Name = "ChangePieceChoice", Content = "Cambiar esta pieza en la próxima idea", Tag = slot,
            IsEnabled = CanMark(slot), IsChecked = _markedPieces.Contains(slot), Margin = new(0, 6, 0, 8) };
        choice.Checked += (_, _) => { if (CanMark(slot)) _markedPieces.Add(slot); RenderChangeControls(); };
        choice.Unchecked += (_, _) => { _markedPieces.Remove(slot); RenderChangeControls(); };
        body.Children.Add(choice);
    }
    private void RenderChangeControls()
    {
        _renderingPalette = true;
        try { BuilderPaletteBox.ItemsSource = DesktopStyleOptions.Palettes; BuilderPaletteBox.SelectedValue = _builderIntent; }
        finally { _renderingPalette = false; }
        ShufflePiecesButton.IsEnabled = _markedPieces.Any(CanMark);
        ShufflePiecesButton.Content = _markedPieces.Any(CanMark) ? "Cambiar piezas marcadas" : "Marca las piezas que quieras cambiar";
    }
    private void BuilderPalette_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_renderingPalette || BuilderPaletteBox.SelectedValue is not PaletteIntent intent) return;
        _builderIntent = intent; RenderChangeControls();
    }
    private int ChangeOnlyPieces(IEnumerable<OutfitSlot> slots)
    {
        if (_composer is null) return 0;
        var marked = slots.Where(CanMark).ToHashSet(); if (marked.Count == 0) return 0;
        var locks = _composer.ActiveSlots.ToDictionary(slot => slot, _composer.IsLocked);
        try
        {
            foreach (var slot in _composer.ActiveSlots.Where(slot => !marked.Contains(slot))) _composer.SetLocked(slot, true);
            return _composer.ChangeUnlocked(_builderIntent);
        }
        finally { foreach (var pair in locks) _composer.SetLocked(pair.Key, pair.Value); }
    }
}
