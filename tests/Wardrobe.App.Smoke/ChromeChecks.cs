using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Automation;
using System.Windows.Threading;
using Wardrobe.App;
using Wardrobe.App.Today;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Today;
using Wardrobe.Today;

internal static partial class Program
{
    private static void RunSidebarShellChecks(string output)
    {
        var root = Directory.CreateTempSubdirectory("wardrobe-sidebar-shell-").FullName;
        var data = Directory.CreateDirectory(Path.Combine(root, "data")).FullName;
        Directory.CreateDirectory(Path.Combine(data, "photos"));
        var secure = Directory.CreateDirectory(Path.Combine(root, "secure")).FullName;
        var clock = new TodaySmokeClock();
        var store = new WardrobeStore(Path.Combine(data, "wardrobe.db"), clock); store.Initialize();
        foreach (var seed in WardrobeSeedData.Items) { store.Save(ClothingItem.Create(seed.Id, seed.Category)); store.Trash(seed.Id); }
        store.Save(TodayItem("SHELL-TOP", "Camisa", ColorFamily.White));
        var identity = new TodaySmokeIdentity();
        using var cache = new FileTodayWeatherStore(data);
        var weather = new TodayWeatherCoordinator(identity, cache, new TodaySmokeClient(), new TodaySmokeEnvironment { Online = false }, clock);
        TodayView Factory(WardrobeStore s, string p, TimeProvider c) => new(new(new(s, () => identity.Id), weather, c), weather,
            new(new FakeDesktopLocation(), c), s, p, c);
        var app = new Wardrobe.App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown }; app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var main = new MainWindow(data, secure, clock, Factory) { Left = -10000, Top = -10000, ShowInTaskbar = false };
        try
        {
            main.Show(); Pump(); Click(main, "SideNavArmarioButton");
            var pending = store.GetPendingSyncOperations().Count;
            foreach (var width in new[] { 1024, 1440 })
            {
                main.MinWidth = width; main.Width = width; main.Height = 800; Pump(); main.UpdateLayout();
                Require(main.ActualWidth >= width - 20, "SidebarLayoutChecksExerciseTheRequestedWindowWidth");
                var side = (FrameworkElement)main.FindName("SidebarPanel");
                var title = (FrameworkElement)main.FindName("PageTitle");
                var brand = (FrameworkElement)main.FindName("HomeButton");
                Require(side.TranslatePoint(new(0, 0), main).Y <= title.TranslatePoint(new(0, 0), main).Y &&
                    brand.TranslatePoint(new(0, 0), main).X < title.TranslatePoint(new(0, 0), main).X,
                    "SidebarBrandOccupiesTheIntegratedRailNotTheContentHeader");
                var search = (FrameworkElement)main.FindName("SearchBox");
                var density = (FrameworkElement)main.FindName("GalleryDensityBox");
                Require(search.ActualWidth >= 160 && search.TransformToAncestor(main).TransformBounds(new Rect(search.RenderSize)).Right <=
                    density.TranslatePoint(new(0, 0), main).X,
                    "SearchAndPhotoSizeRemainSeparateAtSupportedWindowWidths");
            }
            var expanded = new[] { "TodayButton", "SideNavArmarioButton", "DashboardButton", "SideNavStatisticsButton", "SettingsNavigationButton" };
            var compact = new[] { "CompactTodayButton", "CompactWardrobeButton", "CompactOutfitsButton", "CompactStatisticsButton", "CompactSettingsButton" };
            var sidebarColumn = (ColumnDefinition)main.FindName("SidebarColumn");
            var resize = (GridSplitter)main.FindName("SidebarResizeHandle");
            sidebarColumn.Width = new GridLength(160); main.UpdateLayout();
            resize.RaiseEvent(new DragCompletedEventArgs(0, 0, false) { RoutedEvent = Thumb.DragCompletedEvent }); Pump();
            foreach (var name in expanded)
            {
                var button = (Button)main.FindName(name);
                var caption = Descendants<TextBlock>(button).Single();
                Require(caption.TransformToAncestor(button).TransformBounds(new Rect(caption.RenderSize)).Right <= button.ActualWidth,
                    "MinimumSidebarWidthKeepsNavigationCaptionsInsideTheirButtons");
            }
            sidebarColumn.Width = new GridLength(200); main.UpdateLayout();
            resize.RaiseEvent(new DragCompletedEventArgs(0, 0, false) { RoutedEvent = Thumb.DragCompletedEvent }); Pump();
            foreach (var width in new[] { 680, 720 })
            {
                main.MinWidth = 1024; main.Width = 1024;
                sidebarColumn.Width = new GridLength(width); main.UpdateLayout();
                resize.RaiseEvent(new DragCompletedEventArgs(0, 0, false) { RoutedEvent = Thumb.DragCompletedEvent }); Pump(); main.UpdateLayout();
                var headerControls = new[] { "PageTitle", "CatalogSummary", "CatalogFiltersButton", "CreateOutfitButton", "NewItemButton" }
                    .Select(name => (FrameworkElement)main.FindName(name)).ToArray();
                var contentLeft = ((FrameworkElement)main.FindName("GalleryPage")).TranslatePoint(new(0, 0), main).X;
                Require(headerControls.All(control => control.TranslatePoint(new(0, 0), main).X >= contentLeft &&
                    control.TranslatePoint(new(control.ActualWidth, 0), main).X <= main.ActualWidth),
                    "WideSidebarKeepsHeaderTitleAndActionsWithinTheContentColumn");
                var titleBounds = headerControls[0].TransformToAncestor(main).TransformBounds(new Rect(headerControls[0].RenderSize));
                Require(headerControls.Skip(2).All(control => !titleBounds.IntersectsWith(control.TransformToAncestor(main).TransformBounds(new Rect(control.RenderSize)))),
                    "WideSidebarDoesNotOverlapHeaderActionsAndTitle");
            }
            sidebarColumn.Width = new GridLength(200); main.MinWidth = 1440; main.Width = 1440; main.UpdateLayout();
            resize.RaiseEvent(new DragCompletedEventArgs(0, 0, false) { RoutedEvent = Thumb.DragCompletedEvent }); Pump();
            void AssertSelection(int active)
            {
                var selectionIsCorrect = true;
                var accessibilityIsCorrect = true;
                for (var index = 0; index < expanded.Length; index++)
                {
                    var full = (Button)main.FindName(expanded[index]);
                    var small = (Button)main.FindName(compact[index]);
                    selectionIsCorrect &= Selector.GetIsSelected(full) == (index == active) && Selector.GetIsSelected(small) == (index == active);
                    accessibilityIsCorrect &= AutomationProperties.GetItemStatus(full) == (index == active ? "Sección actual" : "") &&
                        AutomationProperties.GetItemStatus(small) == (index == active ? "Sección actual" : "");
                }
                Require(selectionIsCorrect, "SidebarSelectionIdentifiesOnlyTheCurrentSectionInBothModes");
                Require(accessibilityIsCorrect, "SidebarSelectionIsExposedToAssistiveTechnology");
            }
            AssertSelection(1);
            Click(main, "TodayButton"); AssertSelection(0);
            Click(main, "SettingsNavigationButton"); AssertSelection(4);
            Click(main, "SideNavArmarioButton"); Click(main, "DashboardButton"); AssertSelection(2);
            ((Button)((WardrobeDashboard)((ContentControl)main.FindName("PhotoModalContent")).Content).FindName("CloseButton"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); AssertSelection(1);
            Click(main, "SideNavStatisticsButton"); AssertSelection(3);
            ((Button)((StatisticsView)((ContentControl)main.FindName("PhotoModalContent")).Content).FindName("CloseStatisticsButton"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); AssertSelection(1);
            var gallery = (ListBox)main.FindName("ItemsList"); gallery.SelectedIndex = 0;
            gallery.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(main), 0, System.Windows.Input.Key.Enter) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent }); Pump();
            Click(main, "DashboardButton"); main.MinHeight = 840; main.Height = 840; Pump(); main.UpdateLayout();
            Require(Selector.GetIsSelected((Button)main.FindName("DashboardButton")),
                "ResizingWithUnderlyingGarmentDetailsKeepsTheDisplayedOutfitsSectionSelected");
            ((Button)((WardrobeDashboard)((ContentControl)main.FindName("PhotoModalContent")).Content).FindName("CloseButton"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); AssertSelection(1);
            Click(main, "SettingsNavigationButton"); Click(main, "SideNavStatisticsButton");
            Require(Selector.GetIsSelected((Button)main.FindName("SideNavStatisticsButton")),
                "StatisticsOpenedFromSettingsHighlightsStatisticsNotItsUnderlyingPage");
            ((Button)((StatisticsView)((ContentControl)main.FindName("PhotoModalContent")).Content).FindName("CloseStatisticsButton"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); AssertSelection(4);
            Click(main, "DashboardButton"); AssertSelection(2);
            ((Button)((WardrobeDashboard)((ContentControl)main.FindName("PhotoModalContent")).Content).FindName("CloseButton"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); AssertSelection(4);
            Click(main, "TodayButton"); Click(main, "SideNavStatisticsButton"); AssertSelection(3);
            ((Button)((StatisticsView)((ContentControl)main.FindName("PhotoModalContent")).Content).FindName("CloseStatisticsButton"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); AssertSelection(0);
            var sync = main.FindName("SidebarSyncButton") as Button;
            Require(sync is { IsVisible: true } && AutomationProperties.GetName(sync).Contains("sincronización", StringComparison.OrdinalIgnoreCase),
                "SidebarOffersAnAccessibleShortcutToSyncDetails");
            sync!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); AssertSelection(4);
            Require(((TabControl)main.FindName("SettingsSections")).SelectedIndex == 2,
                "SidebarSyncShortcutOpensThePendingChangesSection");
            var settings = (FrameworkElement)main.FindName("SettingsNavigationButton");
            Require(settings.TranslatePoint(new(0, 0), main).Y > main.ActualHeight / 2,
                "SettingsStayAnchoredBelowTheMainNavigation");
            Click(main, "SidebarToggleButton");
            Require(((FrameworkElement)main.FindName("CompactSidebarContent")).IsVisible &&
                ((Button)main.FindName("SidebarToggleButton")).IsKeyboardFocused,
                "CollapsingTheIntegratedSidebarKeepsItsToggleKeyboardReachable");
            Click(main, "CompactWardrobeButton"); AssertSelection(1);
            Click(main, "SidebarToggleButton"); AssertSelection(1);
            Require(store.GetPendingSyncOperations().Count == pending,
                "SidebarNavigationDoesNotWriteGarmentsOrQueueSyncChanges");
            Descendants<Button>(gallery).Single(button => button.Tag as string == "SHELL-TOP")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(store.GetFavoriteItemIds().Contains("SHELL-TOP") && store.GetPendingSyncOperations().Count == pending + 1,
                "FavoriteFixtureQueuesAnActualLocalChange");
            Require(((TextBlock)main.FindName("SidebarSyncLabel")).Text == $"{pending + 1} cambios pendientes",
                "SidebarPendingSummaryRefreshesImmediatelyAfterAFavoriteChange");
            Click(main, "NewItemButton");
            ((TextBox)main.FindName("ModelBox")).Text = "Prenda de prueba del lateral";
            Click(main, "SaveButton");
            Require(store.GetAll().Any(item => item.Model == "Prenda de prueba del lateral") &&
                store.GetPendingSyncOperations().Count == pending + 2,
                "GarmentSaveFixtureAddsANewQueuedGarment");
            Require(((TextBlock)main.FindName("SidebarSyncLabel")).Text == $"{pending + 2} cambios pendientes",
                "SidebarPendingSummaryRefreshesImmediatelyAfterSavingAGarment");
            Click(main, "HomeButton");
            void SettleSidebar(string name)
            {
                var panel = (FrameworkElement)main.FindName(name);
                var timer = System.Diagnostics.Stopwatch.StartNew();
                do { Pump(); Thread.Sleep(16); } while (panel.Opacity < .999 && timer.Elapsed < TimeSpan.FromSeconds(2));
                Require(panel.Opacity >= .999 && panel.ActualHeight > 300,
                    "SidebarRevealCompletesWithVisibleNavigationBeforeCapture");
            }
            Directory.CreateDirectory(output); SettleSidebar("ExpandedSidebarContent"); Render(main, Path.Combine(output, "sidebar-shell-expanded.png"));
            Click(main, "SidebarToggleButton"); SettleSidebar("CompactSidebarContent"); Render(main, Path.Combine(output, "sidebar-shell-compact.png"));
        }
        finally { main.Close(); app.Shutdown(); }
        Console.WriteLine("PASS: Integrated sidebar navigation, adaptive header and sync shortcut.");
    }

    private static void ChromeChecks(MainWindow main, string sandbox, string data)
    {
        Require(main.Icon is not null, "Mi Ropero identifies itself with its own window icon");

        var toggle = main.FindName("SidebarToggleButton") as Button;
        var sidebar = main.FindName("SidebarPanel") as FrameworkElement;
        var compactSidebar = main.FindName("CompactSidebarContent") as FrameworkElement;
        var home = main.FindName("GalleryPage") as FrameworkElement;
        Require(toggle is not null && sidebar is not null && compactSidebar is not null && home is not null,
            "Sidebar exposes an always reachable collapse control");

        var layout = main.FindName("CatalogLayout") as Grid;
        var splitter = main.FindName("SidebarResizeHandle") as GridSplitter;
        var sidebarColumn = main.FindName("SidebarColumn") as ColumnDefinition;
        Require(layout is not null && splitter is not null && sidebarColumn is not null &&
            ReferenceEquals(VisualTreeHelper.GetParent(splitter), layout),
            "Sidebar drag handle directly resizes the catalog columns");

        sidebarColumn!.Width = new GridLength(680);
        main.UpdateLayout();
        splitter!.RaiseEvent(new DragCompletedEventArgs(0, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
        Pump();
        Require(sidebarColumn.ActualWidth >= 675,
            "Sidebar preserves a deliberately wide personal layout");

        Click(main, "HomeButton");
        Pump();
        var expandedWidth = home!.ActualWidth;
        toggle!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        Require(sidebar!.Visibility == Visibility.Visible && compactSidebar!.Visibility == Visibility.Visible && sidebarColumn.ActualWidth <= 65 && home.ActualWidth > expandedWidth,
            $"Collapsing sidebar retains a compact rail and gives its space to the garment area (sidebar {sidebar.Visibility}; {expandedWidth:F0}px to {home.ActualWidth:F0}px)");
        Render(main, Path.Combine(sandbox, "sidebar-collapsed.png"));

        var reopened = new MainWindow { Left = -10000, Top = -10000 };
        reopened.Show();
        Pump();
        Require((reopened.FindName("CompactSidebarContent") as FrameworkElement)?.Visibility == Visibility.Visible,
            "Compact sidebar preference survives reopening Mi Ropero");
        reopened.Close();

        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        Require(sidebar!.Visibility == Visibility.Visible && compactSidebar!.Visibility == Visibility.Collapsed && home!.ActualWidth < expandedWidth + 1,
            "Expanding sidebar restores navigation without losing the main view");

        var color = main.FindName("ColorFilter") as ComboBox;
        Require(color is not null, "Catalog keeps a color selector");
        Click(main, "CatalogFiltersButton");
        Descendants<Expander>(main).First().IsExpanded = true;
        Pump();
        Require(color!.SelectedItem is FeatureOption { Label: "Todos los colores" },
            "Closed dropdown keeps its selected color label");
        color!.IsDropDownOpen = true;
        Pump();
        var popup = color.Template.FindName("PART_Popup", color) as Popup;
        var trigger = color.Template.FindName("DropDownToggle", color) as ToggleButton;
        Require(popup?.PlacementTarget == trigger,
            "Dropdown opens directly below the selector the user chose");
        Require(color.MinHeight >= 38 && color.Padding.Left >= 8 && color.BorderThickness.Left <= 1,
            "Dropdown uses the same rounded minimal surface as the rest of the app");
        color.IsDropDownOpen = false;
        Render(main, Path.Combine(sandbox, "sidebar-expanded.png"));
    }
}
