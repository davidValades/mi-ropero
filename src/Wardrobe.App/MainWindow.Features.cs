using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Wardrobe.Domain;

namespace Wardrobe.App;

public partial class MainWindow
{
    private bool _featuresReady;
    private bool _mediaBusy;
    private WardrobeDashboard? _dashboardBehindPhoto;

    private static System.Windows.Media.Imaging.BitmapImage? LoadPreview(string? path)
    {
        if (path is null) return null;
        try
        {
            return PhotoBitmapLoader.Load(path, 640);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { return null; }
    }

    private void InitializeFeatures()
    {
        AvailabilityBox.ItemsSource = FeatureOptions.Availabilities;
        SleeveBox.ItemsSource = FeatureOptions.Sleeves;
        StyleProfileBox.ItemsSource = FeatureOptions.StyleProfiles;
        SeasonBox.ItemsSource = FeatureOptions.Seasons;
        PrimaryColorBox.ItemsSource = new[] { new FeatureOption(null, "Automático · según descripción"), new FeatureOption(ColorFamily.Unknown, "Sin identificar") }
            .Concat(ColorGuideOptions.All.Select(c => new FeatureOption(c.Family, c.Label)));
        AvailabilityFilter.ItemsSource = new[] { new FeatureOption(null, "Toda disponibilidad") }.Concat(FeatureOptions.Availabilities);
        SleeveFilter.ItemsSource = new[] { new FeatureOption(null, "Todas las mangas") }.Concat(FeatureOptions.Sleeves);
        ColorFilter.ItemsSource = new[] { new FeatureOption(null, "Todos los colores"), new FeatureOption(ColorFamily.Unknown, "Color sin identificar") }
            .Concat(ColorGuideOptions.All.Select(c => new FeatureOption(c.Family, c.Label)));
        SeasonFilter.ItemsSource = new[] { "Todas las temporadas" }.Concat(FeatureOptions.Seasons);
        _featuresReady = true;
        ClearFilters_Click(this, new RoutedEventArgs());
    }

    private void ExtraFilter_Changed(object sender, SelectionChangedEventArgs e) => NavigationFilterChanged();
    private void ExtraFilter_TextChanged(object sender, TextChangedEventArgs e) => NavigationFilterChanged();

    private void ClearFilters_Click(object sender, RoutedEventArgs e)
    {
        if (!_featuresReady) return;
        _featuresReady = false;
        SearchBox.Text = OccasionFilter.Text = "";
        foreach (var box in new System.Windows.Controls.Primitives.Selector[] { CategoryFilter, ConditionFilter, AvailabilityFilter, ColorFilter, SleeveFilter, SeasonFilter }) box.SelectedIndex = 0;
        _featuresReady = true;
        ApplyFilters();
    }

    private void UpdateWearSummary()
    {
        if (_selectedItem is null) return;
        var stats = _store.GetWearStats(_selectedItem);
        var today = DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
        var usedToday = _store.GetWearHistory().Any(h => h.ItemId == _selectedItem.Id && h.Date == today);
        var summary = $"{stats.Count} usos registrados · Último: {stats.LastWorn?.ToString("dd/MM/yyyy") ?? "sin uso registrado"}\n" +
            (stats.CostPerWear is decimal cost ? $"Coste por uso: {cost:0.00} €" : "Coste por uso: añade el precio y registra un uso.");
        ActivityAvailabilityText.Text = FeatureOptions.AvailabilityLabel(_selectedItem.Availability);
        WearTodayButton.IsEnabled = !usedToday && _selectedItem.Availability == Availability.Available;
        UndoWearButton.IsEnabled = usedToday && _store.CanUndoWear(_selectedItem.Id, today);
        UndoWearButton.ToolTip = usedToday && !UndoWearButton.IsEnabled ? "Este uso necesita revisión o debe deshacerse desde el dispositivo que lo registró." : "Deshacer el uso y su lavado si siguen siendo tuyos.";
        if (usedToday && !UndoWearButton.IsEnabled) summary += "\nEste uso no puede deshacerse aquí: revisa su origen y sincronización.";
        WearSummary.Text = ActivityWearSummary.Text = summary;
    }

    private void WearToday_Click(object sender, RoutedEventArgs e) => RunFeatureAction(() =>
    {
        if (_selectedItem is null) return;
        var added = _store.RecordWear(_selectedItem.Id, DateOnly.FromDateTime(_clock.GetLocalNow().DateTime));
        RefreshUsagePresentation();
        StatusText.Text = added ? "Uso de hoy guardado. Prenda para lavar durante 4 días (96 horas)." : "No se añadió otro uso: ya está registrado o la prenda no está disponible.";
    });

    private void UndoWear_Click(object sender, RoutedEventArgs e) => RunFeatureAction(() =>
    {
        if (_selectedItem is null) return;
        var removed = _store.RemoveWear(_selectedItem.Id, DateOnly.FromDateTime(_clock.GetLocalNow().DateTime));
        RefreshUsagePresentation();
        StatusText.Text = removed ? "Uso de hoy deshecho. Disponibilidad actualizada." : "No se pudo deshacer este uso: necesita revisión o pertenece a otro dispositivo. Se conserva el registro.";
    });

    private void RefreshUsagePresentation()
    {
        _retainedAfterEditId = _selectedItem?.Id;
        LoadCatalog(); UpdateWearSummary();
    }

    private void Trash_Click(object sender, RoutedEventArgs e) => RunFeatureAction(() =>
    {
        if (_selectedItem is null || !IsManaging || _editorOpen) return;
        var id = _selectedItem.Id;
        _store.Trash(id);
        LoadCatalog();
        StatusText.Text = $"{id} enviada a la papelera. Ficha guardada y fotos conservadas; puedes restaurarla desde Mi armario.";
    });

    private void Outfits_Click(object sender, RoutedEventArgs e) => ShowDashboard(0);
    private void Dashboard_Click(object sender, RoutedEventArgs e) => ShowDashboard(1);
    private void CreateOutfit_Click(object sender, RoutedEventArgs e) => ShowDashboard(0, true);

    private void ShowDashboard(int tab, bool create = false)
    {
        if (PhotoOverlay.Visibility == Visibility.Visible) return;
        if (_mediaBusy) { NavigationStatus.Text = StatusText.Text = "Espera a que termine la preparación de fotos para abrir Mi armario."; return; }
        RunFeatureAction(() =>
        {
            NavigateTo(_settingsOpen ? DesktopSection.Settings : DesktopSection.Outfits);
            _focusBeforePhoto = Keyboard.FocusedElement;
            var panel = new WardrobeDashboard(_store, _photosRoot, create ? null : _selectedItem, tab, IsManaging, _clock);
            if (create) panel.BeginCreateOutfit();
            panel.CloseRequested += ClosePhotos;
            panel.PhotoRequested += DashboardPhotoRequested;
            panel.UsageChanged += RefreshUsagePresentation;
            panel.CalendarRequested += DashboardCalendarRequested;
            PhotoModalContent.Content = panel;
            ShowSidebarModalSection(DesktopSection.Outfits);
            CatalogContent.IsEnabled = false;
            PhotoOverlay.Visibility = Visibility.Visible;
        });
    }
    private void DashboardCalendarRequested()
    {
        if (PhotoModalContent.Content is not WardrobeDashboard dashboard || dashboard.TryConfirmDiscardDraft(DashboardCalendarRequested)) return;
        ClosePhotos(dashboard, EventArgs.Empty); OpenWearCalendar();
    }

    private void DashboardPhotoRequested(object? sender, ItemRow row) => OpenPhotos(row, row.PreviewPath);

    private void RefreshPreservingDraft()
    {
        var id = _selectedItem?.Id;
        var fields = new[] { BrandBox, ModelBox, ColorsBox, SecondaryColorsBox, UsesBox, PriceBox, PurchaseYearBox, NotesBox, SizeBox, MaterialsBox, FitBox };
        var text = fields.Select(f => f.Text).ToArray();
        var choices = new[] { CategoryBox, ConditionBox, AvailabilityBox, SleeveBox, PrimaryColorBox, StyleProfileBox };
        var values = choices.Select(c => c.SelectedValue).ToArray();
        var season = SeasonBox.Text;
        LoadCatalog();
        if (_selectedItem?.Id != id) return;
        for (var i = 0; i < fields.Length; i++) fields[i].Text = text[i];
        for (var i = 0; i < choices.Length; i++) choices[i].SelectedValue = values[i];
        SeasonBox.Text = season;
    }

    private void RunFeatureAction(Action action)
    {
        try { action(); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        { StatusText.Text = $"No se pudo completar la operación: {exception.Message}"; }
    }
}

public sealed record FeatureOption(object? Value, string Label);

public static class FeatureOptions
{
    public static FeatureOption[] StyleProfiles { get; } = Enum.GetValues<GarmentStyleProfile>().Select(value => new FeatureOption(value, GarmentStyle.Label(value))).ToArray();
    public static FeatureOption[] Occasions { get; } = Enum.GetValues<OutfitOccasion>().Select(value => new FeatureOption(value, OutfitOccasionLabels.Label(value))).ToArray();
    public static FeatureOption[] Availabilities { get; } = [new(Availability.Available, "En el armario · disponible"),
        new(Availability.Laundry, "Para lavar"), new(Availability.Repair, "En reparación"), new(Availability.Retired, "Retirada")];
    public static FeatureOption[] Sleeves { get; } = [new(SleeveLength.Unknown, "Sin indicar / no aplica"),
        new(SleeveLength.Short, "Manga corta"), new(SleeveLength.Long, "Manga larga"), new(SleeveLength.Sleeveless, "Sin mangas")];
    public static string[] Seasons { get; } = ["Todo el año", "Primavera", "Verano", "Otoño", "Invierno", "Entretiempo"];
    public static string AvailabilityLabel(Availability value) => Availabilities.First(o => Equals(o.Value, value)).Label;
}
