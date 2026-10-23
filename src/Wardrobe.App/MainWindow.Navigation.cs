using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Wardrobe.Domain;

namespace Wardrobe.App;

public partial class MainWindow
{
    private CategoryGroup? _family;
    private bool _familyHome;
    private bool _detailsOpen;
    private bool _updatingNavigation;
    private bool _navigationReady;
    private bool _homeAfterEditor;
    private bool _settingsOpen;
    private readonly PhotoPresentationScheduler _photoPresentationScheduler = new();
    private DispatcherTimer? _realizedPhotoPresentationTimer;

    private void Home_Click(object sender, RoutedEventArgs e)
    {
        if (!IsCatalogReady) { _startupSection = DesktopSection.Wardrobe; return; }
        if (_editorBusy) return;
        if (_editorOpen)
        {
            _homeAfterEditor = true;
            RequestCloseEditor();
            return;
        }
        FamilyHome_Click(sender, e);
        HomeButton.Focus();
    }
    private static readonly CategoryGroup[] MainFamilies = [CategoryGroup.Tops, CategoryGroup.Bottoms, CategoryGroup.Footwear, CategoryGroup.Outerwear];

    private static CategoryGroup FamilyFor(ClothingItem item)
    {
        var group = GarmentTaxonomy.GroupFor(item.Category);
        return MainFamilies.Contains(group) ? group : CategoryGroup.Unknown;
    }

    private static string FamilyLabel(CategoryGroup group) => group switch
    {
        CategoryGroup.Tops => "Arriba", CategoryGroup.Bottoms => "Pantalones",
        CategoryGroup.Footwear => "Calzado", CategoryGroup.Outerwear => "Abrigos", _ => "Baño y otros"
    };

