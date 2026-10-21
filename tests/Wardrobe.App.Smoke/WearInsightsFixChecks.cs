using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using Wardrobe.App;
using Wardrobe.App.Today;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Today;
using Wardrobe.Today;

internal static partial class Program
{
    private static void RunWearInsightsFixChecks(string root, string data, string secure, Action<string, Action> check)
    {
        check("UseDuringProposalCalculationQueuesOneLatestCatalogRefresh", () =>
        {
            var localRoot = Path.Combine(root, "catalog-concurrency");
            var photos = Path.Combine(localRoot, "photos"); Directory.CreateDirectory(photos);
            // Shared proposal service projects holds at system time; keep this isolated
            // use/concurrency fixture current rather than creating an already-expired2024 hold.
            var clock = new WearInsightsClock { Now = TimeProvider.System.GetUtcNow() };
            var day = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
            var store = new WardrobeStore(Path.Combine(localRoot, "wardrobe.db"), clock); store.Initialize();
            foreach (var item in new[] { TodayItem("T1", "Camisa", ColorFamily.Navy), TodayItem("T2", "Camisa", ColorFamily.Blue),
                TodayItem("T3", "Camisa", ColorFamily.White), TodayItem("B", "Chino", ColorFamily.Beige), TodayItem("F", "Zapatos", ColorFamily.White) }) store.Save(item);
            store.SaveOutfit("Primero", ["T1", "B", "F"]); store.SaveOutfit("Segundo", ["T2", "B", "F"]); store.SaveOutfit("Tercero", ["T3", "B", "F"]);
            using var cache = new FileTodayWeatherStore(localRoot); var identity = new TodaySmokeIdentity();
            var weather = new TodayWeatherCoordinator(identity, cache, new TodaySmokeClient(), new TodaySmokeEnvironment { Online = false }, clock);
            TodayView? view = null; Task? second = null; Task? confirmedUse = null;
            var armed = false; var reads = 0; var starts = 0; var concurrent = 0; var peak = 0;
            var uiDispatcher = Dispatcher.CurrentDispatcher;
            Guid Profile()
            {
                if (armed && ++reads == 2)
                {
                    armed = false;
                    // Real catalog Read has captured garments; the queued action runs at the
                    // controller's actual Task.Yield during incremental proposal/gap calculation.
                    confirmedUse = uiDispatcher.InvokeAsync(() =>
                    {
                        Require(store.RecordWear("T1", day), "Confirm real local use while proposal calculation is deferred");
                        second = view!.CatalogChangedAsync();
                        for (var i = 0; i < 20; i++) Require(ReferenceEquals(second, view.CatalogChangedAsync()), "Pending invalidations share the same observed refresh task");
                    }, DispatcherPriority.Normal).Task;
                }
                return identity.Id;
            }
            using var controller = new DesktopTodayController(new(store, Profile), weather, clock);
            var native = new TodayView(controller, weather, new(new FakeDesktopLocation(), clock), store, photos, clock);
            view = native;
            var window = new Window { Content = native, ShowActivated = false, ShowInTaskbar = false, Left = -20000, Top = -20000, Width = 800, Height = 700 };
            try
            {
                window.Show(); Pump(); native.ApplyPreferences(new(OutfitOccasion.Smart, PaletteIntent.Balanced));
                AwaitToday(native.RefreshAsync()); Pump();
                Require(controller.Proposals.Count == 3, $"Initial real catalog offers three complete proposals (actual {controller.Proposals.Count}, status {controller.Status})");
                controller.Changed += () => { if (controller.IsBusy) { starts++; concurrent++; peak = Math.Max(peak, concurrent); } else concurrent--; };
                // Requests queued before calculation coalesce into one pass.
                var queued = native.CatalogChangedAsync();
                Require(ReferenceEquals(queued, native.CatalogChangedAsync()), "Pre-computation requests share one task"); AwaitToday(queued);
                Require(starts == 1 && peak == 1, "Pre-computation invalidations require only one calculation");
                starts = concurrent = peak = 0; reads = 0; armed = true;
                var first = native.CatalogChangedAsync(); AwaitToday(first);
                Require(confirmedUse is not null && second is not null && ReferenceEquals(first, second), "Actual deferred use invalidates the active refresh without starting a parallel worker");
                AwaitToday(confirmedUse!); AwaitToday(second!);
                Require(starts == 2 && peak == 1 && !controller.IsBusy && controller.Status is null && controller.Proposals.Count == 2,
                    $"Newer catalog gets exactly one serialized trailing calculation rather than a manual-update notice (starts {starts}, peak {peak}, busy {controller.IsBusy}, proposals {controller.Proposals.Count}, status {controller.Status})");
                Require(controller.Proposals.All(p => !p.ItemIds.Contains("T1") && p.ItemIds.Contains("B") && p.ItemIds.Contains("F")) &&
                    controller.Proposals.SelectMany(p => p.ItemIds).Where(id => id.StartsWith("T", StringComparison.Ordinal)).Distinct().Order().SequenceEqual(new[] { "T2", "T3" }),
                    "Final proposals use the latest catalog and exclude the newly worn laundry garment");
                Require(((TextBlock)native.FindName("LaundryTitle")).Text.StartsWith("1 prenda") && ((TextBlock)native.FindName("TodayStatus")).Text == "",
                    "Hoy automatically shows latest laundry and clears stale manual-update status");
                for (var i = 0; i < 10; i++) Pump();
                Require(starts == 2 && concurrent == 0, "Settled refresh does not repeat work or spin without further invalidation");
            }
            finally { window.Close(); native.Dispose(); AwaitToday(weather.DisposeAsync().AsTask()); }
        });
        check("PartialDesktopSessionsRejectBeforeAnyRootResolution", () =>
        {
            // NEVER instantiate a partial/default MainWindow for RED. Pure validation only.
            var validate = typeof(MainWindow).GetMethod("ValidateSessionArguments", BindingFlags.Static | BindingFlags.NonPublic);
            Require(validate is not null, "Pure session validation must exist before root resolution can be tested safely");
            var allowed = 0; var rejected = 0; var factoryCalls = 0;
            TodayView Factory(WardrobeStore s, string p, TimeProvider c) { factoryCalls++; throw new InvalidOperationException("Must not resolve any session"); }
            foreach (var clock in new TimeProvider?[] { TimeProvider.System, new WearInsightsClock(), null })
            for (var mask = 0; mask < 8; mask++)
            {
                var explicitData = (mask & 1) != 0 ? data : null;
                var explicitSecure = (mask & 2) != 0 ? secure : null;
                var factory = (mask & 4) != 0 ? (Func<WardrobeStore, string, TimeProvider, TodayView>)Factory : null;
                var valid = (mask == 0 && ReferenceEquals(clock, TimeProvider.System)) || (mask == 7 && clock is not null);
                try
                {
                    validate!.Invoke(null, [explicitData, explicitSecure, clock, factory]);
                    Require(valid, "Partial session must reject before any default root/credential call"); allowed++;
                }
                catch (TargetInvocationException ex) when (ex.InnerException is ArgumentException)
                { Require(!valid, "Complete/default session must remain valid"); rejected++; }
            }
            Require(allowed == 3 && rejected == 21 && factoryCalls == 0, "All24 combinations are validated without constructing controls or resolving fallback roots");
        });
        check("DeferredPhotoPreparationFailureShowsUnavailableTileWithoutUnhandledUi", () =>
        {
            // Invalid synthetic owner-root causes the REAL ItemRow preparation task to fault.
            var row = new ItemRow(ClothingItem.Create("PHOTO-FAIL", "Camisa"), Path.Combine(root, "photos") + '\0', preparePhotoPresentation: false);
            var tile = new StackPanel();
            var image = new System.Windows.Controls.Image { Height = 100 };
            image.SetBinding(System.Windows.Controls.Image.SourceProperty, new Binding(nameof(ItemRow.PreviewPath)) { Source = row, Converter = new PhotoPathConverter() });
            tile.Children.Add(image);
            var attach = typeof(MainWindow).Assembly.GetType("Wardrobe.App.DeferredPhotos")!.GetMethod("Attach", BindingFlags.Static | BindingFlags.Public)!;
            var completion = attach.Invoke(null, [tile, row]) as Task;
            var unhandled = 0;
            DispatcherUnhandledExceptionEventHandler trap = (_, e) => { unhandled++; e.Handled = true; };
            Dispatcher.CurrentDispatcher.UnhandledException += trap;
            var window = new Window { Content = tile, ShowActivated = false, ShowInTaskbar = false, Left = -20000, Top = -20000, Width = 400, Height = 300 };
            try
            {
                window.Show();
                var until = DateTime.UtcNow.AddSeconds(5);
                while (unhandled == 0 && row.PhotoNotice is null && DateTime.UtcNow < until) Pump();
                if (completion is not null) AwaitToday(completion);
                Require(unhandled == 0 && image.Source is null && row.PhotoNotice?.Contains("Foto no disponible") == true,
                    "Faulted real preparation must be observed and clear the image instead of escaping dispatcher");
                Require(Descendants<TextBlock>(tile).Any(t => t.Visibility == Visibility.Visible && t.Text.Contains("Foto no disponible")), "Unavailable photo must be reported visibly on the actual tile");
            }
            finally { window.Close(); Dispatcher.CurrentDispatcher.UnhandledException -= trap; }
        });
        check("ForegroundUnchangedTicksSkipWorkAndRelevantTicksAwaitSingleFlight", () =>
        {
            var type = typeof(MainWindow).Assembly.GetType("Wardrobe.App.ForegroundUsageRefresh");
            Require(type is not null, "Foreground refresh needs a testable gated single-flight boundary");
            var clock = new WearInsightsClock(); var fullReads = 0; var gaps = 0; var concurrent = 0; var maxConcurrent = 0; var failures = 0;
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            async Task Work() { fullReads++; gaps++; concurrent++; maxConcurrent = Math.Max(maxConcurrent, concurrent); await gate.Task; concurrent--; }
            var refresh = Activator.CreateInstance(type!, clock, (Func<bool>)(() => true), (Func<Task>)Work, (Action<Exception>)(_ => failures++))!;
            Task Tick() => (Task)type!.GetMethod("RefreshAsync")!.Invoke(refresh, null)!;
            for (var i = 0; i < 120; i++) { clock.Now = clock.Now.AddMinutes(1); AwaitToday(Tick()); }
            Require(fullReads == 0 && gaps == 0, "120 unchanged foreground ticks perform no full reads or proposal/gap work");
            type!.GetMethod("ScheduleAvailability")!.Invoke(refresh, [clock.Now.AddHours(96)]);
            clock.Now = clock.Now.AddHours(96);
            var first = Tick(); Pump();
            Require(fullReads == 1 && gaps == 1 && !first.IsCompleted, "Combined local-day/96h change performs one awaited refresh");
            for (var i = 0; i < 20; i++) Require(ReferenceEquals(first, Tick()), "Concurrent ticks coalesce into the same observed task");
            gate.SetResult(); AwaitToday(first);
            Require(fullReads == 1 && gaps == 1 && maxConcurrent == 1 && failures == 0, "Only one relevant refresh runs and all callers await completion");
            AwaitToday(Tick()); Require(fullReads == 1, "Completed relevant change is not recomputed on unchanged tick");
            gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            clock.Now = clock.Now.AddDays(1); var nextDay = Tick(); Pump();
            clock.Now = clock.Now.AddDays(1); Require(ReferenceEquals(nextDay, Tick()), "New relevant date while pending shares the observed task");
            gate.SetResult(); AwaitToday(nextDay);
            Require(fullReads == 3 && gaps == 3 && maxConcurrent == 1, "A changed date during await gets exactly one serialized follow-up");
        });
        check("ForegroundAsyncFailureIsObservedAndEditorGuardDefersRelevantWork", () =>
        {
            var type = typeof(MainWindow).Assembly.GetType("Wardrobe.App.ForegroundUsageRefresh");
            Require(type is not null, "Foreground failures need an observed refresh task");
            var clock = new WearInsightsClock(); var allow = false; var calls = 0; var reports = 0; var notice = new TextBlock();
            var failure = new IOException("Synthetic foreground read failure");
            Task Work() { calls++; return Task.FromException(failure); }
            var refresh = Activator.CreateInstance(type!, clock, (Func<bool>)(() => allow), (Func<Task>)Work, (Action<Exception>)(ex => { if (ReferenceEquals(ex, failure)) reports++; notice.Text = "No se pudo actualizar el armario"; }))!;
            clock.Now = clock.Now.AddDays(1);
            Task Tick() => (Task)type!.GetMethod("RefreshAsync")!.Invoke(refresh, null)!;
            AwaitToday(Tick()); Require(calls == 0 && reports == 0, "Editor/busy guard defers relevant work without consuming the date change");
            allow = true; AwaitToday(Tick());
            Require(calls == 1 && reports == 1 && notice.Text.Contains("No se pudo"), "Actual asynchronous failure reaches visible reporter and completes safely");
        });
        check("MainForegroundTicksGateRealTodayRefreshObserveFailureAndPreserveEditor", () =>
        {
            var refreshMethod = typeof(MainWindow).GetMethod("RefreshForegroundUsageAsync", BindingFlags.Instance | BindingFlags.NonPublic);
            Require(refreshMethod is not null, "Main foreground refresh must expose its observed Task boundary");
            var clock = new WearInsightsClock(); var identity = new FixWeatherIdentity();
            using var cache = new FileTodayWeatherStore(data);
            var weather = new TodayWeatherCoordinator(identity, cache, new TodaySmokeClient(), new TodaySmokeEnvironment { Online = false }, clock);
            DesktopTodayController? controller = null;
            TodayView Factory(WardrobeStore s, string p, TimeProvider c)
            {
                controller = new(new(s, identity.ReadProfile), weather, c);
                return new(controller, weather, new(new FakeDesktopLocation(), c), s, p, c);
            }
            var main = new MainWindow(data, secure, clock, Factory) { ShowActivated = false, ShowInTaskbar = false, Left = -20000, Top = -20000 };
            var unhandled = 0;
            DispatcherUnhandledExceptionEventHandler trap = (_, e) => { unhandled++; e.Handled = true; };
            Dispatcher.CurrentDispatcher.UnhandledException += trap;
            try
            {
                main.Show(); Pump(); AwaitToday(((TodayView)((ContentControl)main.FindName("TodayHost")).Content).EnterAsync()); var starts = 0;
                controller!.Changed += () => { if (controller.IsBusy) starts++; };
                var firstRow = MainRows(main)[0]; var initialReads = identity.Reads;
                Task Tick() => (Task)refreshMethod!.Invoke(main, null)!;
                for (var i = 0; i < 120; i++) { clock.Now = clock.Now.AddMinutes(1); AwaitToday(Tick()); }
                Require(starts == 0 && identity.Reads == initialReads && ReferenceEquals(firstRow, MainRows(main)[0]), "Real Main unchanged ticks do not reload rows, read weather profile or start shared Today/gaps");
                clock.Now = clock.Now.AddDays(1); AwaitToday(Tick());
                Require(starts == 1 && !ReferenceEquals(firstRow, MainRows(main)[0]), "Real local-day change reloads catalog and awaits exactly one shared Today/gap refresh");
                identity.Failure = new NotSupportedException("Synthetic asynchronous identity read failure");
                clock.Now = clock.Now.AddDays(1); AwaitToday(Tick()); Pump();
                Require(unhandled == 0 && ((TextBlock)main.FindName("NavigationStatus")).Text.Contains("No se pudo actualizar") && ((TextBlock)main.FindName("StatusText")).Text.Contains("No se pudo actualizar"), "Real Main observes unexpected asynchronous presentation failure and reports it without dispatcher escape");
                identity.Failure = null; AwaitToday(Tick());
                var today = (TodayView)((ContentControl)main.FindName("TodayHost")).Content;
                ((Button)today.FindName("QualityAction")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                Require(((Grid)main.FindName("EditorOverlay")).Visibility == Visibility.Visible, "Actual quality action opens editor for guard test");
                var editingRow = MainRows(main)[0]; clock.Now = clock.Now.AddDays(1); AwaitToday(Tick());
                Require(ReferenceEquals(editingRow, MainRows(main)[0]), "Relevant foreground change preserves the actual open editor and catalog rows");
                Invoke(main, "CloseEditorCore"); AwaitToday(Tick());
                Require(!ReferenceEquals(editingRow, MainRows(main)[0]), "Closing editor allows the deferred relevant catalog refresh");
            }
            finally { CloseWearWindow(main); AwaitToday(weather.DisposeAsync().AsTask()); Dispatcher.CurrentDispatcher.UnhandledException -= trap; }
        });
    }
}
internal sealed class FixWeatherIdentity : IWeatherIdentity
{
    public Guid Id { get; } = Guid.Parse("20000000-0000-0000-0000-000000000001");
    public int Reads { get; private set; }
    public Exception? Failure { get; set; }
    public Guid ReadProfile() => Failure is { } error ? throw error : Id;
    public Task<Guid?> ReadProfileIdAsync(CancellationToken ct)
    {
        Reads++;
        return Failure is { } error ? Task.FromException<Guid?>(error) : Task.FromResult<Guid?>(Id);
    }
}
