using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Wardrobe.App;
using Wardrobe.App.Today;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Today;
using Wardrobe.Today;
using Wardrobe.Today.Models;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Wardrobe.Persistence.Photos;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

internal static partial class Program
{
    private static void RunTodaySandbox(string outputRoot)
    {
        var root = Directory.CreateTempSubdirectory("wardrobe-today-check-").FullName;
        var photos = Path.Combine(root, "photos"); Directory.CreateDirectory(photos);
        var store = new WardrobeStore(Path.Combine(root, "wardrobe.db")); store.Initialize();
        foreach (var item in new[] { TodayItem("T1", "Camisa", ColorFamily.Navy), TodayItem("T2", "Camisa", ColorFamily.Blue),
            TodayItem("T3", "Camisa", ColorFamily.White), TodayItem("B", "Chino", ColorFamily.Beige), TodayItem("F", "Zapatos", ColorFamily.White) }) store.Save(item);
        store.SaveOutfit("Primero", ["T1", "B", "F"]); store.SaveOutfit("Segundo", ["T2", "B", "F"]); store.SaveOutfit("Tercero", ["T3", "B", "F"]);
        Directory.CreateDirectory(Path.Combine(photos, "T1"));
        using (var image = new Image<Rgba32>(40, 50, new Rgba32(230, 30, 30))) image.SaveAsWebp(Path.Combine(photos, "T1", "front.webp"));
        var photographed = store.GetById("T1")!; photographed.AddPhoto(new("T1/front.webp", PhotoRole.Front, "front.webp", "front.webp")); store.Save(photographed);
        new PrimaryPhotoPreferencesStore(root).Save(photographed.Id, new("T1/front.webp", PhotoVariant.Original));
        var identity = new TodaySmokeIdentity(); var client = new TodaySmokeClient(); var environment = new TodaySmokeEnvironment();
        var clock = new TodaySmokeClock(); using var cache = new FileTodayWeatherStore(root);
        var weather = new TodayWeatherCoordinator(identity, cache, client, environment, clock);
        var callerThread = Environment.CurrentManagedThreadId;
        var readThreads = new System.Collections.Concurrent.ConcurrentBag<int>();
        using var workerStarted = new ManualResetEventSlim(); using var workerRelease = new ManualResetEventSlim();
        var pauseWorker = false;
        var catalog = new DesktopTodayCatalog(store, () =>
        {
            readThreads.Add(Environment.CurrentManagedThreadId);
            if (pauseWorker && Environment.CurrentManagedThreadId != callerThread) { workerStarted.Set(); workerRelease.Wait(TimeSpan.FromSeconds(10)); }
            return identity.Id;
        });
        var app = new Wardrobe.App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown }; app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        using var controller = new DesktopTodayController(catalog, weather, clock);
        var pendingBefore = store.GetPendingSyncOperations().Count; var outfitsBefore = store.GetOutfits().Count;
        AwaitToday(weather.ChooseCityAsync(new("madrid", "Madrid", null, "España", new(40.4, -3.7)), default));
        AwaitToday(controller.RefreshAsync(OutfitOccasion.Smart, default));
        Require(weather.Display.Forecast?.TemperatureC == 21 && weather.Display.Climate.Band == ThermalBand.Mild && controller.Proposals.Count == 3,
            "ManualCityShowsWeatherAndThreeExactIdeas: fixture temperature and three complete saved ideas");
        var expected = new[] { "B,F,T1", "B,F,T2", "B,F,T3" };
        // Saved outfit IDs are random; tie-breaking by those IDs does not promise creation order.
        Require(controller.Proposals.Select(p => string.Join(',', p.ItemIds)).Order(StringComparer.Ordinal).SequenceEqual(expected),
            "TodayPreservesExactSelectionsRegardlessOfSavedIdOrder");
        var picturedIdeas = controller.Proposals;
        weather.Leave(); AwaitToday(weather.EnterAsync(default));
        AwaitToday(controller.ResumeAsync(OutfitOccasion.Smart, default));
        Require(ReferenceEquals(picturedIdeas, controller.Proposals), "TodayResumeReusesValidatedIdeasWithoutRecomposition");
        var changed = store.GetById("T3")!; changed.Model = "Updated while hidden"; store.Save(changed);
        AwaitToday(controller.ResumeAsync(OutfitOccasion.Smart, default));
        Require(!ReferenceEquals(picturedIdeas, controller.Proposals) && controller.Proposals.Count == 3,
            "TodayResumeRebuildsAfterHiddenCatalogEdit");
        var refreshedIdeas = controller.Proposals;
        AwaitToday(controller.ResumeAsync(OutfitOccasion.Daily, default));
        Require(!ReferenceEquals(refreshedIdeas, controller.Proposals), "TodayResumeInvalidatesChangedOccasion");
        AwaitToday(controller.RefreshAsync(OutfitOccasion.Smart, default));
        // The catalog edit above is a fixture setup step, not a write caused by navigation.
        pendingBefore = store.GetPendingSyncOperations().Count;
        var viewType = typeof(MainWindow).Assembly.GetType("Wardrobe.App.TodayView");
        Require(viewType is not null, "Native Today route provides a visual view");
        var nativeEnvironment = new DesktopWeatherEnvironment(new FakeDesktopLocation(), clock);
        using var viewController = new DesktopTodayController(catalog, weather, clock); AwaitToday(viewController.RefreshAsync(OutfitOccasion.Smart, default));
        var view = (UserControl)Activator.CreateInstance(viewType!, viewController, weather, nativeEnvironment, store, photos, clock)!;
        var window = new Window { Content = view, Width = 760, Height = 600, Left = -10000, Top = -10000 }; window.Show(); Pump();
        window.Width = 1180; Pump();
        var ideaCards = (Panel)view.FindName("IdeaCards");
        var firstIdea = (FrameworkElement)ideaCards.Children[0]; var nextIdea = (FrameworkElement)ideaCards.Children[1];
        var firstPosition = firstIdea.TranslatePoint(new(0, 0), ideaCards); var nextPosition = nextIdea.TranslatePoint(new(0, 0), ideaCards);
        Require(nextPosition.X > firstPosition.X + firstIdea.ActualWidth && Math.Abs(nextPosition.Y - firstPosition.Y) < 1,
            "TodayIdeasShareAVisualRowAtDesktopWidth");
        window.Width = 760; Pump();
        var zoneOptions = Descendants<Expander>(view).Single(e => e.Header as string == "Cambiar zona");
        zoneOptions.IsExpanded = true; Pump();
        Require(Descendants<TextBlock>(view).Any(t => t.Text.Contains("solo al abrir Hoy") && t.Text.Contains("no hay seguimiento en segundo plano")), "Native location consent discloses reuse before activation without background tracking");
        zoneOptions.IsExpanded = false; Pump();
        var photo = Descendants<System.Windows.Controls.Image>(view).FirstOrDefault(i => i.Tag is ItemRow r && r.Item.Id == "T1");
        photo?.BringIntoView(); Pump();
        var photoDeadline = System.Diagnostics.Stopwatch.StartNew();
        while (photo?.Source is null && photoDeadline.Elapsed < TimeSpan.FromSeconds(5)) { Pump(); Thread.Sleep(10); }
        Require(photo?.Source is BitmapSource bitmap && IsPrimaryRed(bitmap), "PhotoChoiceUsedOnTodayCards");
        var target = Path.Combine(outputRoot, "artifacts", "desktop-today", "native"); Directory.CreateDirectory(target);
        Render(window, Path.Combine(target, "today-small.png"));
        ((ScrollViewer)view.Content).ScrollToVerticalOffset(500); Pump(); Render(window, Path.Combine(target, "today-ideas.png"));
        window.Width = 1000; window.Height = 760; view.LayoutTransform = new System.Windows.Media.ScaleTransform(2, 2);
        Pump(); ((ScrollViewer)view.Content).ScrollToEnd(); Pump(); Render(window, Path.Combine(target, "today-200.png"));
        clock.Now = clock.Now.AddDays(1); cache.Revalidate(); Pump();
        Require(((TextBlock)view.FindName("TodayDate")).Text.Contains("8") && weather.Display.Climate.Band == ThermalBand.None, "Foreground cache revalidation updates the native date without HTTP or GPS");
        clock.Now = DateTimeOffset.Parse("2026-10-07T10:00:00Z"); cache.Revalidate(); Pump();
        client.Pending = new TaskCompletionSource<ForecastSnapshot>();
        zoneOptions.IsExpanded = true; Pump();
        Descendants<Button>(view).Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Actualizar").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var changedCatalog = viewType!.GetMethod("CatalogChangedAsync"); Require(changedCatalog is not null, "Native catalog refresh cancels pending weather without starting another query");
        AwaitToday((Task)changedCatalog!.Invoke(view, null)!);
        Require(!weather.Display.IsBusy, "Catalog cancellation works during the actual native weather button action");
        client.Pending.SetResult(new(new(new(40.4, -3.7), "Madrid · España"), new(2026, 10, 7), "Europe/Madrid", clock.Now, 26, 26, 18, 26, 1, 5, 0)); Pump();
        Require(weather.Display.Forecast?.TemperatureC == 21, "A late forecast cannot replace weather after the catalog boundary"); client.Pending = null;
        window.Close(); ((IDisposable)view).Dispose();
        var proposal = controller.TryOpenProposal(controller.Proposals.Single(p => p.ItemIds.SequenceEqual(new[] { "B", "F", "T1" })).Key)!;
        var dashboard = new WardrobeDashboard(store, photos, null, 0);
        var load = typeof(WardrobeDashboard).GetMethod("OpenTodayProposal", BindingFlags.Instance | BindingFlags.Public);
        Require(load is not null, "Today can open an exact proposal as a native draft");
        load!.Invoke(dashboard, [proposal]);
        var composer = (OutfitComposer)typeof(WardrobeDashboard).GetField("_composer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(dashboard)!;
        Require(string.Join(',', composer.Build().Items.Select(i => i.Id).Order()) == "B,F,T1", "Native editor has exactly the proposed IDs, not generated replacements");
        Require(store.GetPendingSyncOperations().Count == pendingBefore && store.GetOutfits().Count == outfitsBefore && store.GetWearStats(store.GetById("T1")!).Count == 0,
            "Opening Today ideas saves no favorites, wear or outbox operations");
        var outfitGallery = new WardrobeDashboard(store, photos, null, 1);
        var outfitWindow = new Window { Content = outfitGallery, Width = 1180, Height = 760, Left = -10000, Top = -10000 }; outfitWindow.Show(); Pump();
        var outfitsPanel = (Panel)outfitGallery.FindName("FavoriteCards");
        var savedCards = outfitsPanel.Children.OfType<Border>().ToArray();
        Require(savedCards.Length == 3 && savedCards[1].TranslatePoint(new(0, 0), outfitsPanel).X > savedCards[0].ActualWidth &&
            Math.Abs(savedCards[1].TranslatePoint(new(0, 0), outfitsPanel).Y - savedCards[0].TranslatePoint(new(0, 0), outfitsPanel).Y) < 1,
            "SavedOutfitsFormAGridInsteadOfFullWidthRows");
        var wearButton = Descendants<Button>(savedCards[0]).Single(b => b.Content as string is "Me he puesto este conjunto hoy" or "Ponérmelo hoy");
        Require(wearButton.TranslatePoint(new(0, wearButton.ActualHeight), outfitWindow).Y < outfitWindow.ActualHeight - 24,
            "SavedOutfitWearActionFitsInTheFirstDesktopViewport");
        var outfitSearch = outfitGallery.FindName("OutfitSearchBox") as TextBox;
        Require(outfitSearch is not null, "SavedOutfitsOfferSearch"); outfitSearch!.Text = "Segundo"; Pump();
        Require(savedCards.Count(c => c.IsVisible) == 1 && Descendants<TextBlock>(savedCards.Single(c => c.IsVisible)).Any(t => t.Text == "Segundo"),
            "OutfitSearchFiltersTheVisibleCardsWithoutChangingSavedData");
        outfitSearch.Clear(); Pump(); Require(savedCards.All(c => c.IsVisible), "OutfitSearchRestoresAllCards");
        Render(outfitWindow, Path.Combine(target, "outfits-gallery.png")); outfitWindow.Close();
        environment.Online = false; AwaitToday(weather.RefreshAsync(default)); AwaitToday(controller.RefreshAsync(OutfitOccasion.Smart, default));
        Require(controller.Proposals.Count == 3, "OfflineStillCreatesOutfits");
        Require(readThreads.Any(thread => thread != callerThread), "Today catalogue reads and fingerprinting run outside the UI caller");
        var previousKey = controller.Proposals[0].Key; clock.Now = clock.Now.AddDays(1);
        Require(controller.TryOpenProposal(previousKey) is null, "Midnight invalidates a pictured climate proposal even without a catalog edit");
        AwaitToday(controller.RefreshAsync(OutfitOccasion.Smart, default));
        Require(controller.Proposals.All(p => !p.WeatherAdjusted), "Yesterday forecast never guides a newly refreshed native idea");
        clock.Now = DateTimeOffset.Parse("2026-10-07T10:00:00Z"); AwaitToday(controller.RefreshAsync(OutfitOccasion.Smart, default));
        var snapshot = catalog.Read(); snapshot.Garments.Single(i => i.Id == "T1").Model = "Mutable snapshot";
        Require(store.GetById("T1")!.Model is null, "Today snapshots do not mutate catalog objects");
        var oldKey = controller.Proposals[0].Key; var edited = store.GetById("T1")!; edited.Model = "Local edit"; store.Save(edited);
        Require(controller.TryOpenProposal(oldKey) is null, "LocalEditInvalidatesOldIdeaWithoutVersionAdvance");
        AwaitToday(controller.RefreshAsync(OutfitOccasion.Smart, default));
        Require(controller.Gaps!.Ideas.Count > 0, "Fixture produces witnessed missing-color ideas");
        var idea = controller.Gaps.Ideas[0]; var example = controller.TryOpenGapExample(idea.Key, 0)!;
        Require(example.ItemIds.All(id => store.GetById(id)?.Availability == Availability.Available) && controller.TryOpenGapExample(idea.Key, -1) is null && controller.TryOpenGapExample(idea.Key, 999) is null,
            "GapExampleOpensOnlyCurrentItems and validates captured bounds");
        pauseWorker = true; var switched = controller.RefreshAsync(OutfitOccasion.Smart, default);
        Require(workerStarted.Wait(TimeSpan.FromSeconds(5)), "Profile switch barrier reached before the worker captures its catalogue identity");
        var originalProfile = identity.Id; identity.Id = Guid.NewGuid(); workerRelease.Set(); AwaitToday(switched); pauseWorker = false;
        Require(controller.Proposals.Count == 0, "A new worker profile cannot inherit the previous profile's captured weather");
        identity.Id = originalProfile; AwaitToday(controller.RefreshAsync(OutfitOccasion.Smart, default));
        store.Trash(example.ItemIds[0]); Require(controller.TryOpenGapExample(idea.Key, 0) is null, "Removed garments invalidate old gap examples");
        var task = controller.RefreshAsync(OutfitOccasion.Smart, default); identity.Id = Guid.NewGuid(); AwaitToday(task);
        Require(controller.Proposals.Count == 0, "Changing profile drops proposals from the previous identity");
        var late = controller.RefreshAsync(OutfitOccasion.Smart, default); controller.Dispose(); var changes = 0; controller.Changed += () => changes++;
        AwaitToday(late); Require(changes == 0 && !controller.IsBusy, "Closing drops callbacks and busy state");
        var emptyStore = new WardrobeStore(Path.Combine(root, "empty.db")); emptyStore.Initialize();
        using var emptyController = new DesktopTodayController(new(emptyStore, () => identity.Id), weather, clock);
        AwaitToday(emptyController.RefreshAsync(OutfitOccasion.Daily, default));
        var emptyView = (UserControl)Activator.CreateInstance(viewType!, emptyController, weather, nativeEnvironment, emptyStore, photos, clock)!;
        var emptyWindow = new Window { Content = emptyView, Width = 760, Height = 600, Left = -10000, Top = -10000 }; emptyWindow.Show(); Pump();
        var actions = Descendants<Button>(emptyView).Where(b => b.IsVisible).Select(b => b.Tag as string).ToArray();
        Require(emptyController.Proposals.Count == 0 && actions.Contains("add") && actions.Contains("create") && actions.Contains("statistics"), "EmptyWardrobeHasUsefulActions");
        Render(emptyWindow, Path.Combine(target, "today-empty.png")); emptyWindow.Close(); ((IDisposable)emptyView).Dispose();
        AwaitToday(weather.DisposeAsync().AsTask());
        var nativeRoot = Path.Combine(root, "native"); Directory.CreateDirectory(Path.Combine(nativeRoot, "data", "wardrobe", "photos"));
        var priorDirectory = Directory.GetCurrentDirectory(); Directory.SetCurrentDirectory(nativeRoot);
        try
        {
            var main = new MainWindow { Left = -10000, Top = -10000 }; main.Show(); Pump();
            var todayButton = main.FindName("TodayButton") as Button;
            Require(todayButton is not null, "Main navigation offers Today without replacing native wardrobe");
            todayButton!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            var todayHost = main.FindName("TodayHost") as ContentControl;
            Require(todayHost?.Content is UserControl && todayHost.Visibility == Visibility.Visible, "Today route hosts the native view inside the current window");
            var wardrobeAction = (Button)main.FindName("SideNavArmarioButton");
            wardrobeAction.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(todayHost.Visibility == Visibility.Collapsed && ((FrameworkElement)main.FindName("GalleryPage")).Visibility == Visibility.Visible,
                "Native Today returns directly to the wardrobe gallery");
            main.Close();
        }
        finally { Directory.SetCurrentDirectory(priorDirectory); }
        app.Shutdown();
        Console.WriteLine("PASS: Native Today catalog, complete IDs, manual weather, offline, local edits, identity, closure and gap leases. Sandbox: " + root);
    }
    private static ClothingItem TodayItem(string id, string category, ColorFamily color)
    { var item = ClothingItem.Create(id, category); item.PrimaryColor = color; item.SetStyleProfile(GarmentStyleProfile.SmartCasual); item.SetCondition(Wardrobe.Domain.Condition.Good); return item; }
    private static void AwaitToday(Task task)
    { var end = DateTime.UtcNow.AddSeconds(30); while (!task.IsCompleted && DateTime.UtcNow < end) Pump(); if (!task.IsCompleted) throw new TimeoutException("Today synthetic task timed out"); task.GetAwaiter().GetResult(); }
}
internal sealed class TodaySmokeIdentity : IWeatherIdentity
{ public Guid Id = Guid.NewGuid(); public Task<Guid?> ReadProfileIdAsync(CancellationToken ct) => Task.FromResult<Guid?>(Id); }
internal sealed class TodaySmokeClock : TimeProvider
{ public DateTimeOffset Now = DateTimeOffset.Parse("2026-10-07T10:00:00Z"); public override DateTimeOffset GetUtcNow() => Now; }
internal sealed class TodaySmokeEnvironment : IWeatherEnvironment
{
    public bool Online = true;
    public Task<GeoLocationResult> GetPositionAsync(CancellationToken ct) => throw new InvalidOperationException("Synthetic Today must not request GPS");
    public Task<bool> IsOnlineAsync(CancellationToken ct) => Task.FromResult(Online);
    public Task<DateOnly?> GetDateAsync(string? zone, DateTimeOffset instant, CancellationToken ct) => Task.FromResult<DateOnly?>(DateOnly.FromDateTime(instant.UtcDateTime.AddHours(2)));
}
internal sealed class TodaySmokeClient : IWeatherClient
{
    public TaskCompletionSource<ForecastSnapshot>? Pending;
    public Task<ForecastSnapshot> GetForecastAsync(WeatherArea area, CancellationToken ct) => Pending?.Task ?? Task.FromResult(new ForecastSnapshot(area, new(2026, 10, 7), "Europe/Madrid", DateTimeOffset.Parse("2026-10-07T10:00:00Z"), 21, 21, 17, 23, 1, 5, 0));
    public Task<IReadOnlyList<CityChoice>> SearchCitiesAsync(string text, CancellationToken ct) => Task.FromResult<IReadOnlyList<CityChoice>>([]);
}
