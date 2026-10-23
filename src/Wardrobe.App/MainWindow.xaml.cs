using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using Microsoft.Win32;
using Wardrobe.Domain;
using Wardrobe.Media;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Photos;
using Condition = Wardrobe.Domain.Condition;

namespace Wardrobe.App;

public partial class MainWindow : Window
{
    private readonly WardrobeStore _store;
    private readonly string _photosRoot;
    private readonly string _dataRoot;
    private readonly ObservableCollection<ItemRow> _allRows = [];
    private ClothingItem? _selectedItem;
    private IInputElement? _focusBeforePhoto;
    private int _reviewCount;
    private string? _retainedAfterEditId;
    private readonly TimeProvider _clock;
    private readonly string? _sessionSecureRoot;
    private readonly Func<WardrobeStore, string, TimeProvider, TodayView>? _todayFactory;
    private readonly DesktopPerformanceProbe _performanceProbe = new();
    private readonly DesktopNavigationCoordinator _navigation = new();
    private readonly CatalogPresentationController _catalogPresentation;
    private readonly DesktopStartupCoordinator _startup;
    private bool _windowClosed;
    private long _photoOpenRequest;
    private long _detailPhotoRequest;
    private DesktopSection _startupSection = DesktopSection.Today;
    public bool IsCatalogReady => _startup.State == DesktopStartupState.Ready;
    public Task Initialization { get; private set; } = Task.CompletedTask;

    internal DesktopPerformanceSnapshot PerformanceSnapshot => _performanceProbe.Snapshot();
    private DesktopNavigationState NavigateTo(DesktopSection section)
    {
        _settingsOpen = section == DesktopSection.Settings;
        if (!_settingsOpen) StartupSettings.Visibility = Visibility.Collapsed;
        UpdateSidebarSelection(section);
        return _navigation.Navigate(section, IsManaging);
    }

    public MainWindow() : this(null, null, TimeProvider.System, null) { }

    // Explicit offline sessions supply storage and presentation before controls exist.
    public MainWindow(string? dataRoot, string? secureRoot, TimeProvider clock,
        Func<WardrobeStore, string, TimeProvider, TodayView>? todayFactory)
    {
        ValidateSessionArguments(dataRoot, secureRoot, clock, todayFactory);
        _clock = clock; _sessionSecureRoot = secureRoot; _todayFactory = todayFactory;
        _catalogPresentation = new CatalogPresentationController(_allRows, () => _navigation.State.Generation, _performanceProbe);
        InitializeComponent();

        _dataRoot = dataRoot is null ? DataPaths.FindDataRoot() : Path.GetFullPath(dataRoot);
        _photosRoot = Path.Combine(_dataRoot, "photos");
        Directory.CreateDirectory(_photosRoot);
        InitializeSidebar(_dataRoot);
        _store = new WardrobeStore(Path.Combine(_dataRoot, "wardrobe.db"), clock);
        InitializePhotoPreferences();
        Closed += (_, _) => _syncHttpClient?.Dispose();
        Closed += (_, _) => _navigation.Dispose();
        Closed += (_, _) =>
        {
            _realizedPhotoPresentationTimer?.Stop();
            _photoPresentationScheduler.Dispose();
        };

        CategoryFilter.ItemsSource = CategoryOptions.AllWithAll;
        ConditionFilter.ItemsSource = ConditionOptions.AllWithAll;
        CategoryBox.ItemsSource = CategoryOptions.All;
        ConditionBox.ItemsSource = ConditionOptions.All;
        ColorGuideList.ItemsSource = ColorGuideOptions.All;
        InitializeNavigation();
        ItemsList.SizeChanged += (_, _) => ScheduleRealizedPhotoPresentation();
        CatalogLayout.SizeChanged += (_, _) => { if (_detailsOpen) ShowNavigationPage(); };
        _startup = new DesktopStartupCoordinator(InitializeCatalogAsync);
        Closed += (_, _) => { _windowClosed = true; _photoOpenRequest++; _startup.Dispose(); };
        SetStartupActionsEnabled(false);
        _performanceProbe.MarkShellReady();
        StatusText.Text = CatalogSummary.Text = "Preparando tu armario…";
    }

