using System.IO;
using System.Windows;
using System.Windows.Controls;
using Wardrobe.Domain;
using Wardrobe.Persistence;
namespace Wardrobe.App;
public partial class PreferencesView : UserControl
{
    private readonly DesktopPreferencesStore _store;
    public event EventHandler? CloseRequested;
    public event Action<DesktopPreferences>? Saved;
    public PreferencesView(DesktopPreferencesStore store)
    {
        _store = store; InitializeComponent(); DefaultOccasionBox.ItemsSource = FeatureOptions.Occasions;
        DefaultPaletteBox.ItemsSource = DesktopStyleOptions.Palettes; Load();
    }
    private void Load()
    { var current = _store.Read(); DefaultOccasionBox.SelectedValue = current.Occasion; DefaultPaletteBox.SelectedValue = current.Palette; PreferencesStatus.Text = _store.ReadNotice ?? ""; }
    private void Save_Click(object sender, RoutedEventArgs e) => Save(false);
    private void Reset_Click(object sender, RoutedEventArgs e) => Save(true);
    private void Save(bool reset)
    {
        try
        {
            if (reset) _store.Reset();
            else if (DefaultOccasionBox.SelectedValue is OutfitOccasion occasion && DefaultPaletteBox.SelectedValue is PaletteIntent palette) _store.Save(new(occasion, palette));
            else { PreferencesStatus.Text = "Elige una ocasión y una forma de combinar."; return; }
            Load(); PreferencesStatus.Text = "Preferencias guardadas en este ordenador."; Saved?.Invoke(_store.Read());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { PreferencesStatus.Text = "No se pudieron guardar. Tus preferencias anteriores se conservan; vuelve a intentarlo."; }
    }
    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);
}
public static class DesktopStyleOptions
{
    public static FeatureOption[] Palettes { get; } = [new(PaletteIntent.Balanced, "Fácil"), new(PaletteIntent.Related, "Tonal"), new(PaletteIntent.Accent, "Contraste")];
}
