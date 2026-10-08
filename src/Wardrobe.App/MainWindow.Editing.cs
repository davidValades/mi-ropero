using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Wardrobe.Domain;
using Condition = Wardrobe.Domain.Condition;

namespace Wardrobe.App;

public partial class MainWindow
{
    private bool _editorOpen;
    private bool _editorBusy;
    private bool _editorIsNew;
    private string? _editorItemId;
    private string _editorSnapshot = "";
    private bool _closeWindowAfterEditor;
    private readonly List<string> _pendingPhotoPaths = [];
    private IInputElement? _focusBeforeEditor;
    private bool IsManaging => ManageModeButton.IsChecked == true;

    private void AppMode_Changed(object sender, RoutedEventArgs e)
    {
        if (!_featuresReady) return;
        ApplyMode();
    }

    private void ApplyMode()
    {
        var manage = IsManaging;
        NewItemButton.Visibility = MaintenanceButton.Visibility = ManagementActions.Visibility = manage ? Visibility.Visible : Visibility.Collapsed;
        SyncManagementPanel.Visibility = manage ? Visibility.Visible : Visibility.Collapsed;
        DashboardButton.Visibility = DailyActions.Visibility = WardrobeGuidance.Visibility = manage ? Visibility.Collapsed : Visibility.Visible;
        PageTitle.Text = manage ? "Gestiona tus prendas" : "Tu armario, a tu manera";
        CreateOutfitButton.Visibility = manage ? Visibility.Collapsed : Visibility.Visible;
        EditItemButton.Content = manage ? "Editar ficha y fotografías" : "Editar esta prenda";
        ReviewButton.Visibility = manage && _reviewCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        RefreshSynchronizationState();
    }

    private void UpdateItemFacts()
    {
        if (_selectedItem is null) { ItemFacts.Text = ""; return; }
        var item = _selectedItem;
        ItemFacts.Text = string.Join("\n", new[] {
            string.IsNullOrWhiteSpace(item.Model) ? null : "Modelo: " + item.Model,
            "Talla: " + (item.Size ?? "sin indicar"),
            "Tejido / composición: " + (item.Materials ?? "sin indicar"),
            "Corte / ajuste: " + (item.Fit ?? "sin indicar"),
            "Estilo: " + GarmentStyle.Label(item.StyleProfile),
            $"{ConditionOptions.LabelFor(item.Condition)} · {FeatureOptions.AvailabilityLabel(item.Availability)}",
            $"Compra: {item.PurchaseYear?.ToString() ?? "sin indicar"} · Precio: {(item.Price is decimal price ? price.ToString("0.00") + " €" : "sin indicar")}",
            string.IsNullOrWhiteSpace(item.Season) ? null : "Temporada: " + item.Season,
            string.IsNullOrWhiteSpace(item.Uses) ? null : "Ocasiones: " + item.Uses,
            string.IsNullOrWhiteSpace(item.SecondaryColors) ? null : "Detalles de color: " + item.SecondaryColors,
            string.IsNullOrWhiteSpace(item.Notes) ? null : "Notas: " + item.Notes
        }.Where(value => value is not null));
        LaundryButton.IsEnabled = item.Availability is Availability.Available or Availability.Laundry;
        LaundryButton.Content = item.Availability == Availability.Laundry ? "Ya está limpia · volver al armario" : "Marcar para lavar";
    }

    private void Laundry_Click(object sender, RoutedEventArgs e) => RunFeatureAction(() =>
    {
        if (_selectedItem is null || _editorOpen) return;
        var item = _store.GetById(_selectedItem.Id);
        if (item is null || item.Availability is not (Availability.Available or Availability.Laundry)) return;
        item.Availability = item.Availability == Availability.Laundry ? Availability.Available : Availability.Laundry;
        _store.Save(item);
        ReloadKeepingContext();
        StatusText.Text = item.Availability == Availability.Laundry ? "Prenda marcada para lavar." : "Prenda disponible de nuevo.";
    });