    // Pure validation: no path discovery, file access, credentials or factory invocation.
    internal static void ValidateSessionArguments(string? dataRoot, string? secureRoot, TimeProvider? clock,
        Func<WardrobeStore, string, TimeProvider, TodayView>? todayFactory)
    {
        if (dataRoot is null && secureRoot is null && todayFactory is null && ReferenceEquals(clock, TimeProvider.System)) return;
        if (string.IsNullOrWhiteSpace(dataRoot) || string.IsNullOrWhiteSpace(secureRoot) || clock is null || todayFactory is null)
            throw new ArgumentException("Usa la sesión predeterminada completa o indica todas las dependencias de la sesión local.");
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (IsCatalogReady) return;
        RetryStartupButton.Visibility = Visibility.Collapsed;
        try
        {
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Render);
            if (_windowClosed) return;
            Initialization = _startup.InitializeAsync();
            await Initialization;
            SetStartupActionsEnabled(true);
            try { UpdateReviewState(new StudioReviewStore().Load(_photosRoot).Count); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // An optional photo-review report is not the catalogue initialization.
                CatalogSummary.Text += " · revisión de fotos pendiente";
                StudioReviewText.Text = "No se pudo leer la revisión de fotos. Tus prendas siguen disponibles.";
            }
            if (_startupSection == DesktopSection.Today) Today_Click(this, e);
            else Home_Click(this, e);
        }
        catch (OperationCanceledException) when (_startup.State == DesktopStartupState.Stopped) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            StatusText.Text = CatalogSummary.Text = "No se pudo abrir el catálogo local. Tus datos no se han borrado.";
            RetryStartupButton.Visibility = Visibility.Visible;
            System.Diagnostics.Trace.TraceError("Desktop initialization failed: {0}", ex);
        }
    }

    private async Task InitializeCatalogAsync(CancellationToken ct)
    {
        var snapshot = await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            _store.Initialize();
            ct.ThrowIfCancellationRequested();
            WardrobeSeedData.ImportInto(_store, _photosRoot);
            ct.ThrowIfCancellationRequested();
            return (Items: _store.GetAll(), Favorites: _store.GetFavoriteItemIds());
        }, ct);
        ct.ThrowIfCancellationRequested();
        InitializeSynchronization();
        InitializeFeatures();
        LoadCatalog(initialItems: snapshot.Items, initialFavorites: snapshot.Favorites);
        InitializeTodayNavigation();
        ApplyMode();
        StatusText.Text = "";
    }

    private void SetStartupActionsEnabled(bool enabled)
    {
        foreach (var action in new UIElement[] { NewItemButton, CreateOutfitButton, DashboardButton, CompactOutfitsButton,
            SideNavStatisticsButton, CompactStatisticsButton, CatalogFiltersButton, MaintenanceButton, ReviewButton }) action.IsEnabled = enabled;
        StartupSettings.IsEnabled = enabled;
    }

    private void LoadCatalog(bool refreshToday = true, IReadOnlyList<ClothingItem>? initialItems = null, HashSet<string>? initialFavorites = null)
    {
        _allRows.Clear();
        _favoriteIds = initialFavorites ?? _store.GetFavoriteItemIds();
        // Catalogue metadata is enough to show the shell. Photo validation is deliberately
        // deferred until the garment is selected or its tile is reached on an idle turn.
        foreach (var item in initialItems ?? _store.GetAll()) _allRows.Add(new ItemRow(item, _photosRoot, preparePhotoPresentation: false) { IsFavorite = _favoriteIds.Contains(item.Id) });
        FavoriteItemsButton.Content = $"☆ Favoritas · {_favoriteIds.Count}";
        RefreshFamilies();
        ApplyFilters(retainEdited: true);
        CatalogSummary.Text = $"{_allRows.Count} prendas · datos y fotos guardados en local";
        ScheduleForegroundAvailability();
        if (refreshToday && _todayView is not null) RefreshTodayCatalogFromEvent();
        if (initialItems is null) RefreshSidebarPendingChanges();
    }

    private void ApplyFilters(bool retainEdited = false)
    {
        if (!_featuresReady || _updatingNavigation) return;
        if (!retainEdited) _retainedAfterEditId = null;
        var selectedId = _selectedItem?.Id;
        var filter = new CatalogFilter(SearchBox.Text, CategoryFilter.SelectedValue as string,
            ConditionFilter.SelectedValue as Condition?, ColorFilter.SelectedValue as ColorFamily?,
            SeasonFilter.SelectedIndex > 0 ? SeasonFilter.SelectedItem as string : null, OccasionFilter.Text,
            SleeveFilter.SelectedValue as SleeveLength?, AvailabilityFilter.SelectedValue as Availability?);
        bool Matches(ItemRow row) => filter.Matches(row.Item) && (_family is null || FamilyFor(row.Item) == _family) && (!_favoritesOnly || row.IsFavorite);
        var rows = _catalogPresentation.Refresh(filter, selectedId).Rows.Where(Matches).ToList();
        var matchingCount = rows.Count;
        var retained = _allRows.FirstOrDefault(row => row.Item.Id == _retainedAfterEditId && !Matches(row));
        if (retained is not null) rows.Add(retained);
        ItemsList.ItemsSource = rows;
        ItemsList.SelectedItem = rows.FirstOrDefault(r => r.Item.Id == selectedId) ?? rows.FirstOrDefault();
        DetailPanel.IsEnabled = rows.Count > 0;
        FilterSummary.Text = rows.Count == 0 ? "No hay prendas con estos filtros." : $"{rows.Count} de {_allRows.Count} prendas";
        if (retained is not null) FilterSummary.Text = $"{matchingCount} coincidencias + prenda guardada fuera de los filtros";
        if (rows.Count == 0)
        {
            _detailsOpen = false;
            _selectedItem = null;
            UpdateItemFacts();
            ItemIdentifier.Text = "SIN RESULTADOS";
            ItemTitle.Text = "No hay prendas que mostrar";
            ItemDescription.Text = "Limpia los filtros o añade una prenda.";
            HeroImage.Source = null;
            PhotoGallery.ItemsSource = null;
            RecommendationsList.ItemsSource = null;
            PaletteGroups.ItemsSource = null;
            PaletteBaseText.Text = "Selecciona una prenda";
            PaletteBaseSwatch.Background = Brushes.Transparent;
            PaletteHint.Text = PaletteResultText.Text = "";
        }
        ShowNavigationPage();
    }

    private void UpdateReviewState(int count)
    {
        _reviewCount = count;
        ReviewButton.Visibility = IsManaging && count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ReviewButton.Content = $"Revisar fotos ({count})";
        StudioReviewText.Text = count == 0
            ? ""
            : $"Revisión manual recomendada para {count} foto(s). Las fuentes originales se conservan en local.";
    }

    private void ItemsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_mediaBusy)
        {
            if (ItemsList.SelectedItem is ItemRow busyRow && busyRow.Item.Id != _selectedItem?.Id)
                ItemsList.SelectedItem = _allRows.FirstOrDefault(row => row.Item.Id == _selectedItem?.Id);
            return;
        }
        if (ItemsList.SelectedItem is not ItemRow row) return;
        if (!ReferenceEquals(_selectedItem, row.Item)) _photoOpenRequest++;
        _selectedItem = row.Item;
        if (_detailsOpen) PresentSelectedItem(row);
    }

    private void PresentSelectedItem(ItemRow row)
    {
        _selectedItem = row.Item;
        UpdateFavoriteDetail();
        ItemIdentifier.Text = row.Item.Id;
        ItemTitle.Text = row.Title;
        ItemDescription.Text = row.Item.Colors ?? row.Item.Category;
        if (!_editorOpen) PopulateEditor(row.Item);
        UpdateItemFacts();
        UpdateWearSummary();
        _paletteColor = null;
        _paletteNeedsRefresh = true;
        RecommendationsList.ItemsSource = null;
        PaletteGroups.ItemsSource = null;
        UpdateGarmentDetailsTabs();
        StatusText.Text = "";
        var request = BeginDetailPhotoPresentation(row);
        _ = PresentDetailPhotosAsync(row, request, row.PreparePhotoPresentationAsync(refresh: true));
    }

    private long BeginDetailPhotoPresentation(ItemRow row)
    {
        PhotoSummary.Text = row.PhotoSummary + (row.Item.Photos.Count > 0 ? " · Cargando fotos…" : "");
        HeroImage.Source = null;
        HeroPhotoButton.IsEnabled = false;
        PhotoGallery.ItemsSource = null;
        return ++_detailPhotoRequest;
    }

    // Temporary outfit/statistics overlays do not end the retained detail's lifetime.
    private bool IsCurrentDetailPhoto(ItemRow row, long request) => !_windowClosed && _detailsOpen && !_todayOpen && !_settingsOpen &&
        request == _detailPhotoRequest && ReferenceEquals(ItemsList.SelectedItem, row);

    private async Task PresentDetailPhotosAsync(ItemRow row, long request, Task<PreparedPhotoPresentation> preparation)
    {
        using var batch = PhotoBatch.Prepare(DetailLoadingSurface);
        try
        {
            var presentation = await preparation;
            if (!IsCurrentDetailPhoto(row, request) || presentation.Version != row.PhotoPresentationVersion) return;
            row.ApplyPhotoPresentation(presentation);
            PhotoSummary.Text = row.PhotoSummary + (row.PhotoNotice is null ? "" : " · " + row.PhotoNotice);
            PhotoGallery.ItemsSource = row.Photos;
            HeroPhotoButton.IsEnabled = GarmentInformationTab.IsChecked == true && row.Photos.Count > 0;
            var path = row.PreviewPath;
            var preview = path is null ? null : await GalleryThumbnailStore.Shared.GetOrCreateAsync(path, 640);
            if (IsCurrentDetailPhoto(row, request) && presentation.Version == row.PhotoPresentationVersion && row.PreviewPath == path)
                HeroImage.Source = preview;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            if (IsCurrentDetailPhoto(row, request)) PhotoSummary.Text = row.PhotoSummary + " · No se pudo cargar la foto. Vuelve a abrir la ficha para reintentarlo.";
            System.Diagnostics.Trace.TraceWarning("Garment detail photo unavailable: {0}", ex.Message);
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!_editorOpen || _editorBusy) return;
        ClothingItem item;
        try { item = ReadEditor(); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        { EditorStatus.Text = ex.Message; return; }
        var focusBeforeSave = Keyboard.FocusedElement;
        _editorBusy = true;
        EditorFields.IsEnabled = EditorCloseButton.IsEnabled = SaveButton.IsEnabled = false;
        EditorStatus.Text = "Guardando ficha y fotografías…";
        var isNew = _editorIsNew;
        var pending = _pendingPhotoPaths.ToArray();
        DirectoryInfo? photoStage = null;
        try
        {
            var imported = 0;
            if (pending.Length == 0) _store.Save(item);
            else
            {
                _mediaBusy = true;
                photoStage = Directory.CreateTempSubdirectory("wardrobe-photo-review-");
                EditorStatus.Text = "Preparando la vista previa. Ninguna foto se guarda hasta que la revises…";
                var prepared = await Task.Run(() => new GarmentPhotoPreparation().Prepare(item.Id, photoStage.FullName, pending, item.Photos));
                var reviewed = await ReviewPreparedPhotosAsync(prepared);
                if (reviewed is null)
                { EditorStatus.Text = "Fotos canceladas. La ficha sigue abierta y no se ha guardado ningún cambio."; return; }
                imported = await Task.Run(() => GarmentSaveService.SaveReviewed(_store, item, _photosRoot, reviewed));
            }
            _mediaBusy = false;
            _retainedAfterEditId = item.Id;
            if (isNew)
            {
                LoadCatalog();
                SelectItem(item.Id);
                ShowSelectedDetail();
            }
            else ReloadKeepingContext();
            CloseEditorCore();
            if (imported > 0) UpdateReviewState(new StudioReviewStore().Load(_photosRoot).Count);
            StatusText.Text = imported == 0 ? "Ficha guardada." : $"Ficha guardada con {imported} foto(s) nuevas.";
        }
        catch (Exception exception)
        {
            EditorStatus.Text = "No se pudo guardar. La ficha sigue abierta: " + exception.Message;
            if (_closeWindowAfterEditor) EditorDiscardBar.Visibility = Visibility.Visible;
        }
        finally
        {
            if (photoStage is not null)
            {
                try { photoStage.Delete(recursive: true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            _mediaBusy = false;
            _editorBusy = false;
            EditorFields.IsEnabled = EditorCloseButton.IsEnabled = SaveButton.IsEnabled = true;
            if (_editorOpen)
            {
                if (focusBeforeSave is not null) Keyboard.Focus(focusBeforeSave);
                if (!EditorOverlay.IsKeyboardFocusWithin) BrandBox.Focus();
            }
        }
    }

    private void HeroPhoto_Click(object sender, RoutedEventArgs e)
    {
        if (ItemsList.SelectedItem is ItemRow row) OpenPhotos(row, row.PreviewPath);
    }

    private void GalleryPhoto_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PhotoCard photo } && ItemsList.SelectedItem is ItemRow row)
            OpenPhotos(row, photo.DisplayPath);
    }

    private void RecommendationPhoto_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SuggestionRow suggestion })
            OpenPhotos(suggestion.Row, suggestion.PreviewPath);
    }

    private async void OpenPhotos(ItemRow row, string? selectedPath)
    {
        var owner = PhotoModalContent.Content;
        var navigation = _navigation.State.Generation;
        var request = ++_photoOpenRequest;
        try { if (row.Photos.Count == 0) await row.RefreshPhotoPresentationAsync(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { StatusText.Text = "No se pudo abrir la foto. Puedes reintentarlo."; return; }
        // Closing or replacing the host while loading must not reopen an abandoned viewer.
        if (_windowClosed || request != _photoOpenRequest || navigation != _navigation.State.Generation || !ReferenceEquals(PhotoModalContent.Content, owner)) return;
        if (row.Photos.Count == 0) return;
        selectedPath ??= row.PreviewPath;
        if (PhotoModalContent.Content is PhotoViewer) return;
        if (PhotoModalContent.Content is WardrobeDashboard dashboard) _dashboardBehindPhoto = dashboard;
        else _focusBeforePhoto = Keyboard.FocusedElement;
        var viewer = new PhotoViewer(row.Title, row.Photos, selectedPath, !_editorOpen && _dashboardBehindPhoto is null,
            _primaryPhotoPreferences.Read(row.Item.Id));
        viewer.PrimaryPhotoRequested += (_, choice) => SavePrimaryPhoto(viewer, row.Item.Id, choice);
        viewer.ResetPrimaryPhotoRequested += (_, _) => SavePrimaryPhoto(viewer, row.Item.Id, null);
        viewer.RemakeRequested += async (_, photo) => await RemakePhotoAsync(row.Item.Id, photo);
        viewer.CloseRequested += ClosePhotos;
        PhotoModalContent.Content = viewer;
        EditorOverlay.IsEnabled = false;
        CatalogContent.IsEnabled = false;
        PhotoOverlay.Visibility = Visibility.Visible;
    }

    private void ClosePhotos(object? sender, EventArgs e)
    {
        _photoOpenRequest++;
        if (PhotoModalContent.Content is PhotoPreparationReview review) { review.Cancel(); return; }
        if (_mediaBusy) return;
        if (PhotoModalContent.Content is PhotoViewer viewer) viewer.CloseRequested -= ClosePhotos;
        if (_dashboardBehindPhoto is not null)
        {
            PhotoModalContent.Content = _dashboardBehindPhoto;
            _dashboardBehindPhoto = null;
            return;
        }
        if (PhotoModalContent.Content is WardrobeDashboard panel)
        {
            if (panel.IsBusy) return;
            if (panel.TryDismissGarmentPicker()) return;
            if (panel.TryConfirmDiscardDraft(() => ClosePhotos(sender, e))) return;
            panel.CloseRequested -= ClosePhotos;
            panel.PhotoRequested -= DashboardPhotoRequested;
            panel.UsageChanged -= RefreshUsagePresentation;
            panel.CalendarRequested -= DashboardCalendarRequested;
            if (panel.CatalogChanged) RefreshPreservingDraft();
            else UpdateWearSummary();
        }
        if (PhotoModalContent.Content is PreferencesView) RefreshSidebarPendingChanges();
        PhotoModalContent.Content = null;
        PhotoOverlay.Visibility = Visibility.Collapsed;
        CatalogContent.IsEnabled = !_editorOpen;
        EditorOverlay.IsEnabled = true;
        if (_focusBeforePhoto is not null) Keyboard.Focus(_focusBeforePhoto);
        _focusBeforePhoto = null;
        _sidebarModalSection = null;
        UpdateSidebarSelection(_settingsOpen ? DesktopSection.Settings : _todayOpen ? DesktopSection.Today : DesktopSection.Wardrobe);
    }

    private void PhotoBackdrop_Click(object sender, MouseButtonEventArgs e)
    {
        ClosePhotos(sender, e);
        e.Handled = true;
    }

    private void AddPhotos_Click(object sender, RoutedEventArgs e)
    {
        if (_editorBusy || _mediaBusy) return;
        if (!_editorOpen || _editorBusy) return;
        var dialog = new OpenFileDialog
        {
            Title = "Selecciona las fotos de la prenda",
            Filter = "Imágenes|*.jpg;*.jpeg;*.png;*.bmp;*.webp",
            Multiselect = true, CheckFileExists = true, RestoreDirectory = true
        };
        if (dialog.ShowDialog(this) != true) return;
        foreach (var file in dialog.FileNames)
            if (!_pendingPhotoPaths.Contains(file, StringComparer.OrdinalIgnoreCase)) _pendingPhotoPaths.Add(file);
        UpdatePendingPhotos();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => NavigationFilterChanged();
    private void CategoryFilter_SelectionChanged(object sender, SelectionChangedEventArgs e) => NavigationFilterChanged();
    private void ConditionFilter_SelectionChanged(object sender, SelectionChangedEventArgs e) => NavigationFilterChanged();

    private void ReviewButton_Click(object sender, RoutedEventArgs e)
    {
        var selectedId = _selectedItem?.Id;
        var reviewWindow = new ReviewWindow(_photosRoot, _store) { Owner = this };
        reviewWindow.ShowDialog();
        LoadCatalog();
        if (selectedId is not null) SelectItem(selectedId);
        UpdateReviewState(new StudioReviewStore().Load(_photosRoot).Count);
    }

    private void NewItem_Click(object sender, RoutedEventArgs e)
    {
        if (!IsManaging || _editorOpen) return;
        RunFeatureAction(() =>
        {
            var nextNumber = _store.GetAll(includeDeleted: true)
                .Select(item => item.Id.StartsWith("W", StringComparison.OrdinalIgnoreCase) && int.TryParse(item.Id[1..], out var number) ? number : 0)
                .DefaultIfEmpty(0).Max() + 1;
            OpenEditor(ClothingItem.Create($"W{nextNumber:000}", "Camiseta"), true);
        });
    }

    private void SelectItem(string id)
    {
        var row = _allRows.FirstOrDefault(item => item.Item.Id == id);
        if (row is null) return;
        ItemsList.SelectedItem = row;
        ItemsList.ScrollIntoView(row);
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed record PreparedPhotoPresentation(string? PreviewPath, string? PhotoNotice, IReadOnlyList<PhotoCard> Photos, bool ThumbnailOnly = false, long Version = 0);

public sealed class ItemRow : System.ComponentModel.INotifyPropertyChanged
{
    private static readonly SemaphoreSlim PreparationSlot = new(1);
    private Task<PreparedPhotoPresentation>? _preparation;
    private Task<PreparedPhotoPresentation>? _thumbnailPreparation;
    private long _photoVersion;
    private readonly string _photosRoot;
    private bool _isFavorite;
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    public bool IsFavorite
    {
        get => _isFavorite;
        set
        {
            if (_isFavorite == value) return;
            _isFavorite = value;
            foreach (var name in new[] { nameof(IsFavorite), nameof(FavoriteSymbol), nameof(FavoriteAction) })
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));
        }
    }
    public string FavoriteSymbol => IsFavorite ? "★" : "☆";
    public string FavoriteAction => (IsFavorite ? "Quitar de favoritas: " : "Guardar en favoritas: ") + Title;
    public ItemRow(ClothingItem item, string photosRoot, bool preparePhotoPresentation = true)
    {
        Item = item;
        _photosRoot = photosRoot;
        Title = TitleFor(item);
        Subtitle = item.Colors ?? item.Category;
        ConditionLabel = ConditionOptions.LabelFor(item.Condition);
        PhotoSummary = item.Photos.Count switch { 0 => "Todavía no hay fotos asignadas.", 1 => "1 foto", _ => $"{item.Photos.Count} fotos" };
        IsThumbnailPresentationPending = item.Photos.Count > 0;
        if (preparePhotoPresentation) RefreshPhotoPresentation();
    }

    public static string TitleFor(ClothingItem item) => string.IsNullOrWhiteSpace(item.Brand) ? item.Category : $"{item.Brand} · {item.Category}";

    public Task<PreparedPhotoPresentation> PreparePhotoPresentationAsync(bool refresh = false)
    {
        if (refresh)
        {
            // Revalidate consent and source files on entry, but never on the UI thread.
            _preparation = _thumbnailPreparation = null;
            _photoVersion++;
        }
        return _preparation ??= PrepareBoundedAsync();
    }
    internal bool IsPhotoPreparationPending => _preparation is { IsCompleted: false };
    internal long PhotoPresentationVersion => _photoVersion;
    public Task<PreparedPhotoPresentation> PrepareThumbnailPresentationAsync() => _thumbnailPreparation ??= PrepareBoundedAsync(thumbnailOnly: true);

    private async Task<PreparedPhotoPresentation> PrepareBoundedAsync(bool thumbnailOnly = false)
    {
        var version = _photoVersion;
        await PreparationSlot.WaitAsync().ConfigureAwait(false);
        try { return (await Task.Run(() => BuildPhotoPresentation(thumbnailOnly)).ConfigureAwait(false)) with { Version = version }; }
        finally { PreparationSlot.Release(); }
    }

    public async Task RefreshPhotoPresentationAsync()
    {
        var presentation = await PreparePhotoPresentationAsync();
        ApplyPhotoPresentation(presentation);
    }

    public async Task RefreshThumbnailPresentationAsync() => ApplyPhotoPresentation(await PrepareThumbnailPresentationAsync());

    private PreparedPhotoPresentation BuildPhotoPresentation(bool thumbnailOnly = false)
    {
        var preferences = new PrimaryPhotoPreferencesStore(Path.GetDirectoryName(_photosRoot)!);
        var choice = preferences.Read(Item.Id);
        string? previewPath;
        string? photoNotice;
        try
        {
            var resolved = new PrimaryPhotoResolver(new(_photosRoot), PhotoBitmapLoader.CanLoad).Resolve(Item, _photosRoot, choice);
            previewPath = resolved.DisplayPath; photoNotice = resolved.Notice ?? preferences.ReadNotice;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            previewPath = null;
            photoNotice = "La foto elegida no está disponible; tu elección se conserva. " + ex.Message;
            try { previewPath = new PrimaryPhotoResolver(new(_photosRoot), PhotoBitmapLoader.CanLoad).Resolve(Item, _photosRoot, null).DisplayPath; }
            catch (Exception fallbackError) when (fallbackError is IOException or UnauthorizedAccessException) { }
        }
        if (thumbnailOnly) return new(previewPath, photoNotice, [], ThumbnailOnly: true);
        var photos = Item.Photos.Select(photo => new PhotoCard(photo, _photosRoot, Item.Id,
            choice?.RelativePath.Equals(photo.RelativePath, StringComparison.OrdinalIgnoreCase) == true ? choice.Variant : PhotoVariant.Studio)).ToList();
        return new(previewPath, photoNotice, photos);
    }

    public void ApplyPhotoPresentation(PreparedPhotoPresentation presentation)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        if (presentation.Version != _photoVersion) return;
        PreviewPath = presentation.PreviewPath;
        IsThumbnailPresentationPending = false;
        PhotoNotice = presentation.PhotoNotice;
        if (!presentation.ThumbnailOnly) Photos = presentation.Photos;
        foreach (var name in new[] { nameof(PreviewPath), nameof(Photos), nameof(PhotoNotice), nameof(IsThumbnailPresentationPending) })
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));
    }

    public void RefreshPhotoPresentation()
    {
        _preparation = _thumbnailPreparation = null;
        _photoVersion++;
        ApplyPhotoPresentation(BuildPhotoPresentation() with { Version = _photoVersion });
    }

    public ClothingItem Item { get; }
    public string? PreviewPath { get; private set; }
    public bool IsThumbnailPresentationPending { get; private set; } = true;
    public string? PhotoNotice { get; private set; }
    public string Title { get; }
    public string CardTitle => string.IsNullOrWhiteSpace(Item.Brand) ? Item.Category : Item.Brand;
    public string CardSubtitle => string.IsNullOrWhiteSpace(Item.Brand) || string.IsNullOrWhiteSpace(Item.Colors)
        ? Subtitle : Item.Category + " · " + Item.Colors;
    public Brush CardColorSwatch => ColorGuideOptions.All.FirstOrDefault(color => color.Family == GarmentColor.For(Item))?.Swatch ?? Brushes.Transparent;
    public bool HasKnownCardColor => GarmentColor.For(Item) != ColorFamily.Unknown;
    public string Subtitle { get; }
    public string ConditionLabel { get; }
    public string PhotoSummary { get; }
    public IReadOnlyList<PhotoCard> Photos { get; private set; } = [];
    public string SearchText => $"{Item.Id} {Item.Category} {Item.Brand} {Item.Model} {Item.Colors} {Item.Uses}";
}