    private void InitializeNavigation()
    {
        _navigationReady = true;
        ItemsList.PreviewMouseLeftButtonUp += GarmentCard_Click;
        ItemsList.PreviewKeyDown += Gallery_KeyDown;
        _realizedPhotoPresentationTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(140)
        };
        _realizedPhotoPresentationTimer.Tick += (_, _) =>
        {
            _realizedPhotoPresentationTimer?.Stop();
            QueueRealizedPhotoPresentation();
        };
        ItemsList.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(ItemsList_ScrollChanged));
        RefreshFamilies(); ShowNavigationPage();
    }

    private async void QueuePhotoPresentation(IEnumerable<ItemRow> rows, Action? afterEachPrepared = null)
    {
        // The caller supplies only realized cards (or the few category covers).
        // Preparation is already serialized; a fixed cap strands larger viewports.
        var pending = rows.Where(row => row.IsThumbnailPresentationPending && row.Item.Photos.Count > 0).ToArray();
        if (pending.Length == 0) return;
        try
        {
            var navigation = _navigation.State;
            await _photoPresentationScheduler.ScheduleAsync(cancellation =>
                _catalogPresentation.PresentVisiblePhotosAsync(pending, navigation.Generation, cancellation, afterEachPrepared));
        }
        catch (ObjectDisposedException)
        {
            // La ventana se cerró mientras quedaba una actualización de miniaturas en cola.
        }
    }

    private void ItemsList_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (Math.Abs(e.VerticalChange) < double.Epsilon && Math.Abs(e.ExtentHeightChange) < double.Epsilon) return;
        ScheduleRealizedPhotoPresentation();
    }

    private void ScheduleRealizedPhotoPresentation()
    {
        _realizedPhotoPresentationTimer?.Stop();
        _realizedPhotoPresentationTimer?.Start();
    }

    private void QueueRealizedPhotoPresentation()
    {
        var realized = ItemsList.Items.Cast<ItemRow>()
            .Where(row => ItemsList.ItemContainerGenerator.ContainerFromItem(row) is ListBoxItem)
            .ToArray();
        QueuePhotoPresentation(realized);
    }

    private void RefreshFamilies()
    {
        BindFamilyCards(queuePhotoPreparation: false);
    }

    private void BindFamilyCards(bool queuePhotoPreparation)
    {
        var groups = MainFamilies.AsEnumerable();
        if (_allRows.Any(r => FamilyFor(r.Item) == CategoryGroup.Unknown)) groups = groups.Append(CategoryGroup.Unknown);
        var families = groups.Select(group =>
        {
            var rows = _allRows.Where(r => FamilyFor(r.Item) == group).ToList();
            return new FamilyCard(group, FamilyLabel(group), rows.Count,
                string.Join(" · ", rows.Select(r => r.Item.Category).Distinct().Take(4)),
                rows.FirstOrDefault(r => r.PreviewPath is not null)?.PreviewPath, _family == group);
        }).ToList();
        FamilyNav.ItemsSource = FamilyCards.ItemsSource = families;
        RefreshSubtypeChoices();
        if (queuePhotoPreparation)
        {
            QueuePhotoPresentation(
                families.Select(family => _allRows.FirstOrDefault(row => row.Item.Photos.Count > 0 && FamilyFor(row.Item) == family.Group)).OfType<ItemRow>(),
                () => BindFamilyCards(queuePhotoPreparation: false));
        }
    }

    private void RefreshSubtypeChoices()
    {
        var category = CategoryFilter.SelectedValue as string;
        var types = _allRows.Where(r => _family is null || FamilyFor(r.Item) == _family).Select(r => r.Item.Category).Distinct().Order().ToList();
        // Retain a selected filter even if editing its last garment temporarily makes its count zero.
        if (!string.IsNullOrWhiteSpace(category) && !types.Contains(category)) types.Add(category);
        _updatingNavigation = true;
        try
        {
            CategoryFilter.ItemsSource = new[] { new CategoryOption(null, "Todos") }.Concat(types.Select(t => new CategoryOption(t, t))).ToList();
            CategoryFilter.SelectedIndex = 0;
            if (category is not null) CategoryFilter.SelectedValue = category;
        }
        finally { _updatingNavigation = false; }
        CategoryFilter.Visibility = _family is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Family_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: CategoryGroup group }) return;
        LeaveToday();
        _favoritesOnly = false;
        _family = group; _familyHome = false; _detailsOpen = false;
        NavigateTo(DesktopSection.Wardrobe);
        _updatingNavigation = true; CategoryFilter.SelectedIndex = 0; _updatingNavigation = false;
        RefreshFamilies(); ApplyFilters();
        ScheduleRealizedPhotoPresentation();
    }

    private void AllGarments_Click(object sender, RoutedEventArgs e)
    {
        LeaveToday();
        _favoritesOnly = false;
        _family = null; _familyHome = false; _detailsOpen = false;
        NavigateTo(DesktopSection.Wardrobe);
        _updatingNavigation = true; CategoryFilter.SelectedIndex = 0; _updatingNavigation = false;
        RefreshFamilies(); ApplyFilters();
        ScheduleRealizedPhotoPresentation();
    }

    private void FamilyHome_Click(object sender, RoutedEventArgs e)
    {
        LeaveToday();
        _favoritesOnly = false;
        _family = null; _detailsOpen = false;
        NavigateTo(DesktopSection.Wardrobe);
        ClearFilters_Click(sender, e);
        _familyHome = false; RefreshFamilies(); ShowNavigationPage(); ScheduleRealizedPhotoPresentation();
    }

    private void BackToGallery_Click(object sender, RoutedEventArgs e)
    { _familyHome = false; _detailsOpen = false; NavigateTo(DesktopSection.Wardrobe); ShowNavigationPage(); ItemsList.Focus(); }

    private void ShowNavigationPage()
    {
        UpdateSidebarSelection(_settingsOpen ? DesktopSection.Settings : _todayOpen ? DesktopSection.Today : DesktopSection.Wardrobe);
        StartupSettings.Visibility = _settingsOpen ? Visibility.Visible : Visibility.Collapsed;
        if (_settingsOpen)
        {
            TodayHost.Visibility = FamilyHome.Visibility = GalleryPage.Visibility = DetailPanel.Visibility = CatalogFilterPanel.Visibility = Visibility.Collapsed;
            PageTitle.Text = "Ajustes";
            CreateOutfitButton.Visibility = CatalogFiltersButton.Visibility = NewItemButton.Visibility = Visibility.Collapsed;
            return;
        }
        NewItemButton.Visibility = _todayOpen ? Visibility.Collapsed : Visibility.Visible;
        TodayHost.Visibility = _todayOpen ? Visibility.Visible : Visibility.Collapsed;
        PageTitle.Text = _todayOpen ? "Hoy" : "Tu armario";
        CreateOutfitButton.Visibility = _todayOpen ? Visibility.Collapsed : Visibility.Visible;
        CatalogFiltersButton.Visibility = _todayOpen ? Visibility.Collapsed : Visibility.Visible;
        if (_todayOpen)
        { FamilyHome.Visibility = GalleryPage.Visibility = DetailPanel.Visibility = Visibility.Collapsed; return; }
        FamilyHome.Visibility = _familyHome && !_detailsOpen ? Visibility.Visible : Visibility.Collapsed;
        GalleryPage.Visibility = !_familyHome ? Visibility.Visible : Visibility.Collapsed;
        DetailPanel.Visibility = _detailsOpen && _selectedItem is not null ? Visibility.Visible : Visibility.Collapsed;
        DetailPanel.Width = Math.Min(900, Math.Max(1, CatalogLayout.ActualWidth - SidebarColumn.ActualWidth - SidebarGutterColumn.ActualWidth));
        PageTitle.Text = _todayOpen ? "Hoy" : "Tu armario";
        GalleryTitle.Text = _favoritesOnly ? "Mis favoritas" : _family is CategoryGroup group ? FamilyLabel(group) : "Todas las prendas";
        EmptyGalleryMessage.Text = _favoritesOnly && _favoriteIds.Count == 0
            ? "Tu selección empieza con una estrella. Pulsa ☆ en una prenda para guardarla aquí."
            : "No hay prendas con estos filtros. Prueba otra familia o limpia los filtros.";
        FavoriteItemsButton.Background = (Brush)FindResource(_favoritesOnly ? "SoftAccentBrush" : "PanelBrush");
        EmptyGalleryMessage.Visibility = ItemsList.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowSelectedDetail()
    {
        if (_selectedItem is null) return;
        // The collapsed detail tree can have no selected radio tab after initialization.
        // Opening a new detail context always starts with the garment's information.
        var opening = !_detailsOpen;
        if (opening) GarmentInformationTab.IsChecked = true;
        _detailsOpen = true;
        _familyHome = false;
        // SelectionChanged already presents a newly selected row in an open detail.
        if (opening && ItemsList.SelectedItem is ItemRow row) PresentSelectedItem(row);
        ShowNavigationPage();
    }

    private void Gallery_KeyDown(object sender, KeyEventArgs e)
    {
        var node = e.OriginalSource as DependencyObject;
        while (node is not null && node != ItemsList)
        {
            if (node is System.Windows.Controls.Primitives.ButtonBase) return;
            node = VisualTreeHelper.GetParent(node);
        }
        if (e.Key == Key.Enter) { ShowSelectedDetail(); e.Handled = true; }
        else if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            var columns = FindGalleryPanel(ItemsList)?.Columns ?? 1;
            var delta = e.Key switch { Key.Left => -1, Key.Right => 1, Key.Up => -columns, _ => columns };
            ItemsList.SelectedIndex = Math.Clamp(ItemsList.SelectedIndex + delta, 0, Math.Max(0, ItemsList.Items.Count - 1));
            if (ItemsList.SelectedItem is not null) ItemsList.ScrollIntoView(ItemsList.SelectedItem);
            ItemsList.UpdateLayout();
            if (ItemsList.ItemContainerGenerator.ContainerFromIndex(ItemsList.SelectedIndex) is ListBoxItem selected) selected.Focus();
            e.Handled = true;
        }
    }

    private static VirtualizingGalleryPanel? FindGalleryPanel(DependencyObject root)
    {
        if (root is VirtualizingGalleryPanel panel) return panel;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindGalleryPanel(VisualTreeHelper.GetChild(root, i)) is { } found) return found;
        return null;
    }

    private void GarmentCard_Click(object sender, MouseButtonEventArgs e)
    {
        var node = e.OriginalSource as DependencyObject;
        while (node is not null && node != ItemsList)
        {
            if (node is System.Windows.Controls.Primitives.ButtonBase) return;
            if (node is ListBoxItem) { ShowSelectedDetail(); return; }
            node = VisualTreeHelper.GetParent(node);
        }
    }

    private void NavigationFilterChanged()
    {
        if (!_featuresReady || _updatingNavigation) return;
        LeaveToday();
        if (_navigationReady) { _familyHome = false; _detailsOpen = false; }
        NavigateTo(DesktopSection.Wardrobe);
        ApplyFilters();
    }
}

public sealed record FamilyCard(CategoryGroup Group, string Label, int Count, string Description, string? PreviewPath, bool IsSelected)
{
    public string CountLabel => Count == 1 ? "1 prenda" : $"{Count} prendas";
    public bool HasItems => Count > 0;
}
