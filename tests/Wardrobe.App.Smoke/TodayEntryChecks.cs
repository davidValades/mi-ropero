using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Wardrobe.App;
using Wardrobe.App.Today;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Today;
using Wardrobe.Today;
using Wardrobe.Today.Models;

internal static partial class Program
{
    private static void RunTodayEntryChecks(bool ownership)
    {
        var root = Directory.CreateTempSubdirectory("wardrobe-today-entry-").FullName;
        var photos = Path.Combine(root, "photos"); Directory.CreateDirectory(photos);
        var store = new WardrobeStore(Path.Combine(root, "wardrobe.db")); store.Initialize();
        foreach (var item in new[] { TodayItem("T", "Camisa", ColorFamily.White), TodayItem("B", "Chino", ColorFamily.Beige), TodayItem("F", "Zapatos", ColorFamily.White) }) store.Save(item);
        store.SaveOutfit("Conjunto local", ["T", "B", "F"]);
        new DesktopPreferencesStore(root).Save(new(OutfitOccasion.Smart, PaletteIntent.Balanced));
        var identity = new TodaySmokeIdentity(); var client = new TodaySmokeClient(); var clock = new TodaySmokeClock();
        using var cache = new FileTodayWeatherStore(root);
        var weather = new TodayWeatherCoordinator(identity, cache, client, new TodaySmokeEnvironment(), clock);
        var uiThread = Environment.CurrentManagedThreadId;
        using var workerEntered = new ManualResetEventSlim(); using var workerRelease = new ManualResetEventSlim();
        var holdWorker = false;
        var catalog = new DesktopTodayCatalog(store, () =>
        {
            if (holdWorker && Environment.CurrentManagedThreadId != uiThread)
            { workerEntered.Set(); if (!workerRelease.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException("Entry barrier not released"); }
            return identity.Id;
        });
        var app = CreateSmokeApplication();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        using var controller = new DesktopTodayController(catalog, weather, clock);
        using var view = new TodayView(controller, weather, new(new FakeDesktopLocation(), clock), store, photos, clock);
        var window = new Window { Content = view, Width = 1100, Height = 760, Left = -10000, Top = -10000 };
        TaskCompletionSource<ForecastSnapshot>? first = null, second = null;
        ForecastSnapshot Forecast() => new(new(new(40.4, -3.7), "Madrid"), new(2026, 10, 7), "Europe/Madrid", clock.Now, 21, 21, 17, 23, 1, 5, 0);
        try
        {
            window.Show(); Pump();
            AwaitToday(weather.ChooseCityAsync(new("madrid", "Madrid", null, "España", new(40.4, -3.7)), default));
            AwaitToday(view.EnterAsync()); Require(controller.Proposals.Count > 0, "TodayEntryFixtureHasLocalProposals");
            clock.Now = clock.Now.AddMinutes(31);
            client.Pending = first = new();
            var entryA = view.EnterAsync(); Pump();
            Require(!entryA.IsCompleted, "TodayEntryWeatherRequestIsDeliberatelyUnresolved");
            if (!ownership)
            {
                var timer = System.Diagnostics.Stopwatch.StartNew();
                while (controller.IsBusy && timer.Elapsed < TimeSpan.FromSeconds(5)) { Pump(); Thread.Sleep(10); }
                Require(((Panel)view.FindName("IdeaCards")).Visibility == Visibility.Visible && controller.Proposals.Count > 0 &&
                    controller.TryOpenProposal(controller.Proposals[0].Key) is not null && !entryA.IsCompleted,
                    "TodayLocalIdeasRemainUsableWhileWeatherIsStillPending");
                Require(!Descendants<PhotoBatch>(view).Single().IsLoading,
                    "TodaySkeletonDoesNotWaitForRemoteWeather");
                first.SetResult(Forecast()); AwaitToday(entryA);
            }
            else
            {
                view.Suspend(); identity.Id = Guid.NewGuid();
                var record = cache.ReadAsync(identity.Id, default).GetAwaiter().GetResult();
                AwaitToday(cache.ChangeSelectionAsync(identity.Id, record.Generation, new(WeatherLocationMode.Manual, new(new(40.4, -3.7), "Madrid")), default));
                client.Pending = second = new(); holdWorker = true;
                var entryB = view.EnterAsync(); Pump();
                Require(Descendants<PhotoBatch>(view).Single().IsLoading,
                    "TodaySkeletonWaitsForItsLocalIdeasBeforeRevealingTheView");
                first.SetResult(Forecast()); AwaitToday(entryA);
                Require(((Panel)view.FindName("IdeaCards")).Visibility == Visibility.Hidden && !entryB.IsCompleted,
                    "SupersededTodayEntryCannotRevealTheCurrentVisitsUnvalidatedCards");
                workerRelease.Set(); holdWorker = false; second.SetResult(Forecast()); AwaitToday(entryB);
                Require(controller.Proposals.Count > 0 && ((Panel)view.FindName("IdeaCards")).Visibility == Visibility.Visible,
                    "CurrentTodayEntryPublishesAfterItsOwnValidation");
            }
        }
        finally
        {
            workerRelease.Set(); first?.TrySetResult(Forecast()); second?.TrySetResult(Forecast());
            window.Close(); view.Dispose(); AwaitToday(weather.DisposeAsync().AsTask()); app.Shutdown();
        }
        Console.WriteLine("PASS: Today entry " + (ownership ? "ownership" : "local-first weather") + " checks.");
    }
}