public sealed class PhotoCard
{
    public PhotoCard(ClothingPhoto photo, string photosRoot, string itemId, PhotoVariant preferredVariant = PhotoVariant.Studio)
    {
        Photo = photo;
        ItemId = itemId;
        var sourcePath = Path.Combine(photosRoot, photo.RelativePath.Replace('/', Path.DirectorySeparatorChar));
        var studioPath = Path.Combine(Path.GetDirectoryName(sourcePath) ?? photosRoot, "studio", Path.GetFileName(sourcePath));
        OriginalPath = sourcePath;
        StudioPath = studioPath;
        try
        {
            PrimaryPhotoPreferencesStoreForApp.ValidatePhotoPaths(photosRoot, photo.RelativePath, itemId);
            OriginalAvailable = File.Exists(sourcePath) && PhotoBitmapLoader.CanLoad(sourcePath);
            StudioAvailable = File.Exists(studioPath) && new StudioApprovalStore(photosRoot).GetStatus(photo.RelativePath,
                StudioPublicationService.Hash(studioPath)) is StudioApprovalStatus.Approved or StudioApprovalStatus.LegacyApproved && PhotoBitmapLoader.CanLoad(studioPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        DisplayPath = preferredVariant == PhotoVariant.Original && OriginalAvailable ? sourcePath :
            StudioAvailable ? studioPath : OriginalAvailable ? sourcePath : "";
        RoleLabel = photo.Role switch
        {
            PhotoRole.Front => "Frontal",
            PhotoRole.Back => "Trasera",
            PhotoRole.Label => "Etiqueta",
            _ => "Detalle"
        };
    }

    public string DisplayPath { get; }
    public string ItemId { get; }
    public bool OriginalAvailable { get; }
    public bool StudioAvailable { get; }
    public ClothingPhoto Photo { get; }
    public string OriginalPath { get; }
    public string StudioPath { get; }
    public string RoleLabel { get; }
}

public sealed class SuggestionRow : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    public SuggestionRow(OutfitSuggestion suggestion, string photosRoot)
    {
        Row = new ItemRow(suggestion.Item, photosRoot, preparePhotoPresentation: false);
        _ = Row.RefreshThumbnailPresentationAsync();
        Row.PropertyChanged += (_, changed) =>
        {
            if (changed.PropertyName != nameof(ItemRow.PreviewPath)) return;
            PropertyChanged?.Invoke(this, new(nameof(PreviewPath)));
            PropertyChanged?.Invoke(this, new(nameof(HasPhoto)));
        };
        Title = string.IsNullOrWhiteSpace(suggestion.Item.Brand)
            ? suggestion.Item.Category
            : $"{suggestion.Item.Brand} · {suggestion.Item.Category}";
        Reason = $"{suggestion.Reason} ({suggestion.Item.Colors})";
        ScoreLabel = $"{suggestion.Score}/12";
    }

    public string Title { get; }
    public string Reason { get; }
    public string ScoreLabel { get; }
    public ItemRow Row { get; }
    public string? PreviewPath => Row.PreviewPath;
    public bool HasPhoto => PreviewPath is not null && File.Exists(PreviewPath);
}

public sealed record ConditionOption(Condition? Value, string Label);

public sealed record CategoryOption(string? Value, string Label);

public static class CategoryOptions
{
    public static IReadOnlyList<CategoryOption> All { get; } = GarmentTaxonomy.Categories
        .Select(category => new CategoryOption(category, category))
        .ToList();

