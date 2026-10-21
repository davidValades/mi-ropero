using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Wardrobe.App;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Photos;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
internal static partial class Program
{
    private static void RunTodayNavigationSandbox(string workspace)
    {
        VerifyDesktopNavigationCoordinatorContract();
        var root = Directory.CreateTempSubdirectory("wardrobe-today-nav-").FullName;
        var data = Path.Combine(root, "data", "wardrobe"); var photos = Path.Combine(data, "photos"); Directory.CreateDirectory(photos);
        var store = new WardrobeStore(Path.Combine(data, "wardrobe.db")); store.Initialize();
        // Existing startup seeding is outside this feature. Known synthetic tombstones
        // prevent it from injecting unrelated garments into this literal seven-item fixture.
        foreach (var seed in WardrobeSeedData.Items) { store.Save(ClothingItem.Create(seed.Id, seed.Category)); store.Trash(seed.Id); }
        foreach (var item in new[] { TodayItem("W901", "Camisa", ColorFamily.White), TodayItem("W902", "Chino", ColorFamily.Beige),
            TodayItem("W903", "Zapatos", ColorFamily.White), TodayItem("W904", "Camisa", ColorFamily.Navy), TodayItem("W905", "Zapatos", ColorFamily.White),
            TodayItem("W906", "Chaqueta", ColorFamily.Navy), TodayItem("W907", "Camiseta", ColorFamily.White), TodayItem("W908", "Pantalón", ColorFamily.Black) }) store.Save(item);
        var laundry = store.GetById("W907")!; laundry.Availability = Availability.Laundry; store.Save(laundry); store.Trash("W908");
        Directory.CreateDirectory(Path.Combine(photos, "W901"));
        using (var image = new SixLabors.ImageSharp.Image<Rgba32>(40, 50, new Rgba32(220, 40, 40))) image.SaveAsWebp(Path.Combine(photos, "W901", "front.webp"));
        var withPhoto = store.GetById("W901")!; withPhoto.AddPhoto(new("W901/front.webp", PhotoRole.Front, "front.webp", "front.webp")); store.Save(withPhoto);
        new PrimaryPhotoPreferencesStore(data).Save("W901", new("W901/front.webp", PhotoVariant.Original));
        var prior = Directory.GetCurrentDirectory(); Directory.SetCurrentDirectory(root);
        var app = new Wardrobe.App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown }; app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var main = new MainWindow { Left = -10000, Top = -10000 }; main.Show(); Pump();
        try
        {
            Require(((ContentControl)main.FindName("TodayHost")).Visibility == Visibility.Visible, "Today is the native start page, with wardrobe still one click away");
            Require(!((Button)main.FindName("NewItemButton")).IsVisible, "TodayHasOneAddGarmentActionInsteadOfDuplicatedHeaderAndWidget");
            var armario = (Button)main.FindName("SideNavArmarioButton");
            var statisticsNav = (Button)main.FindName("SideNavStatisticsButton");
            var filters = (Button)main.FindName("CatalogFiltersButton");
            var filterPanel = (FrameworkElement)main.FindName("CatalogFilterPanel");
            Require(filterPanel.Visibility == Visibility.Collapsed, "Catalogue filters stay out of sight until they are requested");
            var retainedToday = ((ContentControl)main.FindName("TodayHost")).Content;
            armario.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(((FrameworkElement)main.FindName("GalleryPage")).Visibility == Visibility.Visible, "Primary Armario navigation opens its photo gallery directly");
            ((Button)main.FindName("TodayButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(ReferenceEquals(retainedToday, ((ContentControl)main.FindName("TodayHost")).Content),
                "TodayNavigationRetainsTheViewAcrossWardrobeVisits");
            armario.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            filters.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(filterPanel.Visibility == Visibility.Visible, "Armario opens its catalogue controls on demand");
            statisticsNav.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(((ContentControl)main.FindName("PhotoModalContent")).Content?.GetType().Name == "StatisticsView", "Primary statistics navigation opens native visual statistics");
            ((Button)((UserControl)((ContentControl)main.FindName("PhotoModalContent")).Content!).FindName("CloseStatisticsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            var outboxBefore = store.GetPendingSyncOperations().Count; var catalogBefore = System.Text.Json.JsonSerializer.Serialize(store.GetAll());
            var search = (TextBox)main.FindName("SearchBox"); search.Text = "Camisa"; Pump();
            var settingsButton = main.FindName("SettingsNavigationButton") as Button;
            Require(settingsButton is not null, "SettingsHaveAnExplicitSidebarDestination");
            settingsButton!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            var settingsPage = main.FindName("StartupSettings") as FrameworkElement;
            Require(settingsPage?.IsVisible == true && ((Grid)main.FindName("CatalogContent")).IsEnabled,
                "SettingsKeepSidebarNavigationAvailable");
            Require(((TabControl)main.FindName("SettingsSections")).Items.Count == 4,
                "SettingsGroupAppearancePreferencesSyncAndData");
            ((TabControl)main.FindName("SettingsSections")).SelectedIndex = 2; Pump();
            var pendingChanges = (Panel)main.FindName("SettingsPendingChanges");
            Require(Descendants<TextBlock>(pendingChanges).Any(t => t.Text.Contains("W901") && t.Text.Contains("Camisa")),
                "SettingsDescribeTheActualPendingGarmentInsteadOfOnlyACount");
            var pendingPhoto = Descendants<AsyncPhoto>(pendingChanges).Single(p => p.Tag is ItemRow r && r.Item.Id == "W901");
            pendingPhoto.BringIntoView(); Pump();
            var photoWait = System.Diagnostics.Stopwatch.StartNew();
            while (pendingPhoto.Source is null && photoWait.Elapsed < TimeSpan.FromSeconds(5)) { Pump(); Thread.Sleep(10); }
            Require(pendingPhoto.Source is not null, "SettingsPendingGarmentLoadsItsActualThumbnail");
            Directory.CreateDirectory(Path.Combine(workspace, "artifacts", "desktop-today", "native"));
            Render(main, Path.Combine(workspace, "artifacts", "desktop-today", "native", "settings-sync.png"));
            statisticsNav.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            var statisticsOverlay = (StatisticsView)((ContentControl)main.FindName("PhotoModalContent")).Content;
            ((Button)statisticsOverlay.FindName("CloseStatisticsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(settingsPage!.IsVisible && ((TextBlock)main.FindName("PageTitle")).Text == "Ajustes",
                "SettingsReturnFromStatisticsRestoresTheUnderlyingPage");
            ((TabControl)main.FindName("SettingsSections")).SelectedIndex = 3; Pump();
            ((Button)main.FindName("MaintenanceButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            var maintenanceOverlay = (WardrobeDashboard)((ContentControl)main.FindName("PhotoModalContent")).Content;
            ((Button)maintenanceOverlay.FindName("CloseButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(settingsPage.IsVisible && ((Grid)main.FindName("CatalogContent")).IsEnabled,
                "SettingsReturnFromMaintenanceRestoresTheUnderlyingPage");
            armario.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(settingsPage?.Visibility == Visibility.Collapsed, "WardrobeNavigationLeavesSettingsWithoutAModalClose");
            // Home intentionally clears catalog filters; reapply the fixture's context.
            search.Text = "Camisa"; Pump();
            var sidebar = (ColumnDefinition)main.FindName("SidebarColumn"); sidebar.Width = new GridLength(310);
            ((Button)main.FindName("TodayButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            var today = (UserControl)((ContentControl)main.FindName("TodayHost")).Content;
            var statistics = Descendants<Button>(today).Single(b => Equals(b.Tag, "statistics")); statistics.Focus(); statistics.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            var host = (ContentControl)main.FindName("PhotoModalContent");
            Require(host.Content?.GetType().Name == "StatisticsView", "Today opens dedicated native visual statistics inside a modal");
            Require(Descendants<TextBlock>((UserControl)host.Content!).Any(t => t.Text == "7 prendas"), "Visual statistics include laundry and exclude deleted clothes");
            Require(((Panel)((UserControl)host.Content!).FindName("StatisticsMetricCards")).Children.Count == 4,
                "Visual statistics lead with four compact metric cards before detailed distributions");
            Require(Descendants<Expander>((UserControl)host.Content!).Count() >= 3,
                "Statistics keep category, color and brand detail behind compact expandable sections");
            var target = Path.Combine(workspace, "artifacts", "desktop-today", "native"); Directory.CreateDirectory(target);
            var statisticsView = (UserControl)host.Content!; statisticsView.LayoutTransform = new ScaleTransform(2, 2); Pump();
            Render(main, Path.Combine(target, "statistics-200.png"));
            ((Button)((UserControl)host.Content!).FindName("CloseStatisticsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(search.Text == "Camisa" && sidebar.Width.Value == 310 && ((ContentControl)main.FindName("TodayHost")).Content == today, "Statistics return preserves Today, sidebar and wardrobe filters");
            today.LayoutTransform = new ScaleTransform(2, 2); Pump(); Render(main, Path.Combine(target, "today-navigation-200.png")); today.LayoutTransform = Transform.Identity;
            ((Button)main.FindName("AllGarmentsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            var list = (ListBox)main.FindName("ItemsList"); list.SelectedItem = list.Items.Cast<ItemRow>().Single(r => r.Item.Id == "W901");
            typeof(MainWindow).GetMethod("ShowSelectedDetail", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(main, null); Pump();
            var info = main.FindName("GarmentInformationTab") as RadioButton; var ensemble = main.FindName("GarmentOutfitTab") as RadioButton; var activity = main.FindName("GarmentActivityTab") as RadioButton;
            Require(info is not null && ensemble is not null && activity is not null, "Native garment details offer Information, Outfit and Activity tabs");
            ensemble!.IsChecked = true; Pump();
            Require(((FrameworkElement)main.FindName("GarmentOutfitContent")).Visibility == Visibility.Visible && ((FrameworkElement)main.FindName("GarmentInformationContent")).Visibility == Visibility.Collapsed, "Outfit tab isolates matching proposals");
            activity!.IsChecked = true; Pump();
            var activityContent = (FrameworkElement)main.FindName("GarmentActivityContent");
            Require(activity.IsChecked == true, "Activity tab is selectable");
            Require(activityContent.Visibility == Visibility.Visible, "Activity tab makes its wear information visible");
            Require(((FrameworkElement)main.FindName("GarmentOutfitContent")).Visibility == Visibility.Collapsed,
                "Activity tab hides outfit proposals while keeping wear information available");
            info!.IsChecked = true; Pump(); Require(((FrameworkElement)main.FindName("GarmentInformationContent")).Visibility == Visibility.Visible, "Information tab restores facts and photo actions");
            new DesktopPreferencesStore(data).Save(new(OutfitOccasion.Smart, PaletteIntent.Related));
            var dashboard = new WardrobeDashboard(store, photos, store.GetById("W901"), 0);
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var composer = (OutfitComposer)typeof(WardrobeDashboard).GetField("_composer", flags)!.GetValue(dashboard)!;
            composer.SetOccasion(OutfitOccasion.Smart); composer.Choose(OutfitSlot.Bottoms, "W902"); composer.Choose(OutfitSlot.Footwear, "W903");
            typeof(WardrobeDashboard).GetMethod("RenderBuilder", flags)!.Invoke(dashboard, null);
            var mode = dashboard.FindName("BuilderPaletteBox") as ComboBox;
            Require(mode is not null && mode.SelectedValue is PaletteIntent.Related, "Native editor reopens the persisted Tonal default");
            var body = (Panel)dashboard.FindName("BuilderSlots");
            var marks = Descendants<CheckBox>(body).Where(c => c.Name == "ChangePieceChoice").ToArray();
            Require(marks.Length == composer.ActiveSlots.Count, "Native editor offers explicit pieces-to-change selection");
            var footwear = marks.Single(c => c.Tag is OutfitSlot.Footwear); footwear.IsChecked = true;
            var button = (Button)dashboard.FindName("ShufflePiecesButton"); button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(composer.Selected(OutfitSlot.Base)?.Id == "W901" && composer.Selected(OutfitSlot.Bottoms)?.Id == "W902" && composer.Selected(OutfitSlot.Outerwear) is null && mode!.SelectedValue is PaletteIntent.Related,
                "Changing marked footwear preserves base, unmarked trousers, empty outerwear and Tonal");
            Require(composer.Selected(OutfitSlot.Footwear)?.Id == "W905", "Marked footwear changes to another tonal-compatible garment");
            var proposalPanel = new WardrobeDashboard(store, photos, store.GetById("W901"), 0);
            host.Content = proposalPanel; ((Grid)main.FindName("PhotoOverlay")).Visibility = Visibility.Visible;
            ((TabControl)proposalPanel.FindName("Sections")).SelectedIndex = 4; Pump();
            Descendants<Button>((Panel)proposalPanel.FindName("OutfitCards")).First(b => b.Content as string == "Personalizar por piezas")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(((ComboBox)proposalPanel.FindName("BuilderPaletteBox")).SelectedValue is PaletteIntent.Balanced,
                "Personalizing an explicit Easy proposal preserves Easy instead of replacing it with the saved Tonal default");
            host.Content = null; ((Grid)main.FindName("PhotoOverlay")).Visibility = Visibility.Collapsed; ((Grid)main.FindName("CatalogContent")).IsEnabled = true;
            Require(store.GetPendingSyncOperations().Count == outboxBefore && System.Text.Json.JsonSerializer.Serialize(store.GetAll()) == catalogBefore,
                "Statistics, preferences, tabs and outfit preview never mutate inventory or outbox");
            Console.WriteLine("PASS: Native Today navigation, visual counts, persisted preferences, details tabs, marked changes and logical200% rendering.");
        }
        finally { main.Close(); app.Shutdown(); Directory.SetCurrentDirectory(prior); }
    }

    private static void VerifyDesktopNavigationCoordinatorContract()
    {
        var assembly = typeof(MainWindow).Assembly;
        var sectionType = assembly.GetType("Wardrobe.App.DesktopSection");
        var coordinatorType = assembly.GetType("Wardrobe.App.DesktopNavigationCoordinator");
        Require(sectionType is not null && coordinatorType is not null,
            "Desktop navigation owns a section generation and cancellation token");

        using var coordinator = (IDisposable)Activator.CreateInstance(coordinatorType!)!;
        var navigate = coordinatorType!.GetMethod("Navigate");
        var activeToken = coordinatorType.GetProperty("ActiveToken");
        var isCurrent = coordinatorType.GetMethod("IsCurrent");
        Require(navigate is not null && activeToken is not null && isCurrent is not null,
            "Desktop navigation exposes explicit route ownership operations");

        var today = Enum.Parse(sectionType!, "Today");
        var wardrobe = Enum.Parse(sectionType!, "Wardrobe");
        var outfits = Enum.Parse(sectionType!, "Outfits");
        var first = navigate!.Invoke(coordinator, [today, true])!;
        var firstToken = (CancellationToken)activeToken!.GetValue(coordinator)!;
        var second = navigate.Invoke(coordinator, [wardrobe, null])!;
        var third = navigate.Invoke(coordinator, [outfits, null])!;
        var generation = (long)third.GetType().GetProperty("Generation")!.GetValue(third)!;
        var isManaging = (bool)third.GetType().GetProperty("IsManaging")!.GetValue(third)!;

        Require(firstToken.IsCancellationRequested && (bool)isCurrent!.Invoke(coordinator, [generation])! && isManaging,
            "Late Today work is cancelled after Armario and Outfits navigation while mode survives");
        Require((long)second.GetType().GetProperty("Generation")!.GetValue(second)! < generation,
            "Every desktop destination receives a strictly newer presentation generation");
    }
}
