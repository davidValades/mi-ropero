using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Wardrobe.App;
using Wardrobe.Domain;
using Wardrobe.Persistence;
internal static partial class Program
{
    private static void RunTodayNavigationSandbox(string workspace)
    {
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
        var prior = Directory.GetCurrentDirectory(); Directory.SetCurrentDirectory(root);
        var app = new Wardrobe.App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown }; app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var main = new MainWindow { Left = -10000, Top = -10000 }; main.Show(); Pump();
        try
        {
            Require(((ContentControl)main.FindName("TodayHost")).Visibility == Visibility.Visible, "Today is the native start page, with wardrobe still one click away");
            var outboxBefore = store.GetPendingSyncOperations().Count; var catalogBefore = System.Text.Json.JsonSerializer.Serialize(store.GetAll());
            var search = (TextBox)main.FindName("SearchBox"); search.Text = "Camisa"; Pump();
            var sidebar = (ColumnDefinition)main.FindName("SidebarColumn"); sidebar.Width = new GridLength(310);
            ((Button)main.FindName("TodayButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            var today = (UserControl)((ContentControl)main.FindName("TodayHost")).Content;
            var statistics = Descendants<Button>(today).Single(b => b.Content as string == "Estadísticas"); statistics.Focus(); statistics.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            var host = (ContentControl)main.FindName("PhotoModalContent");
            Require(host.Content?.GetType().Name == "StatisticsView", "Today opens dedicated native visual statistics inside a modal");
            Require(Descendants<TextBlock>((UserControl)host.Content!).Any(t => t.Text == "7 prendas"), "Visual statistics include laundry and exclude deleted clothes");
            var target = Path.Combine(workspace, "artifacts", "desktop-today", "native"); Directory.CreateDirectory(target);
            var statisticsView = (UserControl)host.Content!; statisticsView.LayoutTransform = new ScaleTransform(2, 2); Pump();
            Render(main, Path.Combine(target, "statistics-200.png"));
            ((Button)((UserControl)host.Content!).FindName("CloseStatisticsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(search.Text == "Camisa" && sidebar.Width.Value == 310 && ((ContentControl)main.FindName("TodayHost")).Content == today, "Statistics return preserves Today, sidebar and wardrobe filters");
            Descendants<Button>(today).Single(b => b.Content as string == "Preferencias").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(host.Content?.GetType().Name == "PreferencesView", "Today opens native local style preferences");
            var preferences = (UserControl)host.Content!;
            preferences.LayoutTransform = new ScaleTransform(2, 2); Pump();
            Render(main, Path.Combine(target, "preferences-200.png"));
            ((ComboBox)preferences.FindName("DefaultOccasionBox")).SelectedValue = OutfitOccasion.Smart;
            ((ComboBox)preferences.FindName("DefaultPaletteBox")).SelectedValue = PaletteIntent.Related;
            ((Button)preferences.FindName("SavePreferencesButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(new DesktopPreferencesStore(data).Read() == new DesktopPreferences(OutfitOccasion.Smart, PaletteIntent.Related), "Native preferences persist explicit occasion and tonal mode");
            ((Button)preferences.FindName("ClosePreferencesButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(((ComboBox)today.FindName("TodayOccasion")).SelectedValue is OutfitOccasion.Smart, "Saved preference applies to Today without rewriting clothes");
            today.LayoutTransform = new ScaleTransform(2, 2); Pump(); Render(main, Path.Combine(target, "today-navigation-200.png")); today.LayoutTransform = Transform.Identity;
            ((Button)main.FindName("AllGarmentsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            var list = (ListBox)main.FindName("ItemsList"); list.SelectedItem = list.Items.Cast<ItemRow>().Single(r => r.Item.Id == "W901");
            typeof(MainWindow).GetMethod("ShowSelectedDetail", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(main, null); Pump();
            var info = main.FindName("GarmentInformationTab") as RadioButton; var ensemble = main.FindName("GarmentOutfitTab") as RadioButton;
            Require(info is not null && ensemble is not null, "Native garment details offer Information and Outfit tabs");
            ensemble!.IsChecked = true; Pump();
            Require(((FrameworkElement)main.FindName("GarmentOutfitContent")).Visibility == Visibility.Visible && ((FrameworkElement)main.FindName("GarmentInformationContent")).Visibility == Visibility.Collapsed, "Outfit tab isolates matching proposals");
            info!.IsChecked = true; Pump(); Require(((FrameworkElement)main.FindName("GarmentInformationContent")).Visibility == Visibility.Visible, "Information tab restores facts and photo actions");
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
}
