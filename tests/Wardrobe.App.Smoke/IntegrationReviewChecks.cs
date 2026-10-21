using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Wardrobe.App;
using Wardrobe.App.Today;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Today;
using Wardrobe.Today;

internal static partial class Program
{
    private static void RunIntegrationReviewChecks(string scenario)
    {
        var root = Directory.CreateTempSubdirectory("wardrobe-integration-review-").FullName;
        var data = Path.Combine(root, "data"); Directory.CreateDirectory(Path.Combine(data, "photos"));
        var secure = Directory.CreateDirectory(Path.Combine(root, "secure")).FullName;
        var clock = new TodaySmokeClock();
        var store = new WardrobeStore(Path.Combine(data, "wardrobe.db"), clock); store.Initialize();
        foreach (var seed in WardrobeSeedData.Items) { store.Save(ClothingItem.Create(seed.Id, seed.Category)); store.Trash(seed.Id); }
        store.Save(TodayItem("W901", "Camisa", ColorFamily.White));
        store.SetItemFavorite("W901", true);
        store.RecordWear("W901", DateOnly.FromDateTime(clock.GetLocalNow().DateTime));
        var identity = new TodaySmokeIdentity();
        using var cache = new FileTodayWeatherStore(data);
        var weather = new TodayWeatherCoordinator(identity, cache, new TodaySmokeClient(), new TodaySmokeEnvironment { Online = false }, clock);
        TodayView Factory(WardrobeStore s, string p, TimeProvider c) => new(new(new(s, () => identity.Id), weather, c), weather,
            new(new FakeDesktopLocation(), c), s, p, c);
        var app = new Wardrobe.App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown }; app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var main = new MainWindow(data, secure, clock, Factory) { Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            main.Show(); Pump();
            var pending = store.GetPendingSyncOperations().Count;
            Click(main, "SettingsNavigationButton");
            if (scenario == "favorites")
            {
                Click(main, "SidebarToggleButton");
                Require(((Button)main.FindName("CompactFavoritesButton")).IsVisible, "CollapsedSidebarOffersFavoritesFromSettings");
                Click(main, "CompactFavoritesButton");
                Require(!((FrameworkElement)main.FindName("StartupSettings")).IsVisible && ((FrameworkElement)main.FindName("GalleryPage")).IsVisible &&
                    ((ListBox)main.FindName("ItemsList")).Items.Cast<ItemRow>().Select(row => row.Item.Id).SequenceEqual(["W901"]),
                    "FavoritesFromSettingsShowsTheRequestedFavoriteGallery");
            }
            else if (scenario == "calendar")
            {
                ((TabControl)main.FindName("SettingsSections")).SelectedIndex = 3; Pump();
                Click(main, "MaintenanceButton");
                var dashboard = (WardrobeDashboard)((ContentControl)main.FindName("PhotoModalContent")).Content;
                ((TabControl)dashboard.FindName("Sections")).SelectedIndex = 1; Pump();
                Descendants<Button>(dashboard).Single(b => b.Content as string == "Calendario").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                var calendar = (WearCalendarView)((ContentControl)main.FindName("PhotoModalContent")).Content;
                Descendants<Button>((Panel)calendar.FindName("DayLooks")).Single(b => b.Tag as string == "W901").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                Require(!((FrameworkElement)main.FindName("StartupSettings")).IsVisible && !((FrameworkElement)main.FindName("PhotoOverlay")).IsVisible &&
                    ((FrameworkElement)main.FindName("DetailPanel")).IsVisible && ((ItemRow)((ListBox)main.FindName("ItemsList")).SelectedItem).Item.Id == "W901",
                    "CalendarGarmentFromSettingsShowsTheActualGarmentDetail");
            }
            else if (scenario == "statistics-reuse")
            {
                Click(main, "SideNavStatisticsButton");
                var first = (StatisticsView)((ContentControl)main.FindName("PhotoModalContent")).Content;
                var expander = Descendants<Expander>(first).Single(e => e.Header as string == "Por tipo de prenda");
                expander.IsExpanded = true; Pump();
                var scroll = Descendants<ScrollViewer>(first).First(); scroll.ScrollToVerticalOffset(160); Pump();
                var offset = scroll.VerticalOffset;
                Require(offset > 0, "StatisticsReuseFixtureHasAnActualScrollPosition");
                ((Button)first.FindName("CloseStatisticsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                Click(main, "SideNavStatisticsButton");
                var second = (StatisticsView)((ContentControl)main.FindName("PhotoModalContent")).Content;
                Require(ReferenceEquals(first, second) && expander.IsExpanded && Math.Abs(scroll.VerticalOffset - offset) < 1,
                    "StatisticsReopeningKeepsTheValidatedViewDisclosureAndScroll");
                ((Button)second.FindName("CloseStatisticsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            }
            else if (scenario == "statistics-freshness")
            {
                store.Save(TodayItem("W902", "Zapatos", ColorFamily.White));
                Click(main, "SideNavStatisticsButton");
                var first = (StatisticsView)((ContentControl)main.FindName("PhotoModalContent")).Content;
                ((Button)first.FindName("CloseStatisticsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                var item = store.GetById("W901")!; item.Price = 20; store.Save(item);
                pending = store.GetPendingSyncOperations().Count;
                Click(main, "SideNavStatisticsButton");
                var repriced = (StatisticsView)((ContentControl)main.FindName("PhotoModalContent")).Content;
                Require(!ReferenceEquals(first, repriced) && ((TextBlock)repriced.FindName("MetricValue")).Text == "20 €",
                    "StatisticsReopeningRefreshesChangedGarmentMetadata");
                ((Button)repriced.FindName("CloseStatisticsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                var catalogBeforeWear = System.Text.Json.JsonSerializer.Serialize(store.GetAll());
                Require(store.RecordWear("W902", DateOnly.FromDateTime(clock.GetLocalNow().DateTime)), "StatisticsFixtureAddsADistinctHistoricalWear");
                Require(System.Text.Json.JsonSerializer.Serialize(store.GetAll()) == catalogBeforeWear,
                    "StatisticsHistoryFixtureChangesOnlyWearHistoryNotGarmentMetadata");
                pending = store.GetPendingSyncOperations().Count;
                Click(main, "SideNavStatisticsButton");
                var worn = (StatisticsView)((ContentControl)main.FindName("PhotoModalContent")).Content;
                Require(!ReferenceEquals(repriced, worn) && ((TextBlock)worn.FindName("MetricWears")).Text == "2",
                    "StatisticsReopeningRefreshesChangedWearHistory");
                ((Button)worn.FindName("CloseStatisticsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            }
            else if (scenario == "statistics")
            {
                Click(main, "SideNavStatisticsButton");
                var view = (StatisticsView)((ContentControl)main.FindName("PhotoModalContent")).Content;
                foreach (var caption in new[] { "Por tipo de prenda", "Tu paleta de color", "Marcas" })
                {
                    var expander = Descendants<Expander>(view).Single(e => e.Header as string == caption);
                    expander.BringIntoView(); Pump();
                    var toggle = (ToggleButton)expander.Template.FindName("HeaderToggle", expander);
                    Require(Descendants<TextBlock>(toggle).Any(text => text.IsVisible && text.Text == caption), "StatisticsDisclosureDisplaysItsCaption:" + caption);
                }
                ((Button)view.FindName("CloseStatisticsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            }
            else throw new ArgumentException("Unknown integration review scenario.", nameof(scenario));
            Require(store.GetPendingSyncOperations().Count == pending, "ReviewedNavigationDoesNotQueueAnInventoryChange");
        }
        finally { main.Close(); Pump(); app.Shutdown(); }
        Console.WriteLine("PASS: Integration review " + scenario);
    }
}
