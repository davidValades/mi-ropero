using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Wardrobe.App;
using Wardrobe.App.Today;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Today;
using Wardrobe.Today;

internal static partial class Program
{
    private static void RunDesktopVisualPolishChecks(string scenario)
    {
        var app = CreateSmokeApplication();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            if (scenario == "scrollbars") CheckPolishedScrollbars(app);
            else if (scenario == "picker") CheckPolishedPicker();
            else if (scenario is "gallery" or "detail" or "today") CheckPolishedCatalog(scenario);
            else throw new ArgumentException("Unknown visual-polish scenario: " + scenario);
        }
        finally
        {
            Require(app.Windows.Count == 0, "VisualPolishDoesNotOpenAnImplicitProductionWindow");
            app.Shutdown();
        }
        Console.WriteLine("PASS: Desktop visual polish " + scenario + ".");
    }

    private static void CheckPolishedScrollbars(Application app)
    {
        Require(app.Resources.Contains(typeof(ScrollBar)), "DesktopScrollbarsUseTheSharedNativeTemplate");
        var scroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new Border { Width = 1800, Height = 2400, Background = Brushes.White }
        };
        var window = new Window { Content = scroll, Width = 420, Height = 360, Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            window.Show(); Pump();
            var bars = Descendants<ScrollBar>(scroll).Where(bar => bar.IsVisible).ToArray();
            var vertical = bars.Single(bar => bar.Orientation == Orientation.Vertical);
            var horizontal = bars.Single(bar => bar.Orientation == Orientation.Horizontal);
            var verticalTrack = (Track)vertical.Template.FindName("PART_Track", vertical);
            var horizontalTrack = (Track)horizontal.Template.FindName("PART_Track", horizontal);
            Require(vertical.ActualWidth <= 14.1 && horizontal.ActualHeight <= 14.1 &&
                verticalTrack.Thumb.ActualHeight >= 28 && horizontalTrack.Thumb.ActualWidth >= 28,
                "SlimScrollbarsKeepAUsableThumbInBothOrientations");
            Require(verticalTrack.DecreaseRepeatButton.Command == ScrollBar.PageUpCommand &&
                verticalTrack.IncreaseRepeatButton.Command == ScrollBar.PageDownCommand &&
                horizontalTrack.DecreaseRepeatButton.Command == ScrollBar.PageLeftCommand &&
                horizontalTrack.IncreaseRepeatButton.Command == ScrollBar.PageRightCommand,
                "SlimScrollbarsRetainNativePageCommands");
            ScrollBar.PageDownCommand.Execute(null, vertical); Pump();
            ScrollBar.PageRightCommand.Execute(null, horizontal); Pump();
            Require(scroll.VerticalOffset > 0 && scroll.HorizontalOffset > 0,
                "SlimScrollbarsRetainNativeTrackAndPageScrolling");
            var previous = scroll.VerticalOffset;
            scroll.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120) { RoutedEvent = UIElement.MouseWheelEvent }); Pump();
            Require(scroll.VerticalOffset > previous, "SlimScrollbarsPreserveMouseWheelScrolling");
            var beforeVerticalDrag = scroll.VerticalOffset; var beforeHorizontalDrag = scroll.HorizontalOffset;
            verticalTrack.Thumb.RaiseEvent(new DragDeltaEventArgs(0, 12) { RoutedEvent = Thumb.DragDeltaEvent }); Pump();
            horizontalTrack.Thumb.RaiseEvent(new DragDeltaEventArgs(12, 0) { RoutedEvent = Thumb.DragDeltaEvent }); Pump();
            Require(scroll.VerticalOffset > beforeVerticalDrag && scroll.HorizontalOffset > beforeHorizontalDrag,
                "SlimScrollbarsRetainNativeThumbDraggingInBothOrientations");
            ((Border)scroll.Content).Height = 1000000; ((Border)scroll.Content).Width = 1000000; Pump();
            Require(verticalTrack.Thumb.ActualHeight >= 28 && horizontalTrack.Thumb.ActualWidth >= 28,
                "SlimScrollbarsKeepAUsableThumbForVeryLongContent");
        }
        finally { window.Close(); }
    }

    private static void CheckPolishedPicker()
    {
        var candidates = new[]
        {
            new OutfitCandidate(TodayItem("EASY", "Pantalón", ColorFamily.Beige), 90, OutfitHarmony.Balanced, "Neutro"),
            new OutfitCandidate(TodayItem("TONAL", "Pantalón", ColorFamily.Navy), 85, OutfitHarmony.Monochromatic, "Tonal"),
            new OutfitCandidate(TodayItem("ACCENT", "Pantalón", ColorFamily.Green), 80, OutfitHarmony.Accent, "Contraste")
        };
        var picker = new GarmentPicker(candidates, null, "pantalón", _ => new Border { Height = 140, Background = Brushes.White },
            harmonyContext: "camisa azul", manualCandidates: candidates.Select(candidate => candidate.Item).ToArray());
        var window = new Window { Content = picker, Width = 640, Height = 740, Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            window.Show(); Pump();
            var groups = PolishElement<StackPanel>(picker, "PickerStrategyGroups");
            var visible = groups.Children.OfType<Expander>().Where(group => group.Visibility == Visibility.Visible).ToArray();
            Require(visible.Length == 1 && Equals(visible[0].Tag, PaletteIntent.Balanced) &&
                !Descendants<ToggleButton>(visible[0]).Any(), "PickerShowsOnlyTheChosenStrategyWithoutDuplicateHeaders");
            var filters = PolishElement<WrapPanel>(picker, "PickerStrategyFilters");
            filters.Children.OfType<RadioButton>().Single(button => Equals(button.Content, "Tonal")).IsChecked = true; Pump();
            visible = groups.Children.OfType<Expander>().Where(group => group.Visibility == Visibility.Visible).ToArray();
            var choices = visible.SelectMany(Descendants<Button>).Where(button => Equals(button.Content, "Elegir")).ToArray();
            Require(visible.Length == 1 && Equals(visible[0].Tag, PaletteIntent.Related) && choices.Length == 1 && Equals(choices[0].Tag, "TONAL"),
                "PickerStrategyChoiceShowsOnlyMatchingCandidates");
            string? chosen = null; picker.ChooseRequested += (_, id) => chosen = id;
            choices[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(chosen == "TONAL", "PolishedPickerChoosesTheActualVisibleGarment");
            filters.Children.OfType<RadioButton>().Single(button => Equals(button.Content, "Todas")).IsChecked = true; Pump();
            Require(groups.Children.OfType<Expander>().Count(group => group.Visibility == Visibility.Visible && group.IsExpanded) == 3,
                "PolishedPickerRetainsAllStrategyComparison");
            PolishElement<RadioButton>(picker, "ManualCatalogButton").IsChecked = true; Pump();
            var tiles = PolishElement<WrapPanel>(picker, "GarmentTiles");
            Require(tiles.Children.OfType<Border>().Count() == 3 && tiles.Children.OfType<Border>().All(tile => tile.Width <= 168),
                "PolishedPickerUsesCompactCardsAndRetainsTheManualCatalog");
            PolishElement<TextBox>(picker, "SearchBox").Text = "not-present"; Pump();
            Require(tiles.Children.Count == 0 && PolishElement<TextBlock>(picker, "ResultsText").Text.StartsWith("0 prendas", StringComparison.Ordinal),
                "PolishedPickerKeepsEmptySearchResultsHonest");
        }
        finally { window.Close(); }
    }

    private static void CheckPolishedCatalog(string scenario)
    {
        var root = Directory.CreateTempSubdirectory("wardrobe-visual-polish-").FullName;
        var data = Directory.CreateDirectory(Path.Combine(root, "data")).FullName;
        var photos = Directory.CreateDirectory(Path.Combine(data, "photos")).FullName;
        var secure = Directory.CreateDirectory(Path.Combine(root, "secure")).FullName;
        var clock = new TodaySmokeClock();
        var store = new WardrobeStore(Path.Combine(data, "wardrobe.db"), clock); store.Initialize();
        foreach (var seed in WardrobeSeedData.Items) { store.Save(ClothingItem.Create(seed.Id, seed.Category)); store.Trash(seed.Id); }
        var shirts = new[] { "POLISH-TOP", "POLISH-OTHER" };
        foreach (var (id, category, color) in new[] { (shirts[0], "Camisa", ColorFamily.White), (shirts[1], "Camiseta", ColorFamily.Navy),
            ("POLISH-BOTTOM", "Chino", ColorFamily.Beige), ("POLISH-SHOES", "Zapatos", ColorFamily.White) })
        {
            Directory.CreateDirectory(Path.Combine(photos, id));
            using var image = new SixLabors.ImageSharp.Image<Rgba32>(320, 400, new Rgba32(225, 220, 210));
            var item = TodayItem(id, category, color); item.Size = "L"; item.Materials = "Algodón"; item.Brand = "Marca de prueba";
            foreach (var (filename, role) in id == shirts[0] ? new[] { ("front.webp", PhotoRole.Front), ("back.webp", PhotoRole.Back), ("label.webp", PhotoRole.Label) } : new[] { ("front.webp", PhotoRole.Front) })
            {
                image.SaveAsWebp(Path.Combine(photos, id, filename)); item.AddPhoto(new(id + "/" + filename, role, filename, filename));
            }
            store.Save(item);
        }
        var identity = new TodaySmokeIdentity();
        using var cache = new FileTodayWeatherStore(data);
        var weather = new TodayWeatherCoordinator(identity, cache, new TodaySmokeClient(), new TodaySmokeEnvironment { Online = false }, clock);
        TodayView Factory(WardrobeStore s, string p, TimeProvider c) => new(new(new(s, () => identity.Id), weather, c), weather,
            new(new FakeDesktopLocation(), c), s, p, c);
        var before = System.Text.Json.JsonSerializer.Serialize(store.GetAll());
        var pending = store.GetPendingSyncOperations().Count;
        var main = new MainWindow(data, secure, clock, Factory) { Width = 1440, Height = 900, MinWidth = 1440, MinHeight = 900,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            main.Show(); Pump();
            if (scenario == "today")
            {
                Click(main, "TodayButton"); Pump();
                var today = PolishElement<ContentControl>(main, "TodayHost").Content as TodayView;
                Require(today is not null, "PolishTodayFixtureOpensTheActualTodayView");
                Require(PolishElement<TextBlock>(today!, "WeatherSummary").FontSize <= 18 &&
                    PolishElement<UniformGrid>(today!, "QuickActions").ActualHeight <= 62,
                    "TodayUsesCompactWeatherAndQuickActions");
                var choices = PolishElement<WrapPanel>(today!, "TodayOccasionChoices");
                Require(choices.Children.OfType<RadioButton>().Count() == 3 &&
                    PolishElement<ComboBox>(today!, "TodayOccasion").Visibility == Visibility.Collapsed,
                    "TodayUsesConsistentOccasionChoices");
                today!.ApplyPreferences(new DesktopPreferencesStore(data).Read() with { Occasion = OutfitOccasion.Smart }); Pump();
                Require(choices.Children.OfType<RadioButton>().Single(choice => Equals(choice.Tag, OutfitOccasion.Smart)).IsChecked == true,
                    "TodayOccasionChoicesFollowExistingPreferenceChanges");
                PolishElement<RadioButton>(today, "TodaySportChoice").IsChecked = true; Pump();
                Require(Equals(PolishElement<ComboBox>(today, "TodayOccasion").SelectedValue, OutfitOccasion.Sport),
                    "TodayOccasionChangesWithoutDependingOnPointerClicks");
                Require(Descendants<TextBlock>(PolishElement<UniformGrid>(today, "QuickActions")).Count() == 3,
                    "TodayQuickActionsUseOneLabelEach");
                var offlineCity = weather.ChooseCityAsync(new("madrid", "Madrid", null, "España", new(40.4, -3.7)), default);
                WaitDetail(() => offlineCity.IsCompleted); offlineCity.GetAwaiter().GetResult(); Pump();
                Require(PolishElement<TextBlock>(today, "WeatherTitle").Text.Contains("Madrid", StringComparison.Ordinal) &&
                    PolishElement<TextBlock>(today, "WeatherSummary").Text != "Elige tu zona" &&
                    PolishElement<TextBlock>(today, "WeatherStatus").Text.Contains("sin conexión", StringComparison.OrdinalIgnoreCase),
                    "TodayPreservesAnOfflineLocationAndExplainsMissingWeather");
            }
            else
            {
                Click(main, "SideNavArmarioButton"); Pump();
                var list = PolishElement<ListBox>(main, "ItemsList");
                WaitDetail(() => list.Items.Cast<ItemRow>().Any(row => row.Item.Id == shirts[0]));
                var row = list.Items.Cast<ItemRow>().Single(item => item.Item.Id == shirts[0]); list.SelectedItem = row; Pump();
                if (scenario == "gallery")
                {
                    var small = PolishElement<RadioButton>(main, "GalleryDensitySmallButton");
                    small.IsChecked = true; Pump();
                    Require(Equals(PolishElement<ComboBox>(main, "GalleryDensityBox").SelectedValue, GalleryDensity.Small) &&
                        Descendants<VirtualizingGalleryPanel>(list).Single().Density == GalleryDensity.Small && ReferenceEquals(list.SelectedItem, row),
                        "GalleryDensityUsesSegmentedChoices");
                    PolishElement<ComboBox>(main, "GalleryDensityBox").SelectedValue = GalleryDensity.Large; Pump();
                    Require(PolishElement<RadioButton>(main, "GalleryDensityLargeButton").IsChecked == true,
                        "GalleryDensityChoicesFollowSettingsChanges");
                    Require(PolishElement<ComboBox>(main, "GalleryDensityBox").Visibility == Visibility.Collapsed,
                        "GalleryHidesTheLegacyDensityDropdown");
                    var other = list.Items.Cast<ItemRow>().Single(item => item.Item.Id == shirts[1]);
                    var container = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(other);
                    var star = Descendants<Button>(container).Single(button => Equals(button.Tag, shirts[1]));
                    Require(star.Opacity == 0 && star.IsTabStop, "GalleryQuietStarsRetainKeyboardAccess");
                    other.IsFavorite = true; Pump();
                    Require(star.Opacity == 1, "GalleryAlwaysShowsAnExistingFavoriteStar");
                    other.IsFavorite = false; list.SelectedItem = other; Pump();
                    Require(star.Opacity == 1, "GallerySelectionExposesTheFavoriteAction");
                }
                else
                {
                    list.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(main), 0, Key.Enter)
                        { RoutedEvent = Keyboard.PreviewKeyDownEvent }); Pump();
                    PolishElement<RadioButton>(main, "GarmentActivityTab").IsChecked = true; Pump();
                    Require(PolishElement<StackPanel>(main, "GarmentActivityContent").IsVisible,
                        "GarmentActivityTabIsNotHiddenByTheOutfitTab");
                    PolishElement<RadioButton>(main, "GarmentInformationTab").IsChecked = true; Pump();
                    var hero = PolishElement<Button>(main, "HeroPhotoButton");
                    Require(hero.ActualWidth >= 240 && hero.ActualHeight >= 300, "GarmentDetailsGiveTheStudioPhotoMoreSpace");
                    WaitDetail(() => PolishElement<ItemsControl>(main, "PhotoGallery").Items.Count == 3);
                    var strip = PolishElement<ScrollViewer>(main, "DetailPhotoStrip");
                    Require(strip.HorizontalScrollBarVisibility == ScrollBarVisibility.Auto && strip.VerticalScrollBarVisibility == ScrollBarVisibility.Disabled &&
                        Descendants<StackPanel>(PolishElement<ItemsControl>(main, "PhotoGallery")).Any(panel => panel.IsItemsHost && panel.Orientation == Orientation.Horizontal),
                        "GarmentDetailsKeepThumbnailsInASingleHorizontalStrip");
                    Require(PolishElement<FrameworkElement>(main, "DetailFactsGrid").IsVisible &&
                        PolishElement<TextBlock>(main, "DetailSizeValue").Text == "L" &&
                        PolishElement<TextBlock>(main, "DetailMaterialValue").Text == "Algodón" &&
                        PolishElement<Button>(main, "CreateOutfitFromDetailButton").IsVisible &&
                        PolishElement<Button>(main, "WearTodayButton").IsVisible,
                        "GarmentDetailsUseLargeHeroHorizontalThumbnailsAndAccessibleActions");
                    var more = PolishElement<Expander>(main, "DetailMoreInfo"); more.IsExpanded = true; Pump();
                    Require(PolishElement<TextBlock>(main, "ItemFacts").Text.Contains("Algodón", StringComparison.Ordinal) &&
                        PolishElement<Button>(main, "EditItemButton").IsVisible, "PolishedDetailsRetainCompleteFactsAndContextualEditing");
                    main.MinWidth = 1024; main.MinHeight = 700;
                    main.Width = 1040; WaitDetail(() => Math.Abs(main.ActualWidth - 1040) < 1); Pump();
                    Require(PolishElement<Border>(main, "DetailPanel").ActualWidth <= main.ActualWidth - 210 &&
                        PolishElement<ScrollViewer>(main, "DetailsScroll").ScrollableWidth == 0,
                        "PolishedDetailsFitASmallerDesktopWithoutHorizontalOverflow");
                    var sidebar = (ColumnDefinition)main.FindName("SidebarColumn");
                    foreach (var sidebarWidth in new[] { 600d, 720d })
                    {
                        main.Width = 1024; WaitDetail(() => Math.Abs(main.ActualWidth - 1024) < 1);
                        sidebar.Width = new GridLength(sidebarWidth); main.UpdateLayout(); Pump();
                        var viewport = PolishElement<ScrollViewer>(main, "DetailsScroll");
                        foreach (var name in new[] { "GarmentInformationTab", "GarmentOutfitTab", "GarmentActivityTab", "CreateOutfitFromDetailButton", "WearTodayButton", "EditItemButton" })
                        {
                            var action = PolishElement<FrameworkElement>(main, name); action.BringIntoView(); Pump();
                            var bounds = action.TransformToAncestor(viewport).TransformBounds(new Rect(action.RenderSize));
                            Require(action.IsVisible && action.ActualWidth >= 75 && bounds.Left >= -1 && bounds.Right <= viewport.ActualWidth + 1,
                                "GarmentDetailActionsRemainAccessibleWithWideSidebar_" + sidebarWidth + "_" + name);
                        }
                    }
                }
            }
            Require(store.GetPendingSyncOperations().Count == pending && System.Text.Json.JsonSerializer.Serialize(store.GetAll()) == before,
                "VisualPolishNavigationDoesNotChangeGarmentsOrOutbox");
        }
        finally { main.Close(); }
    }

    private static T PolishElement<T>(FrameworkElement root, string name) where T : FrameworkElement
    {
        Require(root.FindName(name) is T, "VisualPolishHasControl_" + name);
        return (T)root.FindName(name);
    }
}
