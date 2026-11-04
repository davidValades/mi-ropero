using System.Text.Json;
using Microsoft.Playwright;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task ForecastCalendarShowsFourDaysAndFutureEditorCannotRegisterWear()
    {
        await WithFourDayPage(async (page, context, host) =>
        {
            await page.GotoAsync(host.Url + "/outfits?view=calendar");
            var window = page.Locator("[data-four-day-suggestions][data-mode='calendar']");
            await Assertions.Expect(window.Locator("[data-forecast-day]")).ToHaveCountAsync(4);
            await Assertions.Expect(window.Locator(".forecast-weather").First).ToContainTextAsync("19° / 25°");
            var today = await page.EvaluateAsync<string>("new Date().toLocaleDateString('sv-SE')");
            var tomorrow = DateOnly.Parse(today).AddDays(1).ToString("yyyy-MM-dd");
            using var before = JsonDocument.Parse(await ReadHoyCatalog(page));
            if (await page.Locator($"[data-calendar-day='{tomorrow}']").CountAsync() == 0)
                await page.GetByRole(AriaRole.Button, new() { Name = "Mes siguiente", Exact = true }).ClickAsync();
            await page.Locator($"[data-calendar-day='{tomorrow}']").ClickAsync();
            await Assertions.Expect(window.Locator(".forecast-featured [data-forecast-day]")).ToHaveAttributeAsync("data-forecast-day", tomorrow);
            await Assertions.Expect(window.GetByRole(AriaRole.Button, new() { Name = "Me lo pongo hoy", Exact = true })).ToHaveCountAsync(0);
            await window.Locator(".forecast-featured .forecast-open").ClickAsync();
            var modal = page.Locator("#today-outfit-dialog");
            await Assertions.Expect(modal).ToBeVisibleAsync();
            await Assertions.Expect(modal.GetByRole(AriaRole.Button, new() { Name = "Me lo pongo hoy", Exact = true })).ToHaveCountAsync(0);
            await modal.GetByRole(AriaRole.Button, new() { Name = "Cerrar outfit", Exact = true }).ClickAsync();
            using var after = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Empty(after.RootElement.GetProperty("outbox").EnumerateArray());
            Assert.Equal(before.RootElement.GetProperty("state").GetProperty("outfits").GetRawText(), after.RootElement.GetProperty("state").GetProperty("outfits").GetRawText());
            Assert.Empty(after.RootElement.GetProperty("state").GetProperty("wearHistory").EnumerateArray());
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
            await page.Locator($"[data-calendar-day='{today}']").ClickAsync();
            Directory.CreateDirectory(Path.Combine(RepositoryRoot(), "artifacts", "four-day-proposals"));
            await page.ScreenshotAsync(new() { Path = Path.Combine(RepositoryRoot(), "artifacts", "four-day-proposals", "calendar-four-day-mobile.png"), FullPage = true });
        });
    }

    [Fact]
    public async Task CalendarWearIsUnsavedSelectiveAndUndoableWhileHomeShowsThreeSmallFutureCards()
    {
        await WithFourDayPage(async (page, context, host) =>
        {
            var home = page.Locator("[data-four-day-suggestions][data-mode='compact']");
            await Assertions.Expect(home.Locator("[data-forecast-day][data-compact='true']")).ToHaveCountAsync(3);
            // Initial suggestions may be replaced when the chosen area's forecast arrives.
            // Wait for that final view and let the locator assertion retry detached nodes.
            await Assertions.Expect(home.Locator(".forecast-weather").First).ToContainTextAsync("19° / 25°");
            await Assertions.Expect(home).ToHaveAttributeAsync("aria-busy", "false");
            await Assertions.Expect(home.Locator(".forecast-upcoming")).ToHaveCSSAsync("display", "grid");
            var boxes = await home.Locator("[data-forecast-day]").EvaluateAllAsync<double[][]>("els=>els.map(e=>{const r=e.getBoundingClientRect();return [r.x,r.y,r.width,r.height]})");
            Assert.All(boxes, b => Assert.InRange(b[3], 80, 300));
            Assert.True(boxes[0][0] < boxes[1][0] && boxes[1][0] < boxes[2][0]);
            Assert.InRange(Math.Abs(boxes[0][1]-boxes[2][1]), 0, 1);
            Directory.CreateDirectory(Path.Combine(RepositoryRoot(), "artifacts", "four-day-proposals"));
            await page.ScreenshotAsync(new() { Path = Path.Combine(RepositoryRoot(), "artifacts", "four-day-proposals", "home-future-mobile.png"), FullPage = true });
            await home.GetByRole(AriaRole.Link, new() { Name = "Calendario", Exact = false }).ClickAsync();
            var window = page.Locator("[data-four-day-suggestions][data-mode='calendar']");
            await Assertions.Expect(window.Locator("[data-forecast-day]")).ToHaveCountAsync(4);
            var selectedIds = await window.Locator(".forecast-featured [data-forecast-item]").EvaluateAllAsync<string[]>("els => els.map(e=>e.dataset.forecastItem).sort()");
            await context.SetOfflineAsync(true);
            await window.GetByRole(AriaRole.Button, new() { Name = "Me lo pongo hoy", Exact = true }).ClickAsync();
            await Assertions.Expect(window.GetByRole(AriaRole.Button, new() { Name = "Deshacer uso del outfit", Exact = true })).ToBeVisibleAsync();
            using var saved = JsonDocument.Parse(await ReadHoyCatalog(page));
            var state = saved.RootElement.GetProperty("state");
            Assert.Empty(state.GetProperty("outfits").EnumerateObject());
            Assert.Equal(selectedIds, state.GetProperty("wearHistory").EnumerateArray().Select(w => w.GetProperty("itemId").GetString()).Order());
            Assert.NotEqual(JsonValueKind.Null, state.GetProperty("garments").GetProperty(selectedIds.Single(id => id.StartsWith('T'))).GetProperty("laundry").ValueKind);
            Assert.Equal(JsonValueKind.Null, state.GetProperty("garments").GetProperty("W003").GetProperty("laundry").ValueKind);
            await window.GetByRole(AriaRole.Button, new() { Name = "Deshacer uso del outfit", Exact = true }).ClickAsync();
            await Assertions.Expect(window.GetByText("Solicitud de Deshacer guardada.", new() { Exact = false })).ToBeVisibleAsync();
            using var undone = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.DoesNotContain(undone.RootElement.GetProperty("state").GetProperty("wearHistory").EnumerateArray(), w => !w.GetProperty("isDeleted").GetBoolean());
        });
    }

    [Fact]
    public async Task CalendarRolloverSelectsNewTodayAndRetainsThreeCompactDays()
    {
        await WithFourDayPage(async (page, context, host) =>
        {
            await page.GotoAsync(host.Url + "/outfits?view=calendar");
            var window = page.Locator("[data-four-day-suggestions][data-mode='calendar']");
            await Assertions.Expect(window.Locator("[data-forecast-day]")).ToHaveCountAsync(4);
            var today = DateOnly.Parse(await page.EvaluateAsync<string>("new Date().toLocaleDateString('sv-SE')"));
            var tomorrow = today.AddDays(1).ToString("yyyy-MM-dd");
            await context.SetOfflineAsync(true);
            await page.Clock.SetFixedTimeAsync(today.AddDays(1).ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc));
            await page.EvaluateAsync("window.dispatchEvent(new Event('focus'))");
            await Assertions.Expect(page.Locator($"[data-calendar-day='{tomorrow}']")).ToHaveAttributeAsync("aria-pressed", "true");
            await Assertions.Expect(window.Locator(".forecast-featured [data-forecast-day]")).ToHaveAttributeAsync("data-forecast-day", tomorrow);
            await Assertions.Expect(window.Locator("[data-forecast-day][data-compact='true']")).ToHaveCountAsync(3);
        });
    }

    [Fact]
    public async Task HistoricalCalendarStillUpdatesItsForecastWindowAfterMidnight()
    {
        await WithFourDayPage(async (page, context, host) =>
        {
            await page.GotoAsync(host.Url + "/outfits?view=calendar");
            await Assertions.Expect(page.Locator("[data-forecast-day]")).ToHaveCountAsync(4);
            var day = DateOnly.Parse(await page.EvaluateAsync<string>("new Date().toLocaleDateString('sv-SE')"));
            if (day.Day == 1) await page.GetByRole(AriaRole.Button, new() { Name = "Mes anterior", Exact = true }).ClickAsync();
            await page.Locator($"[data-calendar-day='{day.AddDays(-1):yyyy-MM-dd}']").ClickAsync();
            await Assertions.Expect(page.Locator("[data-four-day-suggestions]")).ToHaveCountAsync(0);
            await context.SetOfflineAsync(true);
            await page.Clock.SetFixedTimeAsync(day.AddDays(1).ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc));
            await page.EvaluateAsync("window.dispatchEvent(new Event('focus'))");
            if (await page.Locator($"[data-calendar-day='{day.AddDays(4):yyyy-MM-dd}']").CountAsync() == 0)
                await page.GetByRole(AriaRole.Button, new() { Name = "Mes siguiente", Exact = true }).ClickAsync();
            await page.Locator($"[data-calendar-day='{day.AddDays(4):yyyy-MM-dd}']").ClickAsync();
            var window = page.Locator("[data-four-day-suggestions]");
            await Assertions.Expect(window.Locator("[data-forecast-day]")).ToHaveCountAsync(4);
            await Assertions.Expect(window.Locator(".forecast-featured [data-forecast-day]")).ToHaveAttributeAsync("data-forecast-day", day.AddDays(4).ToString("yyyy-MM-dd"));
        });
    }

    [Fact]
    public async Task CrossTabSignOutRemovesCalendarSuggestionsAndOpenEditor()
    {
        await WithFourDayPage(async (page, context, host) =>
        {
            await page.GotoAsync(host.Url + "/outfits?view=calendar");
            var window = page.Locator("[data-four-day-suggestions]");
            await Assertions.Expect(window.Locator("[data-forecast-day]")).ToHaveCountAsync(4);
            await window.Locator(".forecast-upcoming .forecast-open").First.ClickAsync();
            await Assertions.Expect(page.Locator("#today-outfit-dialog")).ToBeVisibleAsync();
            var other = await context.NewPageAsync(); await other.GotoAsync(host.Url);
            await other.EvaluateAsync("async()=> (await import('/js/wardrobe-indexeddb.js')).clearForSignOut()");
            await Assertions.Expect(page.Locator("#today-outfit-dialog")).ToHaveCountAsync(0);
            await Assertions.Expect(page.Locator("[data-four-day-suggestions]")).ToHaveCountAsync(0);
            await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Inicia sesión para ver tus outfits." })).ToBeVisibleAsync();
        });
    }

    private static async Task WithFourDayPage(Func<IPage, IBrowserContext, PublishedPwaHost, Task> test)
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            var console = new System.Collections.Concurrent.ConcurrentQueue<string>();
            var forecastRequests = new List<IRequest>();
            page.Console += (_, message) => console.Enqueue(message.Text);
            await context.RouteAsync("https://api.open-meteo.com/v1/forecast?**", async route =>
            {
                if (!route.Request.Url.Contains("forecast_days=4")) { await route.FallbackAsync(); return; }
                forecastRequests.Add(route.Request);
                var first = DateOnly.FromDateTime(DateTime.UtcNow);
                var dates = Enumerable.Range(0, 4).Select(first.AddDays).ToArray();
                var hours = dates.SelectMany(d => new[] { 6, 12, 19, 21 }.Select(h => new DateTimeOffset(d.ToDateTime(new TimeOnly(h, 0)), TimeSpan.Zero).ToUnixTimeSeconds())).ToArray();
                var body = JsonSerializer.Serialize(new
                {
                    latitude = 40.4, longitude = -3.7, timezone = "UTC", utc_offset_seconds = 0,
                    daily_units = new { time = "unixtime", temperature_2m_min = "°C", temperature_2m_max = "°C", precipitation_probability_max = "%", weather_code = "wmo code", wind_speed_10m_max = "km/h" },
                    daily = new { time = dates.Select(d => new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).ToUnixTimeSeconds()), temperature_2m_min = new[] { 19, 19, 19, 19 }, temperature_2m_max = new[] { 25, 25, 25, 25 }, precipitation_probability_max = new[] { 10, 70, 5, 20 }, weather_code = new[] { 1, 61, 1, 3 }, wind_speed_10m_max = new[] { 8, 20, 5, 12 } },
                    hourly_units = new { time = "unixtime", temperature_2m = "°C", apparent_temperature = "°C", weather_code = "wmo code", precipitation_probability = "%", wind_speed_10m = "km/h" },
                    hourly = new { time = hours, temperature_2m = hours.Select(_ => 22), apparent_temperature = hours.Select(_ => 22), weather_code = hours.Select(_ => 1), precipitation_probability = hours.Select(_ => 10), wind_speed_10m = hours.Select(_ => 8) }
                });
                await route.FulfillAsync(new() { ContentType = "application/json", Body = body, Headers = new Dictionary<string,string> { ["Access-Control-Allow-Origin"] = "*" } });
            });
            var catalog = FourDayOutfitServiceTests.Catalog() with { DeviceId = host.DeviceId };
            var json = JsonSerializer.Serialize(catalog, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            await page.EvaluateAsync("async json=>{const m=await import('/js/wardrobe-indexeddb.js'); await m.saveSnapshot(json,'[]');}", json);
            await page.ReloadAsync();
            await OpenWeatherDetails(page);
            await page.GetByRole(AriaRole.Button, new() { Name = "Usar mi ubicación", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Cerrar tiempo", Exact = false }).ClickAsync();
            try
            {
                await test(page, context, host);
                Assert.NotEmpty(forecastRequests);
                foreach (var request in forecastRequests)
                {
                    Assert.Contains("latitude=40.4", request.Url);
                    Assert.DoesNotContain(host.DeviceId.ToString(), request.Url);
                    Assert.DoesNotContain("T0", request.Url);
                    var headers = await request.AllHeadersAsync();
                    Assert.DoesNotContain(headers.Keys, key => key is "authorization" or "cookie" or "referer");
                }
            }
            catch (Exception error) { throw new Xunit.Sdk.XunitException(error + "\nForecast console: " + string.Join("\n", console)); }
        }, touch: true);
    }
}
