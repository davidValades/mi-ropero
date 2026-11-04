using Wardrobe.Today;
using Wardrobe.Web.Today;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class ForecastWindowCacheTests
{
    private static readonly DateOnly Day = new(2026, 11, 4);
    private static readonly DateTimeOffset Now = new(2026, 11, 4, 9, 0, 0, TimeSpan.Zero);
    private static TodayWeatherRecord Location() => new(1, Guid.NewGuid(), 1,
        new(WeatherLocationMode.Manual, new(new(40.4, -3.7), "Madrid")), null);

    [Fact]
    public async Task MissingLocationDoesNotSendWeatherOrIdentityAnywhere()
    {
        var client = new Client(); var browser = new TodayBrowser();
        var service = new FourDayOutfitService(client, browser, new TodayClock { Now = Now });
        var result = await service.LoadForecastAsync(Location() with { Selection = WeatherSelection.None }, Day, default);
        Assert.Empty(result.Days); Assert.Equal(0, client.Calls); Assert.Equal(0, browser.PositionCalls);
    }

    [Fact]
    public async Task FreshWindowIsReusedButAnotherDeviceOrAreaRequiresNewForecast()
    {
        var client = new Client(); var service = new FourDayOutfitService(client, new TodayBrowser(), new TodayClock { Now = Now });
        var record = Location();
        Assert.Equal(4, (await service.LoadForecastAsync(record, Day, default)).Days.Count);
        await service.LoadForecastAsync(record, Day, default);
        Assert.Equal(1, client.Calls);
        await service.LoadForecastAsync(record with { DeviceId = Guid.NewGuid() }, Day, default);
        Assert.Equal(2, client.Calls);
        var next = record with { Generation = 2, Selection = new(WeatherLocationMode.Manual, new(new(41.4, 2.2), "Barcelona")) };
        var result = await service.LoadForecastAsync(next, Day, default);
        Assert.Equal(3, client.Calls);
        Assert.All(result.Days, f => Assert.Equal(next.Selection.Area, f.Area));
    }

    [Fact]
    public async Task OfflineWindowUsesValidSessionCacheAndMarksItSaved()
    {
        var client = new Client(); var browser = new TodayBrowser();
        var service = new FourDayOutfitService(client, browser, new TodayClock { Now = Now }); var record = Location();
        await service.LoadForecastAsync(record, Day, default); browser.Online = false;
        var result = await service.LoadForecastAsync(record, Day, default);
        Assert.True(result.IsSaved); Assert.Equal(4, result.Days.Count); Assert.Equal(1, client.Calls);
    }

    [Fact]
    public async Task ExpiredCacheIsNotUsedAsCurrentWeatherAfterTwentyFourHours()
    {
        var client = new Client(); var browser = new TodayBrowser(); var clock = new TodayClock { Now = Now };
        var service = new FourDayOutfitService(client, browser, clock); var record = Location();
        await service.LoadForecastAsync(record, Day, default); browser.Online = false; clock.Now = Now.AddHours(24);
        Assert.Empty((await service.LoadForecastAsync(record, Day, default)).Days);
    }

    [Fact]
    public async Task NetworkFailureDoesNotReuseAnotherLocationsCachedWindow()
    {
        var client = new Client(); var service = new FourDayOutfitService(client, new TodayBrowser(), new TodayClock { Now = Now });
        var record = Location(); await service.LoadForecastAsync(record, Day, default); client.Fail = true;
        var next = record with { Generation = 2, Selection = new(WeatherLocationMode.Manual, new(new(41.4, 2.2), "Barcelona")) };
        Assert.Empty((await service.LoadForecastAsync(next, Day, default)).Days);
    }

    [Fact]
    public async Task FreshDownloadTimestampIsValidatedAfterTheNetworkRequest()
    {
        var client = new Client(); var clock = new TodayClock { Now = Now };
        client.BeforeReturn = () => { clock.Now = Now.AddSeconds(2); client.DownloadedAt = clock.Now; };
        var service = new FourDayOutfitService(client, new TodayBrowser(), clock);
        var result = await service.LoadForecastAsync(Location(), Day, default);
        Assert.Equal(4, result.Days.Count);
        Assert.All(result.Days, f => Assert.Equal(clock.Now, f.DownloadedAtUtc));
    }

    [Fact]
    public async Task MidnightKeepsThreeOverlappingForecastsOffline()
    {
        var browser = new TodayBrowser(); var clock = new TodayClock { Now = Now };
        var service = new FourDayOutfitService(new Client(), browser, clock); var record = Location();
        await service.LoadForecastAsync(record, Day, default); browser.Online = false; clock.Now = Now.AddHours(18);
        var result = await service.LoadForecastAsync(record, Day.AddDays(1), default);
        Assert.Equal(Enumerable.Range(1, 3).Select(Day.AddDays), result.Days.Select(f => f.Day));
        Assert.True(result.IsSaved);
    }

    private sealed class Client : IForecastWindowClient
    {
        public int Calls; public bool Fail; public Action? BeforeReturn; public DateTimeOffset DownloadedAt = Now;
        public Task<IReadOnlyList<ForecastSnapshot>> GetFourDayForecastAsync(WeatherArea area, CancellationToken cancellationToken)
        {
            Calls++; if (Fail) throw new HttpRequestException();
            BeforeReturn?.Invoke();
            return Task.FromResult<IReadOnlyList<ForecastSnapshot>>(Enumerable.Range(0, 4).Select(i =>
                new ForecastSnapshot(area, Day.AddDays(i), "Europe/Madrid", DownloadedAt, null, null, 10, 18, null, null, 10)).ToArray());
        }
    }
}