    public static IReadOnlyList<CategoryOption> AllWithAll { get; } = [new(null, "Todos los tipos"), .. All];
}

public static class ConditionOptions
{
    public static IReadOnlyList<ConditionOption> All { get; } =
    [
        new(Condition.Unknown, "Sin indicar"),
        new(Condition.New, "Nueva"),
        new(Condition.LikeNew, "Como nueva"),
        new(Condition.Good, "Buen estado"),
        new(Condition.Worn, "Usada"),
        new(Condition.Damaged, "Dañada")
    ];

    public static IReadOnlyList<ConditionOption> AllWithAll { get; } = [new(null, "Todos los estados"), .. All];

    public static string LabelFor(Condition condition) => All.First(option => option.Value == condition).Label;
}

public sealed record ColorGuideRow(string Label, ColorFamily Family, SolidColorBrush Swatch);

public static class ColorGuideOptions
{
    public static IReadOnlyList<ColorGuideRow> All { get; } =
    [
        new("Negro", ColorFamily.Black, Brush(31, 31, 31)),
        new("Blanco", ColorFamily.White, Brush(248, 245, 239)),
        new("Gris", ColorFamily.Gray, Brush(145, 145, 145)),
        new("Beige", ColorFamily.Beige, Brush(205, 181, 147)),
        new("Marrón", ColorFamily.Brown, Brush(116, 78, 52)),
        new("Marino", ColorFamily.Navy, Brush(31, 52, 93)),
        new("Azul", ColorFamily.Blue, Brush(57, 113, 174)),
        new("Verde", ColorFamily.Green, Brush(82, 124, 82)),
        new("Rojo", ColorFamily.Red, Brush(174, 63, 65)),
        new("Naranja", ColorFamily.Orange, Brush(215, 122, 49)),
        new("Amarillo", ColorFamily.Yellow, Brush(224, 190, 61)),
        new("Morado", ColorFamily.Purple, Brush(121, 78, 145)),
        new("Rosa", ColorFamily.Pink, Brush(211, 126, 151)),
        new("Crema", ColorFamily.Cream, Brush(239, 225, 194)),
        new("Azul claro", ColorFamily.LightBlue, Brush(150, 191, 218)),
        new("Teja", ColorFamily.Terracotta, Brush(173, 83, 57)),
        new("Mostaza", ColorFamily.Mustard, Brush(183, 144, 38)),
        new("Burdeos", ColorFamily.Burgundy, Brush(111, 40, 56))
    ];

    private static SolidColorBrush Brush(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}

public static class DataPaths
{
    public static string FindDataRoot()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var directory = new DirectoryInfo(start);
            while (directory is not null)
            {
                var candidate = Path.Combine(directory.FullName, "data", "wardrobe");
                if (Directory.Exists(Path.Combine(candidate, "photos"))) return candidate;
                directory = directory.Parent;
            }
        }

        var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiRopero", "data", "wardrobe");
        Directory.CreateDirectory(fallback);
        return fallback;
    }
}