    private void EditItem_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is not null) OpenEditor(_selectedItem, false);
    }

    private void OpenEditor(ClothingItem item, bool isNew)
    {
        if (_editorOpen || PhotoOverlay.Visibility == Visibility.Visible) return;
        if (_mediaBusy) { StatusText.Text = "Espera a que termine la preparación de fotos."; return; }
        if (!isNew) ShowSelectedDetail();
        _editorOpen = true;
        _editorIsNew = isNew;
        _editorItemId = item.Id;
        _closeWindowAfterEditor = false;
        _focusBeforeEditor = Keyboard.FocusedElement;
        _pendingPhotoPaths.Clear();
        PopulateEditor(item);
        EditorTitle.Text = isNew ? "Añadir prenda" : "Editar · " + new ItemRow(item, _photosRoot).Title;
        EditorStatus.Text = "";
        EditorDiscardBar.Visibility = Visibility.Collapsed;
        EditorPhotoGallery.ItemsSource = new ItemRow(item, _photosRoot).Photos;
        UpdatePendingPhotos();
        _editorSnapshot = CaptureEditor();
        EditorOverlay.Visibility = Visibility.Visible;
        CatalogContent.IsEnabled = false;
        BrandBox.Focus();
    }

    private void PopulateEditor(ClothingItem item)
    {
        CategoryBox.SelectedValue = item.Category;
        BrandBox.Text = item.Brand ?? ""; ModelBox.Text = item.Model ?? "";
        SizeBox.Text = item.Size ?? ""; MaterialsBox.Text = item.Materials ?? ""; FitBox.Text = item.Fit ?? "";
        PurchaseYearBox.Text = item.PurchaseYear?.ToString() ?? "";
        ConditionBox.SelectedValue = item.Condition;
        ColorsBox.Text = item.Colors ?? "";
        PrimaryColorBox.SelectedIndex = item.PrimaryColor is null ? 0 : -1;
        if (item.PrimaryColor is ColorFamily primary) PrimaryColorBox.SelectedValue = primary;
        SecondaryColorsBox.Text = item.SecondaryColors ?? "";
        UsesBox.Text = item.Uses ?? "";
        PriceBox.Text = item.Price?.ToString("0.##", CultureInfo.CurrentCulture) ?? "";
        NotesBox.Text = item.Notes ?? "";
        AvailabilityBox.SelectedValue = item.Availability;
        SleeveBox.SelectedValue = item.SleeveLength;
        StyleProfileBox.SelectedValue = item.StyleProfile;
        SeasonBox.Text = item.Season ?? "";
    }

    private string CaptureEditor() => JsonSerializer.Serialize(new object?[] {
        CategoryBox.SelectedValue, BrandBox.Text, ModelBox.Text, PurchaseYearBox.Text, ConditionBox.SelectedValue,
        ColorsBox.Text, PrimaryColorBox.SelectedValue, SecondaryColorsBox.Text, UsesBox.Text, PriceBox.Text,
        NotesBox.Text, AvailabilityBox.SelectedValue, SleeveBox.SelectedValue, SeasonBox.Text,
        SizeBox.Text, MaterialsBox.Text, FitBox.Text, StyleProfileBox.SelectedValue
    });

    private ClothingItem ReadEditor()
    {
        if (_editorItemId is null) throw new InvalidOperationException("No hay una ficha en edición.");
        if (CategoryBox.SelectedValue is not string category || string.IsNullOrWhiteSpace(category)) throw new ArgumentException("Selecciona un tipo de prenda.");
        int? year = null;
        if (!string.IsNullOrWhiteSpace(PurchaseYearBox.Text))
        {
            if (!int.TryParse(PurchaseYearBox.Text.Trim(), out var parsed)) throw new ArgumentException("El año de compra debe ser un número.");
            year = parsed;
        }
        decimal? price = null;
        if (!string.IsNullOrWhiteSpace(PriceBox.Text))
        {
            if (!decimal.TryParse(PriceBox.Text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out var parsed) || parsed < 0)
                throw new ArgumentException("El precio debe ser un número positivo.");
            price = parsed;
        }
        var item = _editorIsNew ? ClothingItem.Create(_editorItemId, category) :
            _store.GetById(_editorItemId) ?? throw new InvalidOperationException("La prenda ya no está en el catálogo.");
        if (_editorIsNew && _store.GetById(_editorItemId, includeDeleted: true) is not null)
            throw new InvalidOperationException("Ese identificador acaba de usarse. Cancela el alta y abre una nueva ficha.");
        item.SetCategory(category);
        item.SetPurchaseYear(year);
        item.SetCondition(ConditionBox.SelectedValue is Condition condition ? condition : Condition.Unknown);
        item.Brand = NullIfEmpty(BrandBox.Text); item.Model = NullIfEmpty(ModelBox.Text);
        item.Size = NullIfEmpty(SizeBox.Text); item.Materials = NullIfEmpty(MaterialsBox.Text); item.Fit = NullIfEmpty(FitBox.Text);
        item.Colors = NullIfEmpty(ColorsBox.Text); item.PrimaryColor = PrimaryColorBox.SelectedValue as ColorFamily?;
        item.SecondaryColors = NullIfEmpty(SecondaryColorsBox.Text); item.Uses = NullIfEmpty(UsesBox.Text);
        item.Notes = NullIfEmpty(NotesBox.Text); item.Price = price;
        item.Season = NullIfEmpty(SeasonBox.Text);
        item.SleeveLength = SleeveBox.SelectedValue is SleeveLength sleeve ? sleeve : SleeveLength.Unknown;
        item.Availability = AvailabilityBox.SelectedValue is Availability availability ? availability : Availability.Available;
        item.SetStyleProfile(StyleProfileBox.SelectedValue is GarmentStyleProfile profile ? profile : GarmentStyleProfile.Unknown);
        return item;
    }

    private void EditorClose_Click(object sender, RoutedEventArgs e) => RequestCloseEditor();
    private void EditorBackdrop_Click(object sender, MouseButtonEventArgs e) { RequestCloseEditor(); e.Handled = true; }

    private void RequestCloseEditor()
    {
        if (!_editorOpen || _editorBusy) return;
        if (_pendingPhotoPaths.Count > 0 || CaptureEditor() != _editorSnapshot)
        {
            EditorDiscardBar.Visibility = Visibility.Visible;
            ContinueEditingButton.Focus();
            return;
        }
        CloseEditorCore();
    }

    private void CloseEditorCore()
    {
        var closeWindow = _closeWindowAfterEditor;
        var goHome = _homeAfterEditor;
        _homeAfterEditor = false;
        _editorOpen = false; _editorItemId = null; _editorIsNew = false; _closeWindowAfterEditor = false;
        _pendingPhotoPaths.Clear();
        EditorDiscardBar.Visibility = EditorOverlay.Visibility = Visibility.Collapsed;
        EditorPhotoGallery.ItemsSource = null;
        CatalogContent.IsEnabled = true;
        if (_selectedItem is not null) PopulateEditor(_selectedItem);
        if (_focusBeforeEditor is not null) Keyboard.Focus(_focusBeforeEditor);
        _focusBeforeEditor = null;
        if (closeWindow) Dispatcher.BeginInvoke(new Action(Close));
        else if (goHome) { FamilyHome_Click(this, new RoutedEventArgs()); HomeButton.Focus(); }
    }

    private void DiscardEditor_Click(object sender, RoutedEventArgs e) { if (!_editorBusy) CloseEditorCore(); }
    private void ContinueEditing_Click(object sender, RoutedEventArgs e)
    { EditorDiscardBar.Visibility = Visibility.Collapsed; _closeWindowAfterEditor = false; _homeAfterEditor = false; BrandBox.Focus(); }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _editorOpen && PhotoOverlay.Visibility != Visibility.Visible)
        { RequestCloseEditor(); e.Handled = true; }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_editorBusy || _mediaBusy) { e.Cancel = true; return; }
        var dashboard = PhotoModalContent.Content as WardrobeDashboard ?? _dashboardBehindPhoto;
        if (dashboard is { IsBusy: true }) { e.Cancel = true; return; }
        if (dashboard is { HasUnsavedOutfit: true })
        {
            if (_dashboardBehindPhoto is not null) ClosePhotos(sender, EventArgs.Empty);
            if (dashboard.TryConfirmDiscardDraft(() => Dispatcher.BeginInvoke(new Action(Close))))
            { e.Cancel = true; return; }
        }
        if (!_editorOpen) return;
        e.Cancel = true;
        _closeWindowAfterEditor = true;
        if (PhotoOverlay.Visibility == Visibility.Visible) ClosePhotos(sender, EventArgs.Empty);
        RequestCloseEditor();
    }

    private void UpdatePendingPhotos()
    {
        PendingPhotosText.Text = _pendingPhotoPaths.Count == 0 ? "No hay fotos pendientes de añadir." :
            $"{_pendingPhotoPaths.Count} foto(s) pendientes: " + string.Join(", ", _pendingPhotoPaths.Select(Path.GetFileName));
        ClearPendingPhotosButton.Visibility = _pendingPhotoPaths.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }
    private void ClearPendingPhotos_Click(object sender, RoutedEventArgs e) { _pendingPhotoPaths.Clear(); UpdatePendingPhotos(); }

    private void ReloadKeepingContext()
    {
        var id = _selectedItem?.Id;
        var color = _paletteColor;
        var scroll = DetailsScroll.VerticalOffset;
        LoadCatalog();
        if (_selectedItem?.Id == id) { _paletteColor = color; RefreshPalette(); }
        DetailsScroll.ScrollToVerticalOffset(scroll);
    }

    private void Maintenance_Click(object sender, RoutedEventArgs e) { if (IsManaging) ShowDashboard(3); }
}
