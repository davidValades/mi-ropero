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
    private static void RunTodayWeatherReviewSandbox(int finding)
    {
        var root = Directory.CreateTempSubdirectory("wardrobe-today-review-").FullName; var photos = Path.Combine(root, "photos"); Directory.CreateDirectory(photos);
        var store = new WardrobeStore(Path.Combine(root, "wardrobe.db")); store.Initialize();
        var identity = new TodaySmokeIdentity(); var client = new ReviewCitiesClient(); var clock = new TodaySmokeClock();
        using var cache = new FileTodayWeatherStore(root);
        var weather = new TodayWeatherCoordinator(identity, cache, client, new TodaySmokeEnvironment(), clock);
        var app = new Wardrobe.App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown }; app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        using var controller = new DesktopTodayController(new(store, () => identity.Id), weather, clock);
        var view = new TodayView(controller, weather, new(new FakeDesktopLocation(), clock), store, photos, clock);
        var window = new Window { Content = view, Width = 760, Height = 600, Left = -10000, Top = -10000 }; window.Show(); Pump();
        Exception? escaped = null;
        app.DispatcherUnhandledException += (_, args) => { escaped = args.Exception; args.Handled = true; };
        try
        {
            AwaitToday(weather.ChooseCityAsync(new("a", "Madrid", null, "ES", new(40.4, -3.7)), default));
            if (finding == 3)
            {
                var old = client.PendingForecast = new TaskCompletionSource<ForecastSnapshot>();
                Descendants<Button>(view).Single(b => b.Content as string == "Actualizar tiempo").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(weather.Display.IsBusy, "Delayed native refresh is genuinely pending");
                var forget = Descendants<Button>(view).Single(b => b.Content as string == "Olvidar zona"); Require(forget.IsEnabled, "Forget action is enabled while fetching");
                forget.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                Require(weather.Display.Selection.Mode == WeatherLocationMode.None && (cache.ReadAsync(identity.Id, default).GetAwaiter().GetResult()).Selection.Mode == WeatherLocationMode.None,
                    "Enabled Forget supersedes a pending request and durably removes the zone");
                old.SetResult(ReviewCitiesClient.Forecast(new(new(40.4, -3.7), "Old"), 26)); Pump();
                Require(weather.Display.Forecast is null && !weather.Display.IsBusy, "Late response cannot restore forgotten native zone");
                client.PendingForecast = null; AwaitToday(view.EnterAsync());
                AwaitToday(weather.ChooseCityAsync(new("a", "Madrid", null, "ES", new(40.4, -3.7)), default));
                ((TextBox)view.FindName("CityQuery")).Text = "Madrid"; ((Button)view.FindName("SearchCityButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                var nextCity = Descendants<Button>((Panel)view.FindName("CityResults")).Single();
                var first = client.PendingForecast = new TaskCompletionSource<ForecastSnapshot>();
                Descendants<Button>(view).Single(b => b.Content as string == "Actualizar tiempo").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(nextCity.IsEnabled, "Existing city results remain enabled during refresh");
                var second = client.PendingForecast = new TaskCompletionSource<ForecastSnapshot>(); nextCity.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                Require(weather.Display.Selection.Area?.Cell == new GeoCell(43.3, -2.9), "Enabled new city supersedes the active forecast");
                first.SetResult(ReviewCitiesClient.Forecast(new(new(40.4, -3.7), "Old"), 26)); Pump();
                var calls = client.ForecastCalls;
                Descendants<Button>(view).Single(b => b.Content as string == "Actualizar tiempo").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                Require(weather.Display.IsBusy && client.ForecastCalls == calls, "Old finally cannot unlock a newer pending native action or start an unintended extra query");
                second.SetResult(ReviewCitiesClient.Forecast(new(new(43.3, -2.9), "Bilbao · ES"))); Pump();
                Require(weather.Display.Forecast?.Area.Cell == new GeoCell(43.3, -2.9) && !weather.Display.IsBusy, "Old action cannot replace or finalize a newer city action");
            }
            else if (finding == 4)
            {
                using var cancellation = new CancellationTokenSource();
                var task = controller.RefreshAsync(OutfitOccasion.Daily, cancellation.Token); Require(controller.IsBusy, "Native analysis is genuinely pending before cancellation");
                cancellation.Cancel(); AwaitToday(task);
                Require(!controller.IsBusy && controller.Proposals.Count == 0, "Cancelling native analysis without closing clears busy and retains no stale ideas");
                AwaitToday(controller.RefreshAsync(OutfitOccasion.Daily, default)); Require(!controller.IsBusy, "Native analysis can retry after cancellation");
            }
            else if (finding == 5)
            {
                foreach (var error in new Exception[] { new TaskCanceledException("Synthetic provider timeout"), new System.Text.Json.JsonException("Synthetic malformed JSON"), new KeyNotFoundException("Synthetic missing city field") })
                {
                    escaped = null; client.CityError = error; ((TextBox)view.FindName("CityQuery")).Text = "Madrid";
                    ((Button)view.FindName("SearchCityButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                    Require(escaped is null, "City provider failure never escapes native async event: " + error.GetType().Name);
                    Require(!string.IsNullOrWhiteSpace(((TextBlock)view.FindName("WeatherStatus")).Text) && ((Button)view.FindName("SearchCityButton")).IsEnabled,
                        "City provider failure remains visible and allows retry");
                    client.CityError = null; ((Button)view.FindName("SearchCityButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                    Require(Descendants<Button>((Panel)view.FindName("CityResults")).Any(), "Retry renders real selectable city results");
                }
            }
            Console.WriteLine("PASS: Native weather review finding " + finding);
        }
        finally { view.Dispose(); window.Close(); AwaitToday(weather.DisposeAsync().AsTask()); app.Shutdown(); }
    }
}
internal sealed class ReviewCitiesClient : IWeatherClient
{
    public Exception? CityError;
    public TaskCompletionSource<ForecastSnapshot>? PendingForecast;
    public int ForecastCalls;
    public static ForecastSnapshot Forecast(WeatherArea area, double temperature = 21) => new(area, new(2026, 10, 7), "Europe/Madrid", DateTimeOffset.Parse("2026-10-07T10:00:00Z"), temperature, temperature, 17, 26, 1, 5, 0);
    public Task<ForecastSnapshot> GetForecastAsync(WeatherArea area, CancellationToken ct) { ForecastCalls++; return PendingForecast?.Task ?? Task.FromResult(Forecast(area)); }
    public Task<IReadOnlyList<CityChoice>> SearchCitiesAsync(string query, CancellationToken ct) => CityError is not null ? Task.FromException<IReadOnlyList<CityChoice>>(CityError) :
        Task.FromResult<IReadOnlyList<CityChoice>>([new("b", "Bilbao", null, "ES", new(43.3, -2.9))]);
}
