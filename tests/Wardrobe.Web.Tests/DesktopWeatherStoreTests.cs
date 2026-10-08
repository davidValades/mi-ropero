using Wardrobe.Persistence.Today;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class DesktopWeatherStoreTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("wardrobe-weather-files-").FullName;
    private readonly Guid _profile = Guid.NewGuid();
    private static WeatherSelection Selection(double latitude = 40.4) => new(WeatherLocationMode.Manual, new(new(latitude, -3.7), "City"));

    [Fact]
    public async Task ForgetCasCannotRestoreOlderSelection()
    {
        using var store = new FileTodayWeatherStore(_root); var first = await store.ReadAsync(_profile, default);
        var selected = await store.ChangeSelectionAsync(_profile, first.Generation, Selection(), default);
        var forgotten = await store.ForgetAsync(_profile, selected!.Generation, default);
        Assert.NotNull(forgotten); Assert.Equal(WeatherLocationMode.None, forgotten!.Selection.Mode);
        Assert.Null(await store.ChangeSelectionAsync(_profile, selected.Generation, Selection(41), default));
        Assert.Equal(WeatherLocationMode.None, (await store.ReadAsync(_profile, default)).Selection.Mode);
    }

    [Fact]
    public async Task CorruptCacheDoesNotBlockCatalog()
    {
        File.WriteAllText(Path.Combine(_root, "today-weather.json"), "{broken");
        using var store = new FileTodayWeatherStore(_root);
        var value = await store.ReadAsync(_profile, default);
        Assert.Equal(WeatherLocationMode.None, value.Selection.Mode); Assert.Null(value.Forecast);
        Assert.Equal("{broken", File.ReadAllText(Path.Combine(_root, "today-weather.json")));
        Assert.False(File.Exists(Path.Combine(_root, "wardrobe.db")));
    }

    [Fact]
    public async Task ForecastAndSelectionPersistForOnlyTheMatchingProfile()
    {
        using (var store = new FileTodayWeatherStore(_root))
        {
            var record = await store.ReadAsync(_profile, default);
            var selected = await store.ChangeSelectionAsync(_profile, record.Generation, Selection(), default);
            var forecast = new ForecastSnapshot(Selection().Area!, new(2026, 10, 5), "Europe/Madrid", new TodayClock().Now, 21, 20, 13, 25, 0, 10, 20);
            Assert.True(await store.TrySaveForecastAsync(_profile, selected!.Generation, Selection(), forecast, default));
        }
        using var reopened = new FileTodayWeatherStore(_root);
        Assert.Equal(21, (await reopened.ReadAsync(_profile, default)).Forecast!.TemperatureC);
        var other = await reopened.ReadAsync(Guid.NewGuid(), default);
        Assert.Null(other.Forecast); Assert.Equal(WeatherLocationMode.None, other.Selection.Mode);
    }

    [Fact]
    public void AnonymousIdentitySurvivesReopenWithoutCreatingCredential()
    {
        var first = new LocalWeatherProfileStore(_root).Read();
        Assert.NotEqual(Guid.Empty, first); Assert.Equal(first, new LocalWeatherProfileStore(_root).Read());
        Assert.False(File.Exists(Path.Combine(_root, "desktop-token.bin")));
    }

    [Fact]
    public async Task LockedDestinationPreservesPriorWeatherAndEmitsNoInvalidation()
    {
        using var store = new FileTodayWeatherStore(_root); using var reader = new FileTodayWeatherStore(_root);
        var initial = await store.ReadAsync(_profile, default);
        var prior = await store.ChangeSelectionAsync(_profile, initial.Generation, Selection(), default);
        var events = 0; reader.Invalidated += () => events++;
        var file = Path.Combine(_root, "today-weather.json"); var bytes = File.ReadAllBytes(file);
        using (var locked = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var error = await Record.ExceptionAsync(() => store.ChangeSelectionAsync(_profile, prior!.Generation, Selection(41), default));
            Assert.True(error is IOException or UnauthorizedAccessException);
        }
        Assert.Equal(bytes, File.ReadAllBytes(file)); Assert.Equal(0, events);
        Assert.Equal(prior, await reader.ReadAsync(_profile, default));
    }

    [Fact]
    public async Task OtherReaderInvalidatesAfterDurableCasButWriterDoesNotInvalidateItself()
    {
        using var writer = new FileTodayWeatherStore(_root); using var reader = new FileTodayWeatherStore(_root);
        var ownEvents = 0; var externalEvents = 0;
        writer.Invalidated += () => ownEvents++;
        reader.Invalidated += () => { Assert.True(File.Exists(Path.Combine(_root, "today-weather.json"))); externalEvents++; };
        var initial = await writer.ReadAsync(_profile, default);
        Assert.NotNull(await writer.ChangeSelectionAsync(_profile, initial.Generation, Selection(), default));
        Assert.Equal(0, ownEvents); Assert.Equal(1, externalEvents);
        Assert.Null(await writer.ChangeSelectionAsync(_profile, initial.Generation, Selection(41), default));
        Assert.Equal(1, externalEvents);
    }

    public void Dispose() => Directory.Delete(_root, true);
}
