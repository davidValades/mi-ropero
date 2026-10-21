using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Wardrobe.App;
using Wardrobe.App.Today;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Today;
using Wardrobe.Persistence.Sync;
using Wardrobe.Today;
using Wardrobe.Contracts;
using Microsoft.Data.Sqlite;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

internal static partial class Program
{
    private static void RunWearInsightsChecks(string outputRoot)
    {
        // No workspace lookup, copied DB, credentials, HTTP, GPS or default smoke entry.
        var root = Directory.CreateTempSubdirectory("wardrobe-wear-insights-").FullName;
        var data = Path.Combine(root, "data", "wardrobe");
        var photos = Path.Combine(data, "photos");
        var secure = Path.Combine(root, "credentials");
        Directory.CreateDirectory(photos); Directory.CreateDirectory(secure); Directory.CreateDirectory(outputRoot);
        var clock = new WearInsightsClock();
        var store = new WardrobeStore(Path.Combine(data, "wardrobe.db"), clock); store.Initialize();
        foreach (var seed in WardrobeSeedData.Items) { store.Save(ClothingItem.Create(seed.Id, seed.Category)); store.Trash(seed.Id); }
        foreach (var item in new[] { TodayItem("T1", "Camisa", ColorFamily.Navy), TodayItem("T2", "Camisa", ColorFamily.Blue),
            TodayItem("T3", "Camisa", ColorFamily.White), TodayItem("B", "Chino", ColorFamily.Beige), TodayItem("F", "Zapatos", ColorFamily.White) }) store.Save(item);
        var retired = TodayItem("R", "Camisa", ColorFamily.Navy); retired.Availability = Availability.Retired; retired.Price = 999; store.Save(retired);
        var priced = store.GetById("T1")!; priced.Price = 60; store.Save(priced);
        var prior = Directory.GetCurrentDirectory(); Directory.SetCurrentDirectory(root);
        var app = new Wardrobe.App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown }; app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var results = new List<object>(); var failures = 0;
        void Check(string name, Action action)
        {
            try { action(); results.Add(new { Name = name, Passed = true }); Console.WriteLine("PASS: " + name); }
            catch (Exception ex) { failures++; results.Add(new { Name = name, Passed = false, Error = ex.GetBaseException().Message }); Console.WriteLine("FAIL: " + name + ": " + ex.GetBaseException().Message); }
        }
        try
        {
            RunWearInsightsFixChecks(root, data, secure, Check);
            Check("HistoryInvalidatesDesktopTodayFingerprint", () =>
            {
                var catalog = new DesktopTodayCatalog(store, () => Guid.Parse("10000000-0000-0000-0000-000000000001"));
                store.RecordWear("T1", new(2024, 2, 29)); clock.Now = clock.Now.AddHours(96);
                var before = catalog.Read();
                // A legacy history-only update leaves every garment/hold/outfit byte unchanged.
                using (var db = new SqliteConnection($"Data Source={Path.Combine(data, "wardrobe.db")};Pooling=False"))
                {
                    db.Open(); using var command = db.CreateCommand(); command.CommandText = "INSERT INTO wear_history(item_id,worn_date) VALUES('R','2024-02-28')"; command.ExecuteNonQuery();
                }
                var after = catalog.Read();
                Require(JsonSerializer.Serialize(before.Garments) == JsonSerializer.Serialize(after.Garments) && JsonSerializer.Serialize(before.SavedOutfits) == JsonSerializer.Serialize(after.SavedOutfits), "Fingerprint fixture changes history only");
                Require(after.History.Count == 2 && after.History.Any(h => h.ItemId == "T1" && h.Date == new DateOnly(2024, 2, 29)) && after.Fingerprint != before.Fingerprint,
                    "History must reach shared Today and independently invalidate suggestions");
            });
            Check("StatisticsExcludeRetiredFromValueUsageAndQuality", () =>
            {
                var view = new StatisticsView(store);
                Require(((TextBlock)view.FindName("ValueLabel")).Text.Contains("60,00") && !((TextBlock)view.FindName("ValueLabel")).Text.Contains("999"), "Retired price must not enter value");
                Require(((ItemsControl)view.FindName("WearRows")).Items.Count == 3, "Cost list initially shows three active entries");
                ((Button)view.FindName("MoreCost")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var rows = ((ItemsControl)view.FindName("WearRows")).Items.Cast<object>().ToArray();
                Require(rows.Length == 5 && rows.All(r => !r.ToString()!.Contains("999")), "All wear rows must use active catalog");
                Require(view.FindName("UnusedLabel") is TextBlock unused && unused.Text.Contains("4"), "Domain unused summary must be visible");
                Require(view.FindName("QualityAction") is Button, "Compact quality next action must exist");
                var costs = rows.Select(r => (string)r.GetType().GetProperty("Detail")!.GetValue(r)!).ToArray();
                Require(costs[0].Contains("60,00") && ((ItemsControl)view.FindName("UnusedRows")).Items.Count == 3, "Cost summary uses domain known-cost order and unused list starts compact");
                Require(((ItemsControl)view.FindName("MostUsedRows")).Items.Count == 1 && ((TextBlock)view.FindName("QualitySummary")).Text.StartsWith("5 "), "Retired usage and quality never leak into active domain lists");
                ((Button)view.FindName("MoreUnused")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(((ItemsControl)view.FindName("UnusedRows")).Items.Count == 4 && costs.Any(c => c.StartsWith("Sin usos registrados") && c.Contains("desconocido")), "Unused expansion and missing cost are honest");
            });
            Check("CalendarLeapMonthCapturedOrderAndLegacyFallback", () =>
            {
                var outfit = store.SaveOutfit("Nombre capturado", ["T2", "B", "F"]);
                Require(store.RecordOutfitWear(outfit, new(2024, 2, 29)) == 3, "Synthetic outfit recorded");
                store.ApplyRemoteSnapshot(new(1, [new(1, SyncEntityKind.Outfit, outfit, SyncOperationKind.Upsert, 1, clock.Now,
                    CatalogSnapshotMapper.Serialize(new OutfitSnapshot(outfit, "Nombre cambiado", ["F", "T2"], false, 1)))]));
                store.DeleteOutfit(outfit); store.Trash("B");
                var calendar = new WearCalendarView(store, photos, clock);
                calendar.SetMonth(2024, 2);
                Require(((Panel)calendar.FindName("MonthDays")).Children.OfType<Button>().Count() == 29, "Leap February has 29 days");
                var monthDays = (Panel)calendar.FindName("MonthDays");
                Require(monthDays.Children.OfType<Border>().Take(3).Count() == 3 && monthDays.Children[3] is Button { Tag: DateOnly first } && first.Day == 1, "Leap February begins Thursday in Monday-first grid");
                monthDays.Children.OfType<Button>().Single(b => b.Tag is DateOnly d && d == new DateOnly(2024, 2, 29)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var host = new Window { Content = calendar, ShowActivated = false, ShowInTaskbar = false, Left = -20000, Top = -20000, Width = 900, Height = 700 };
                try
                {
                    host.Show(); Pump();
                    Require(monthDays.Children.OfType<Button>().All(b => b.ActualHeight >= 44), "Calendar day targets remain at least44px");
                    var text = Descendants<TextBlock>(calendar).Select(t => t.Text).ToArray();
                    Require(text.Contains("Nombre capturado") && !text.Contains("Nombre cambiado") && text.Any(t => t.Contains("Pendiente")) && text.Any(t => t.Contains("Prenda eliminada")), "Captured source, phase and missing garment survive rename/deletion");
                    var tags = Descendants<Button>((Panel)calendar.FindName("DayLooks")).Where(b => b.Tag is string).Select(b => (string)b.Tag).ToArray();
                    Require(tags.SequenceEqual(new[] { "T1", "T2", "B", "F" }), "Stored garment order, including deleted placeholder, is retained");
                    Render(host, Path.Combine(outputRoot, "calendar.png"));
                    var scroll = (ScrollViewer)calendar.Content; scroll.ScrollToBottom(); Pump(); Render(host, Path.Combine(outputRoot, "calendar-day.png")); scroll.ScrollToTop();
                    calendar.LayoutTransform = new System.Windows.Media.ScaleTransform(2, 2); Pump(); Render(host, Path.Combine(outputRoot, "calendar-200.png"));
                    Require(scroll.ExtentWidth <= scroll.ViewportWidth + 1, "Calendar200 fits width with vertical scrolling");
                    calendar.SetMonth(2026, 2);
                    Require(((Panel)calendar.FindName("MonthDays")).Children.OfType<Button>().Count() == 28, "Nonleap February has 28 days");
                    calendar.SetMonth(2026, 12);
                    ((Button)calendar.FindName("NextMonthButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Require(((TextBlock)calendar.FindName("MonthLabel")).Text.Contains("2027"), "Month navigation crosses year");
                }
                finally { host.Close(); }
            });
            Check("DirectUseRefreshesSelectedRowTodayLaundryAndSafeUndo", () =>
            {
                // The calendar fixture already holds T2. Add one explicit shirt hold;
                // footwear must not be used to obtain the old two-other-garments count.
                var fixtureDay = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
                Require(store.RecordWear("T1", fixtureDay) && store.GetById("T2")!.Availability == Availability.Laundry,
                    "Direct-use fixture has exactly two other owned shirts in timed laundry");
                using var cache = new FileTodayWeatherStore(data);
                var identity = new TodaySmokeIdentity();
                var weather = new TodayWeatherCoordinator(identity, cache, new TodaySmokeClient(), new TodaySmokeEnvironment { Online = false }, clock);
                TodayView Factory(WardrobeStore s, string p, TimeProvider c) => new(new(new(s, () => identity.Id), weather, c), weather,
                    new(new FakeDesktopLocation(), c), s, p, c);
                var main = new MainWindow(data, secure, clock, Factory);
                main.ShowActivated = false; main.ShowInTaskbar = false; main.Left = main.Top = -20000;
                try
                {
                    main.Show(); Pump();
                    Require(typeof(MainWindow).GetField("_syncHttpClient", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main) is null && !((Button)main.FindName("SyncNowButton")).IsEnabled && Directory.GetFiles(secure).Length == 0, "Explicit synthetic session creates no HTTP sync client or credential file");
                    ((Button)main.FindName("AllGarmentsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                    var list = (ListBox)main.FindName("ItemsList"); list.SelectedItem = list.Items.Cast<ItemRow>().Single(r => r.Item.Id == "T3"); Pump();
                    ((Button)main.FindName("WearTodayButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                    Require(((ItemRow)list.SelectedItem).Item.Availability == Availability.Laundry && ((Button)main.FindName("WearTodayButton")).IsEnabled == false,
                        "Direct use must reload the selected item and button availability");
                    Require(((TextBlock)main.FindName("StatusText")).Text.Contains("4 días"), "Success explains timed wash");
                    ((Button)main.FindName("TodayButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                    var today = (TodayView)((ContentControl)main.FindName("TodayHost")).Content;
                    AwaitToday(today.EnterAsync());
                    Require(((Expander)today.FindName("LaundryBasket")).Visibility == Visibility.Visible, "Today sees timed laundry after use");
                    Descendants<Button>(today).Single(b => b.Content as string == "Calendario").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                    Require(((ContentControl)main.FindName("PhotoModalContent")).Content is UserControl control && control.GetType().Name == "WearCalendarView", "Today opens same-window calendar");
                    var calendar = (WearCalendarView)((ContentControl)main.FindName("PhotoModalContent")).Content;
                    Descendants<Button>((Panel)calendar.FindName("DayLooks")).Single(b => b.Tag as string == "T3").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                    Require(((Grid)main.FindName("PhotoOverlay")).Visibility == Visibility.Collapsed && typeof(MainWindow).GetField("_detailsOpen", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main) is true && ((ItemRow)list.SelectedItem).Item.Id == "T3", "Calendar garment opens existing selected detail");
                    ((Button)main.FindName("UndoWearButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                    Require(store.GetById("T3")!.Availability == Availability.Available && ((TextBlock)main.FindName("StatusText")).Text.Contains("deshecho"), "Safe undo releases its laundry and reports success");
                    ((Button)main.FindName("TodayButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                    var refreshedToday = (TodayView)((ContentControl)main.FindName("TodayHost")).Content;
                    AwaitToday(refreshedToday.EnterAsync());
                    Require(((TextBlock)refreshedToday.FindName("LaundryTitle")).Text.StartsWith("2 prendas") && store.GetAll().Count(i => i.Availability == Availability.Laundry) == 2, "Today removes safely undone garment while preserving other garments' laundry");
                    var day = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
                    var foreign = new WearLookSnapshot(Guid.NewGuid(), day, ["T3"], null, null, 1, false);
                    store.ApplyRemoteSnapshot(new(3, [new(2, SyncEntityKind.Wear, $"T3|{day:yyyy-MM-dd}", SyncOperationKind.Upsert, 9, clock.Now,
                        CatalogSnapshotMapper.Serialize(new WearSnapshot("T3", day, false, 9))),
                        new(3, SyncEntityKind.WearLook, foreign.Id.ToString("D"), SyncOperationKind.Upsert, 1, clock.Now, CatalogSnapshotMapper.Serialize(foreign))]));
                    Invoke(main, "RefreshUsagePresentation"); Pump();
                    Require(!((Button)main.FindName("UndoWearButton")).IsEnabled && ((TextBlock)main.FindName("WearSummary")).Text.Contains("no puede deshacerse"), "Protected foreign use disables undo and explains refusal");
                    var pending = store.GetPendingSyncOperations().Count;
                    Invoke(main, "UndoWear_Click", main, new RoutedEventArgs()); Pump();
                    Require(((TextBlock)main.FindName("StatusText")).Text.Contains("No se pudo") && !((TextBlock)main.FindName("StatusText")).Text.Contains("deshecho") && store.GetPendingSyncOperations().Count == pending && store.GetWearHistory().Any(h => h.ItemId == "T3" && h.Date == day), "Refused undo never reports success or deletes a protected use");
                }
                finally { CloseWearWindow(main); AwaitToday(weather.DisposeAsync().AsTask()); }
            });
            Check("ExpiryAt96HoursRefreshesAvailabilityOnActivation", () =>
            {
                WithWearWindow(data, secure, clock, (main, today) =>
                {
                    store.RecordWear("T1", DateOnly.FromDateTime(clock.GetLocalNow().DateTime));
                    Invoke(main, "RefreshUsagePresentation"); Pump();
                    clock.Now = clock.Now.AddHours(96).AddTicks(-1);
                    typeof(Window).GetMethod("OnActivated", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main, [EventArgs.Empty]); Pump();
                    Require(MainRows(main).Single(r => r.Item.Id == "T1").Item.Availability == Availability.Laundry, "Laundry remains through final tick before96h");
                    clock.Now = clock.Now.AddTicks(1);
                    typeof(Window).GetMethod("OnActivated", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main, [EventArgs.Empty]); Pump();
                    AwaitToday((Task)typeof(MainWindow).GetMethod("RefreshForegroundUsageAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main, null)!);
                    Require(MainRows(main).Single(r => r.Item.Id == "T1").Item.Availability == Availability.Available, "Activation refreshes catalog exactly at96h without network");
                    Require(((Expander)today.FindName("LaundryBasket")).Visibility == Visibility.Collapsed, "Today removes expired laundry after refresh");
                });
            });
            Check("SavedOutfitUseRefreshesMainAndPreventsDuplicateClick", () =>
            {
                WithWearWindow(data, secure, clock, (main, today) =>
                {
                    var id = store.SaveOutfit("Hoy sintético", ["T1", "F"]);
                    Invoke(main, "ShowDashboard", 1, false); Pump();
                    var dashboard = (WardrobeDashboard)((ContentControl)main.FindName("PhotoModalContent")).Content;
                    var wear = Descendants<Button>((Panel)dashboard.FindName("FavoriteCards")).Single(b => b.Content as string == "Ponérmelo hoy");
                    wear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                    Require(MainRows(main).Single(r => r.Item.Id == "T1").Item.Availability == Availability.Laundry &&
                        MainRows(main).Single(r => r.Item.Id == "F").Item.Availability == Availability.Available,
                        "Outfit notification refreshes shirt laundry without automatically washing footwear");
                    Require(((TextBlock)dashboard.FindName("PanelStatus")).Text.Contains("4 días") && Descendants<Button>((Panel)dashboard.FindName("FavoriteCards")).Where(b => b.Content as string == "Ponérmelo hoy").All(b => !b.IsEnabled), "Fresh outfit cards disable duplicate wear and explain laundry");
                    ((TabControl)dashboard.FindName("Sections")).SelectedIndex = 2; Pump();
                    var protectedUndo = Descendants<Button>((Panel)dashboard.FindName("HistoryCards")).First(b => b.Content as string == "Deshacer este uso" && !b.IsEnabled);
                    var pendingBeforeRefusal = store.GetPendingSyncOperations().Count;
                    protectedUndo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                    Require(((TextBlock)dashboard.FindName("PanelStatus")).Text.StartsWith("No se pudo") && store.GetPendingSyncOperations().Count == pendingBeforeRefusal, "Dashboard protected undo rechecks source and reports refusal without writes");
                    ((TabControl)dashboard.FindName("Sections")).SelectedIndex = 1; Pump();
                    Descendants<Button>(dashboard).Single(b => b.Content as string == "Calendario").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                    Require(((ContentControl)main.FindName("PhotoModalContent")).Content is WearCalendarView, "Saved outfits route opens existing overlay calendar");
                    Require(store.GetWearLooks(DateOnly.FromDateTime(clock.GetLocalNow().DateTime), DateOnly.FromDateTime(clock.GetLocalNow().DateTime)).Any(l => l.SourceOutfitId == id && l.ItemIds.SequenceEqual(new[] { "T1", "F" })), "Outfit flow records captured ordered look");
                });
            });
            Check("QualityActionsOpenExistingEditorFromTodayAndStatistics", () =>
            {
                WithWearWindow(data, secure, clock, (main, today) =>
                {
                    var before = store.GetPendingSyncOperations().Count;
                    ((Button)today.FindName("QualityAction")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                    Require(((Grid)main.FindName("EditorOverlay")).Visibility == Visibility.Visible && ((TextBlock)main.FindName("EditorTitle")).Text.Contains("Editar"), "Today quality opens existing editor directly");
                    Require(store.GetPendingSyncOperations().Count == before, "Opening quality never writes catalog");
                    Invoke(main, "CloseEditorCore");
                    Invoke(main, "OpenTodayStatistics"); Pump();
                    var statistics = (StatisticsView)((ContentControl)main.FindName("PhotoModalContent")).Content;
                    Render(main, Path.Combine(outputRoot, "statistics.png"));
                    statistics.LayoutTransform = new System.Windows.Media.ScaleTransform(2, 2); Pump(); Render(main, Path.Combine(outputRoot, "statistics-200.png"));
                    var scroll = (ScrollViewer)statistics.Content;
                    Require(scroll.ExtentWidth <= scroll.ViewportWidth + 1, "Statistics200 fits width with vertical scrolling");
                    scroll.ScrollToBottom(); Pump(); Render(main, Path.Combine(outputRoot, "statistics-cost-200.png"));
                    ((Button)statistics.FindName("QualityAction")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                    Require(((Grid)main.FindName("EditorOverlay")).Visibility == Visibility.Visible && ((Grid)main.FindName("PhotoOverlay")).Visibility == Visibility.Collapsed, "Statistics quality closes overlay and reuses editor");
                });
            });
            Check("CalendarLegacyPhasesDeferredPhotosAndReducedBoundaries", () =>
            {
                var local = new WardrobeStore(Path.Combine(data, "calendar.db"), clock); local.Initialize();
                var photoItem = TodayItem("PHOTO", "Camisa", ColorFamily.Navy); photoItem.AddPhoto(new("PHOTO/front.webp", PhotoRole.Front, "front.webp", "front.webp")); local.Save(photoItem);
                Directory.CreateDirectory(Path.Combine(photos, "PHOTO")); var source = Path.Combine(photos, "PHOTO", "front.webp");
                using (var image = new Image<Rgba32>(1200, 1600, new Rgba32(220, 40, 40))) image.SaveAsWebp(source);
                var legacyItem = TodayItem("LEGACY", "Zapatos", ColorFamily.White); local.Save(legacyItem);
                using (var db = new SqliteConnection($"Data Source={Path.Combine(data, "calendar.db")};Pooling=False"))
                {
                    db.Open(); using var command = db.CreateCommand(); command.CommandText = "INSERT INTO wear_history(item_id,worn_date) VALUES('LEGACY','2024-02-29')"; command.ExecuteNonQuery();
                }
                local.RecordWear("PHOTO", new(2024, 2, 29));
                using (var db = new SqliteConnection($"Data Source={Path.Combine(data, "calendar.db")};Pooling=False"))
                {
                    db.Open(); using var command = db.CreateCommand(); command.CommandText = "UPDATE wear_looks SET phase=1"; command.ExecuteNonQuery();
                }
                var view = new WearCalendarView(local, photos, clock); view.SetMonth(2024, 2); view.SelectDay(new(2024, 2, 29));
                view.Measure(new System.Windows.Size(760, 700)); view.Arrange(new Rect(0, 0, 760, 700));
                var photoRow = Descendants<System.Windows.Controls.Image>(view).Select(i => i.Tag).OfType<ItemRow>().Single(r => r.Item.Id == "PHOTO");
                Require(photoRow.PreviewPath is null && photoRow.Photos.Count == 0, "History construction never preloads sources before render");
                var window = new Window { Content = view, ShowActivated = false, ShowInTaskbar = false, Left = -20000, Top = -20000, Width = 760, Height = 700 };
                try
                {
                    window.Show(); Pump(); AwaitToday(photoRow.RefreshPhotoPresentationAsync()); Pump();
                    var photo = Descendants<System.Windows.Controls.Image>(view).Single(i => i.Tag is ItemRow r && r.Item.Id == "PHOTO");
                    var untilPhoto = System.Diagnostics.Stopwatch.StartNew();
                    while (photo.Source is null && untilPhoto.Elapsed < TimeSpan.FromSeconds(5)) { Pump(); Thread.Sleep(10); }
                    Require(photo.Source is BitmapSource bitmap && bitmap.PixelWidth is > 0 and <= 768 && bitmap.PixelHeight * 3 == bitmap.PixelWidth * 4,
                        "Calendar requests a bounded reduced bitmap rather than full1200 source and preserves aspect ratio");
                    var text = Descendants<TextBlock>(view).Select(t => t.Text).ToArray();
                    Require(text.Contains("Sin outfit guardado") && text.Contains("Esperando confirmación"), "Legacy uses remain separate from captured awaiting history");
                    File.Delete(source); view.SelectDay(new(2024, 2, 29)); Pump();
                    var missing = Descendants<System.Windows.Controls.Image>(view).Single(i => i.Tag is ItemRow r && r.Item.Id == "PHOTO");
                    AwaitToday(((ItemRow)missing.Tag).RefreshPhotoPresentationAsync()); Pump();
                    Require(missing.Source is null && Descendants<TextBlock>(view).Any(t => t.Text == "Sin foto disponible" && t.Visibility == Visibility.Visible), "Deleted photo keeps garment and explicit placeholder");
                    using var db = new SqliteConnection($"Data Source={Path.Combine(data, "calendar.db")};Pooling=False"); db.Open(); using var command = db.CreateCommand();
                    command.CommandText = "UPDATE wear_looks SET phase=2,rejection_detail='Revisa el origen del uso'"; command.ExecuteNonQuery(); view.Refresh(); Pump();
                    Require(Descendants<TextBlock>(view).Any(t => t.Text == "Necesita revisión") && Descendants<TextBlock>(view).Any(t => t.Text == "Revisa el origen del uso"), "Rejected usage shows review and saved detail");
                    command.CommandText = "UPDATE wear_looks SET phase=3,version=1,rejection_detail=NULL"; command.ExecuteNonQuery(); view.Refresh(); Pump(); Require(Descendants<TextBlock>(view).Any(t => t.Text == "Confirmado"), "Accepted phase stays distinct");
                    view.SelectDay(new(2024, 2, 28)); Pump(); Require(((Panel)view.FindName("DayLooks")).Children.Count == 1 && !Descendants<System.Windows.Controls.Image>(view).Any(), "Other day creates no full-month photo rows");
                }
                finally { window.Close(); }
            });
            Check("ReducedThumbnailCache48WidthKeysAndFullViewerBypass", () =>
            {
                var type = typeof(MainWindow).Assembly.GetType("Wardrobe.App.PhotoBitmapLoader")!;
                type.GetMethod("ClearThumbnailCache", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null);
                var load = type.GetMethod("Load", BindingFlags.Static | BindingFlags.Public)!;
                var cache = (System.Collections.IDictionary)type.GetField("ThumbnailCache", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
                var path = Path.Combine(photos, "cache.png");
                using (var image = new Image<Rgba32>(1200, 1600, new Rgba32(220, 40, 40))) image.SaveAsPng(path);
                var first = (BitmapImage)load.Invoke(null, [path, 480])!;
                Require(first.PixelWidth == 480 && first.IsFrozen && ReferenceEquals(first, load.Invoke(null, [path, 480])), "Same reduced preview is cached and frozen");
                var small = (BitmapImage)load.Invoke(null, [path, 240])!; Require(small.PixelWidth == 240 && !ReferenceEquals(first, small), "Requested width is part of cache identity");
                var before = cache.Count;
                var full = (BitmapImage)load.Invoke(null, [path, null])!;
                Require(full.PixelWidth == 1200 && cache.Count == before && !ReferenceEquals(full, load.Invoke(null, [path, null])), "Full viewer explicitly bypasses reduced cache");
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1)); Require(!ReferenceEquals(first, load.Invoke(null, [path, 480])), "Changed photo timestamp invalidates reduced bitmap");
                type.GetMethod("ClearThumbnailCache", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null);
                for (var i = 0; i < 49; i++) { var target = Path.Combine(photos, $"cache-{i:D2}.png"); File.Copy(path, target); load.Invoke(null, [target, 96]); if (i == 47) Require(cache.Count == 48, "48 reduced entries fit"); }
                Require(cache.Count == 1 && !ReferenceEquals(first, load.Invoke(null, [path, 480])), "49th reduced preview resets bounded cache");
            });
            Check("DesktopTodayCardsShowSharedLastWornAndObservedImpact", () =>
            {
                var localRoot = Path.Combine(root, "today-cards"); Directory.CreateDirectory(Path.Combine(localRoot, "photos"));
                var local = new WardrobeStore(Path.Combine(localRoot, "wardrobe.db"), clock); local.Initialize();
                foreach (var item in new[] { TodayItem("T1", "Camisa", ColorFamily.Navy), TodayItem("T2", "Camisa", ColorFamily.Blue), TodayItem("T3", "Camisa", ColorFamily.White), TodayItem("B", "Chino", ColorFamily.Beige), TodayItem("F", "Zapatos", ColorFamily.White) }) local.Save(item);
                local.RecordWear("T1", new(2024, 2, 29)); var beforeTime = clock.Now; clock.Now = clock.Now.AddHours(96);
                using var cache = new FileTodayWeatherStore(localRoot); var identity = new TodaySmokeIdentity();
                var weather = new TodayWeatherCoordinator(identity, cache, new TodaySmokeClient(), new TodaySmokeEnvironment { Online = false }, clock);
                using var controller = new DesktopTodayController(new(local, () => identity.Id), weather, clock);
                AwaitToday(controller.RefreshAsync(OutfitOccasion.Smart, default));
                using var view = new TodayView(controller, weather, new(new FakeDesktopLocation(), clock), local, Path.Combine(localRoot, "photos"), clock);
                view.ApplyPreferences(new(OutfitOccasion.Smart, PaletteIntent.Balanced)); AwaitToday(view.RefreshAsync());
                var window = new Window { Content = view, ShowActivated = false, ShowInTaskbar = false, Left = -20000, Top = -20000, Width = 900, Height = 700 };
                try
                {
                    window.Show(); Pump();
                    Require(controller.Proposals.Count > 0 && controller.Proposals.Any(p => p.LastWorn == new DateOnly(2024, 2, 29)), "Adapter passes real last wear to shared proposal service");
                    Require(Descendants<TextBlock>((Panel)view.FindName("IdeaCards")).Any(t => t.Text == "Último uso: 29/02/2024"), "Today card displays shared LastWorn without inventing outfit history");
                    var impact = controller.Gaps!.Ideas.First(i => i.Impact is not null).Impact!;
                    Require(Descendants<TextBlock>((Panel)view.FindName("GapCards")).Any(t => t.Text.Contains($"{impact.VerifiedCombinationCount} combinaciones comprobadas") && t.Text.Contains($"{impact.CoveredGarmentCount} prendas propias")), "Real purchase cards show observed counts separately from displayed examples");
                    Render(window, Path.Combine(outputRoot, "today-insights.png"));
                    var scroll = (ScrollViewer)view.Content; scroll.ScrollToBottom(); Pump(); Render(window, Path.Combine(outputRoot, "today-quality-impact.png"));
                }
                finally { window.Close(); AwaitToday(weather.DisposeAsync().AsTask()); clock.Now = beforeTime; }
            });
            Check("EmptyStatisticsHaveNoInventedPricesUsageOrQualityAction", () =>
            {
                var empty = new WardrobeStore(Path.Combine(data, "empty-statistics.db"), clock); empty.Initialize();
                var view = new StatisticsView(empty);
                Require(((TextBlock)view.FindName("TotalLabel")).Text == "0 prendas" && ((TextBlock)view.FindName("ValueLabel")).Text == "Sin precios registrados", "Empty summary never invents value");
                Require(((ItemsControl)view.FindName("WearRows")).Items.Count == 0 && ((ItemsControl)view.FindName("UnusedRows")).Items.Count == 0 && ((Button)view.FindName("QualityAction")).Visibility == Visibility.Collapsed, "Empty statistics have no invented entries or next action");
            });
            Check("PurchaseDetailUsesSpanishClassificationAndLegacyNull", () =>
            {
                WithWearWindow(data, secure, clock, (main, today) =>
                {
                    var before = store.GetPendingSyncOperations().Count;
                    var example = new GapExample("T2", ["T2"], PaletteIntent.Balanced);
                    var labels = new[] { "esencial", "versátil", "prescindible" };
                    var values = new[] { GapImpactClassification.Essential, GapImpactClassification.Versatile, GapImpactClassification.Dispensable };
                    for (var i = 0; i < values.Length; i++)
                    {
                        var idea = new GapIdea("synthetic", OutfitSlot.MidLayer, ColorFamily.Green, GarmentStyleProfile.SmartCasual, OutfitOccasion.Smart, [example]) { Impact = new(7, 8, values[i]) };
                        Invoke(main, "OpenTodayGap", idea, example); Pump();
                        var detail = (ScrollViewer)((ContentControl)main.FindName("PhotoModalContent")).Content;
                        var text = string.Join('\n', Descendants<TextBlock>(detail).Select(t => t.Text));
                        Require(text.Contains(labels[i]) && text.Contains("7 combinaciones comprobadas") && text.Contains("8 prendas propias") && text.Contains("Jersey / sudadera") && !text.Contains("MidLayer") && !text.Contains(values[i].ToString()), "SpanishClassification_" + i);
                        Invoke(main, "ClosePhotos", main, EventArgs.Empty); Pump();
                    }
                    Invoke(main, "OpenTodayGap", new GapIdea("legacy", OutfitSlot.MidLayer, ColorFamily.Green, GarmentStyleProfile.SmartCasual, OutfitOccasion.Smart, [example]), example); Pump();
                    var legacy = (ScrollViewer)((ContentControl)main.FindName("PhotoModalContent")).Content;
                    var legacyText = string.Join('\n', Descendants<TextBlock>(legacy).Select(t => t.Text));
                    Require(!labels.Any(legacyText.Contains) && !legacyText.Contains("combinaciones comprobadas") && Descendants<System.Windows.Controls.Image>(legacy).Any(), "Legacy null impact retains owned example without invented metrics");
                    Require(store.GetPendingSyncOperations().Count == before, "Purchase ideas remain read-only");
                });
            });
        }
        finally
        {
            app.Shutdown(); Directory.SetCurrentDirectory(prior);
            using var process = System.Diagnostics.Process.GetCurrentProcess(); process.Refresh();
            File.WriteAllText(Path.Combine(outputRoot, "synthetic-performance.json"), JsonSerializer.Serialize(new { Synthetic = true, WorkingSetBytes = process.WorkingSet64, PrivateBytes = process.PrivateMemorySize64, PeakWorkingSetBytes = process.PeakWorkingSet64, ReducedCalendarWidth = 480, ReducedCalendarHeight = 640, SourceWidth = 1200, SourceHeight = 1600, CacheAt48 = 48, CacheAfter49 = 1, Scope = "Synthetic smoke process only; includes explicit full-viewer cache-bypass test. Not user catalog or published-app memory." }, new JsonSerializerOptions { WriteIndented = true }));
            File.WriteAllText(Path.Combine(outputRoot, "wear-insights-results.json"), JsonSerializer.Serialize(new { Synthetic = true, Root = root, Passed = results.Count - failures, Failed = failures, Skipped = 0, Results = results }, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine($"Passed: {results.Count - failures}, Failed: {failures}, Skipped: 0");
            Environment.ExitCode = failures == 0 ? 0 : 1;
        }
    }
    private static void Invoke(object target, string method, params object[] args) => target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, args);
    private static ItemRow[] MainRows(MainWindow main) => ((System.Collections.IEnumerable)typeof(MainWindow).GetField("_allRows", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!).Cast<ItemRow>().ToArray();
    private static void WithWearWindow(string data, string secure, TimeProvider clock, Action<MainWindow, TodayView> check)
    {
        using var cache = new FileTodayWeatherStore(data); var identity = new TodaySmokeIdentity();
        var weather = new TodayWeatherCoordinator(identity, cache, new TodaySmokeClient(), new TodaySmokeEnvironment { Online = false }, clock);
        TodayView Factory(WardrobeStore s, string p, TimeProvider c) => new(new(new(s, () => identity.Id), weather, c), weather, new(new FakeDesktopLocation(), c), s, p, c);
        var main = new MainWindow(data, secure, clock, Factory) { ShowActivated = false, ShowInTaskbar = false, Left = -20000, Top = -20000 };
        try { main.Show(); Pump(); var today = (TodayView)((ContentControl)main.FindName("TodayHost")).Content; AwaitToday(today.EnterAsync()); check(main, today); }
        finally { CloseWearWindow(main); AwaitToday(weather.DisposeAsync().AsTask()); }
    }
    private static void CloseWearWindow(MainWindow main)
    {
        // This fixture owns the draft and weather service. Complete WPF's deferred close
        // before disposing that service, so another test never pumps a half-closed owner.
        if ((bool)typeof(MainWindow).GetField("_editorOpen", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!) Invoke(main, "CloseEditorCore");
        main.Close(); Pump();
        Require(!main.IsVisible, "Synthetic main window closes before its injected weather service is disposed");
    }
}
internal sealed class WearInsightsClock : TimeProvider
{
    public DateTimeOffset Now = new(2024, 2, 29, 10, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now;
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}
