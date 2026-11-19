using System.Text.Json;
using Microsoft.Playwright;
using Wardrobe.Web.Offline;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Web.Tests;
public sealed partial class PublishedPwaOfflineTests
{
    [Fact] public async Task HoySuggestedOutfitAllowsEveryPieceAndVoluntaryLocks()
    {
        await WithHoyPage(async (page, context, host, requests) => {
            await page.Locator("[data-today-outfit]").First.ClickAsync();
            var dialog = page.Locator("#today-outfit-dialog");
            await dialog.WaitForAsync();
            var occupied = dialog.Locator(".editor-piece[data-garment-id]:not([data-garment-id=''])");
            await Assertions.Expect(occupied.Locator(".piece-photo-button")).ToHaveCountAsync(await occupied.CountAsync());
            var top = dialog.Locator("[data-slot='Tops']");
            await top.Locator(".piece-photo-button").ClickAsync();
            await dialog.Locator(".piece-picker").WaitForAsync();
            await top.GetByRole(AriaRole.Button,new(){Name="Fijar parte de arriba",Exact=true}).ClickAsync();
            await Assertions.Expect(dialog.Locator(".piece-picker")).ToHaveCountAsync(0);
            await Assertions.Expect(top.Locator(".piece-photo-button")).ToHaveCountAsync(0);
            await page.EvaluateAsync("window.dispatchEvent(new Event('focus'))");
            await top.GetByRole(AriaRole.Button,new(){Name="Desfijar parte de arriba",Exact=true}).ClickAsync();
            await Assertions.Expect(top.Locator(".piece-photo-button")).ToHaveCountAsync(1);
            await top.Locator("[data-select-change]").ClickAsync();
            await Assertions.Expect(top.Locator("[data-select-change]")).ToHaveAttributeAsync("aria-pressed","true");
            Assert.Empty(requests);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HoyRemembersLocationAcrossVisitsAndReloadsUntilExplicitlyUpdated(bool webkit)
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            await OpenWeatherDetails(page);
            await page.GetByRole(AriaRole.Button, new() { Name = "Usar mi ubicación", Exact = true }).ClickAsync();
            await page.GetByText("Previsión de hoy", new() { Exact = true }).WaitForAsync();
            Assert.Equal(1, await page.EvaluateAsync<int>("window.hoyPositionCalls || 0"));
            await page.GetByRole(AriaRole.Button, new() { Name = "Cerrar tiempo", Exact = true }).ClickAsync();

            await page.GetByRole(AriaRole.Link, new() { Name = "Armario", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Elige con calma.", Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Inicio", Exact = true }).ClickAsync();
            await OpenWeatherDetails(page);
            await page.GetByText("Previsión de hoy", new() { Exact = true }).WaitForAsync();
            Assert.Equal(1, await page.EvaluateAsync<int>("window.hoyPositionCalls || 0"));

            await page.ReloadAsync();
            await OpenWeatherDetails(page);
            await page.GetByText("Previsión de hoy", new() { Exact = true }).WaitForAsync();
            Assert.Equal(0, await page.EvaluateAsync<int>("window.hoyPositionCalls || 0"));
            var beforeRefresh = requests.Count(request => request.Url.Contains("forecast_days=1"));
            await page.GetByRole(AriaRole.Button, new() { Name = "Actualizar tiempo", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Actualizar ubicación", Exact = true })).ToBeEnabledAsync();
            Assert.Equal(0, await page.EvaluateAsync<int>("window.hoyPositionCalls || 0"));
            Assert.Equal(beforeRefresh + 1, requests.Count(request => request.Url.Contains("forecast_days=1")));

            await page.GetByRole(AriaRole.Button, new() { Name = "Actualizar ubicación", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Actualizar ubicación", Exact = true })).ToBeEnabledAsync();
            Assert.Equal(1, await page.EvaluateAsync<int>("window.hoyPositionCalls || 0"));
        }, touch: true, webkit: webkit);
    }

    [Fact] public async Task HoyAutomaticDisclosureIsVisibleBeforeConsentAndAfterActivation()
    {
        await WithHoyPage(async (page, context, host, requests) => {
            await OpenWeatherDetails(page);
            await Assertions.Expect(page.GetByText("Guardaremos tu zona aproximada para las próximas visitas. Si te desplazas, puedes actualizarla aquí.", new() { Exact = true })).ToBeVisibleAsync();
            Assert.Empty(requests); Assert.Equal(0, await page.EvaluateAsync<int>("window.hoyPositionCalls || 0"));
            await page.GetByRole(AriaRole.Button, new() { Name = "Usar mi ubicación", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByText("Zona guardada · actualízala si te desplazas.", new() { Exact = true })).ToBeVisibleAsync();
            await page.GetByText("Previsión de hoy", new() { Exact = true }).WaitForAsync();
        });
    }
    [Fact] public async Task HoyForegroundUpdatesDayAndRejectsYesterdayWithoutAnotherLocationOrRequest()
    {
        await WithHoyPage(async (page, context, host, requests) => {
            await OpenWeatherDetails(page);
            await page.GetByRole(AriaRole.Button, new() { Name = "Usar mi ubicación", Exact = true }).ClickAsync();
            await page.GetByText("Previsión de hoy", new() { Exact = true }).WaitForAsync();
            var before = await ReadHoyCatalog(page);
            var next = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1);
            await page.EvaluateAsync("""day=>{const original=Intl.DateTimeFormat.prototype.formatToParts;Intl.DateTimeFormat.prototype.formatToParts=function(value){return original.call(this,value).map(p=>({...p,value:p.type==='year'?day.slice(0,4):p.type==='month'?day.slice(5,7):p.type==='day'?day.slice(8,10):p.value}));};window.dispatchEvent(new Event('focus'));}""", next.ToString("yyyy-MM-dd"));
            await page.GetByText("Previsión antigua · no usada para el clima actual", new() { Exact = true }).WaitForAsync();
            await Assertions.Expect(page.Locator(".today-heading .eyebrow")).ToHaveTextAsync(next.ToString("dddd, d MMMM", System.Globalization.CultureInfo.GetCultureInfo("es-ES")));
            Assert.Single(requests, request => request.Url.Contains("forecast_days=1")); Assert.Equal(1, await page.EvaluateAsync<int>("window.hoyPositionCalls || 0"));
            Assert.Equal(before, await ReadHoyCatalog(page));
        });
    }
    [Fact] public async Task HoyGuestDoesNotRequestWeather()
    {
        await WithHoyPage(async (page, context, host, requests) => {
            await page.GotoAsync(host.Url);
            await page.GetByRole(AriaRole.Heading, new() { Name = "Tu armario, también fuera de casa." }).WaitForAsync();
            Assert.Empty(requests);
            Assert.Equal(0, await page.Locator("[data-today-dashboard]").CountAsync());
        }, trusted: false);
    }
    [Fact] public async Task HoyRendersLocalBeforeSlowSync()
    {
        await WithHoyPage(async (page, context, host, requests) => {
            await page.Locator("[data-today-outfit]").First.WaitForAsync();
            Assert.InRange(await page.Locator("[data-today-outfit]").CountAsync(), 1, 3);
            Assert.Empty(requests);
            Assert.Equal(0, await page.EvaluateAsync<int>("window.hoyPositionCalls || 0"));
        }, slowSync: true);
    }
    [Fact] public async Task HoyCityMustBeExplicitlySelected()
    {
        await WithHoyPage(async (page, context, host, requests) => {
            await OpenWeatherDetails(page);
            await page.GetByRole(AriaRole.Button, new() { Name = "Elegir ciudad", Exact = true }).ClickAsync();
            await page.GetByLabel("Ciudad").FillAsync("Madrid");
            Assert.Empty(requests);
            await page.GetByRole(AriaRole.Button, new() { Name = "Buscar ciudad", Exact = true }).ClickAsync();
            await page.Locator("[data-city-choice]").First.WaitForAsync();
            Assert.Equal(2, await page.Locator("[data-city-choice]").CountAsync());
            Assert.DoesNotContain(requests, r => r.Url.Contains("/v1/forecast"));
            await page.Locator("[data-city-choice]").First.ClickAsync();
            await page.GetByText("Previsión de hoy", new() { Exact = true }).WaitForAsync();
            Assert.Single(requests, r => r.Url.Contains("/v1/forecast") && r.Url.Contains("forecast_days=1"));
            await page.GetByRole(AriaRole.Button, new() { Name = "Olvidar zona", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Usar mi ubicación", Exact = true }).WaitForAsync();
        });
    }
    [Fact] public async Task HoyWeatherFetchNeverLeaksPrivateData()
    {
        await WithHoyPage(async (page, context, host, requests) => {
            await OpenWeatherDetails(page);
            var before = await ReadHoyCatalog(page);
            await page.GetByRole(AriaRole.Button, new() { Name = "Usar mi ubicación", Exact = true }).ClickAsync();
            await page.GetByText("Previsión de hoy", new() { Exact = true }).WaitForAsync();
            var request = Assert.Single(requests, r => r.Url.Contains("forecast_days=1"));
            Assert.Contains("latitude=40.4", request.Url); Assert.Contains("longitude=-3.7", request.Url);
            Assert.DoesNotContain("40.416", request.Url);
            Assert.DoesNotContain("W001", request.Url); Assert.DoesNotContain(host.DeviceId.ToString(), request.Url);
            var headers = await request.AllHeadersAsync();
            Assert.DoesNotContain(headers.Keys, key => key is "authorization" or "cookie" or "referer");
            Assert.Equal(before, await ReadHoyCatalog(page));
            await CaptureToday(page,"hoy-weather");
            var other = await context.NewPageAsync(); await other.GotoAsync(host.Url);
            await other.EvaluateAsync("async()=> (await import('/js/wardrobe-indexeddb.js')).clearForSignOut()");
            await page.GetByRole(AriaRole.Heading, new() { Name = "Tu armario, también fuera de casa." }).WaitForAsync();
            Assert.Equal(0, await page.Locator("[data-today-outfit]").CountAsync());
        });
    }
    [Fact] public async Task HoyIdeasOpenExactEditorAndSaveOffline()
    {
        await WithHoyPage(async (page, context, host, requests) => {
            var card = page.Locator("[data-today-outfit]").First;
            await card.WaitForAsync(); var ids = (await card.GetAttributeAsync("data-item-ids"))!.Split('|').Order().ToArray();
            var before = await ReadHoyCatalog(page);
            await card.ClickAsync(); var dialog = page.Locator("#today-outfit-dialog");
            await dialog.WaitForAsync();
            Assert.Equal(ids, (await dialog.Locator("[data-outfit-preview] [data-garment-id]").EvaluateAllAsync<string[]>("els=>els.map(e=>e.dataset.garmentId).filter(Boolean)")).Order());
            await dialog.GetByLabel("Nombre del outfit").FillAsync("Hoy sin conexión");
            await page.Keyboard.PressAsync("Escape");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Seguir editando", Exact = true }).ClickAsync();
            Assert.Equal("Hoy sin conexión", await dialog.GetByLabel("Nombre del outfit").InputValueAsync());
            Assert.Equal(before, await ReadHoyCatalog(page));
            await context.SetOfflineAsync(true);
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true }).ClickAsync();
            await dialog.GetByText("Outfit guardado", new() { Exact = false }).WaitForAsync();
            using var persisted = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Equal(2, persisted.RootElement.GetProperty("state").GetProperty("outfits").EnumerateObject().Count());
            Assert.Equal("Mi conjunto", persisted.RootElement.GetProperty("state").GetProperty("outfits").GetProperty("O001").GetProperty("name").GetString());
            Assert.Single(persisted.RootElement.GetProperty("outbox").EnumerateArray());
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Cerrar outfit", Exact = true }).ClickAsync();
            await Assertions.Expect(dialog).ToHaveCountAsync(0);
            await Assertions.Expect(page.Locator("[data-today-outfit]").First).ToBeFocusedAsync();
            Assert.StartsWith("today-idea-", await page.EvaluateAsync<string>("document.activeElement.id"));
        });
    }
    private static Task<string> ReadHoyCatalog(IPage page) => page.EvaluateAsync<string>("async()=> (await import('/js/wardrobe-indexeddb.js')).read()");
    private static async Task WithHoyPage(Func<IPage, IBrowserContext, PublishedPwaHost, List<IRequest>, Task> test, bool trusted = true, bool slowSync = false, bool touch = false, bool webkit = false)
    {
        await using var host = await PublishedPwaHost.StartAsync();
        using var playwright = await Playwright.CreateAsync(); await using var browser = await (webkit ? playwright.Webkit : playwright.Chromium).LaunchAsync(new() { Headless = true });
        await using var context = await browser.NewContextAsync(new() { ServiceWorkers = ServiceWorkerPolicy.Block, ViewportSize = new() { Width = 390, Height = 844 }, HasTouch = touch, IsMobile = touch });
        // The trusted local fixture represents this host's signed-in device, too.
        // Otherwise optional catalog requests return 401 instead of the intended sync outage.
        if (trusted) await context.AddCookiesAsync([new Cookie { Name = "mi_ropero_session", Value = host.SessionToken, Url = host.Url }]);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new List<IRequest>();
        await context.RouteAsync("**/api/sync/**", async route => { if (slowSync) await release.Task; await route.FulfillAsync(new() { Status = 503, Body = "Unavailable" }); });
        await context.RouteAsync("https://*.open-meteo.com/**", async route => {
            requests.Add(route.Request);
            var day = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd");
            var body = route.Request.Url.Contains("geocoding-api")
                ? """{"results":[{"id":1,"name":"Madrid","admin1":"Madrid","country":"España","latitude":40.4168,"longitude":-3.7038},{"id":2,"name":"Madrid","admin1":"Iowa","country":"Estados Unidos","latitude":41.8764,"longitude":-93.8233}]}"""
                : $$$"""{"latitude":40.4,"longitude":-3.7,"timezone":"UTC","current_units":{"temperature_2m":"°C","apparent_temperature":"°C","wind_speed_10m":"km/h","weather_code":"wmo code"},"current":{"time":"{{{day}}}T12:00","temperature_2m":21,"apparent_temperature":20,"wind_speed_10m":12,"weather_code":1},"daily_units":{"temperature_2m_min":"°C","temperature_2m_max":"°C","precipitation_probability_max":"%"},"daily":{"time":["{{{day}}}"],"temperature_2m_min":[13],"temperature_2m_max":[24],"precipitation_probability_max":[65]}}""";
            await route.FulfillAsync(new() { ContentType = "application/json", Body = body, Headers = new Dictionary<string,string> { ["Access-Control-Allow-Origin"] = "*" } });
        });
        await context.AddInitScriptAsync("navigator.geolocation.getCurrentPosition = success => { window.hoyPositionCalls=(window.hoyPositionCalls||0)+1; success({coords:{latitude:40.4168,longitude:-3.7038}}); }");
        var page = await context.NewPageAsync(); page.SetDefaultTimeout(6000);
        var startupDiagnostics = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var healthStatus = "not completed";
        page.Console += (_, message) => { if (message.Type == "error") startupDiagnostics.Enqueue("console: " + message.Text); };
        page.PageError += (_, message) => startupDiagnostics.Enqueue("page: " + message);
        page.RequestFailed += (_, request) => startupDiagnostics.Enqueue("request: " + request.Url + " " + request.Failure);
        page.Response += (_, response) =>
        {
            if (response.Url == host.Url + "/health") healthStatus = response.Status.ToString();
            if (response.Status >= 400 && response.Url.StartsWith(host.Url + "/api/", StringComparison.Ordinal))
                startupDiagnostics.Enqueue($"API: {new Uri(response.Url).AbsolutePath} {response.Status}");
        };
        try
        {
            await page.GotoAsync(host.Url);
            await page.GetByRole(AriaRole.Heading, new() { Name = "Tu armario, también fuera de casa." }).WaitForAsync();
        }
        catch (Exception error)
        {
            var body = "unavailable";
            try { body = await page.Locator("body").InnerTextAsync(new() { Timeout = 1000 }); }
            catch (PlaywrightException) { }
            release.TrySetResult();
            throw new Xunit.Sdk.XunitException($"{error}\nStartup URL: {page.Url}\nHealth: {healthStatus}\nBrowser: {string.Join("\n", startupDiagnostics)}\nUI: {body}\nServer: {host.ServerDiagnostics}");
        }
        if (trusted)
        {
            var catalog = WebFixtures.EditingWardrobe() with { DeviceId = host.DeviceId };
            var json = JsonSerializer.Serialize(catalog, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            await page.EvaluateAsync("async json=>{const m=await import('/js/wardrobe-indexeddb.js'); await m.saveSnapshot(json,'[]');}", json);
            await page.ReloadAsync();
            if (webkit)
                await page.GetByRole(AriaRole.Heading, new() { Name = "¿Qué te pones hoy?", Exact = true }).WaitForAsync(new() { Timeout = 20000 });
        }
        try { await test(page, context, host, requests); }
        catch (Exception error)
        {
            throw new Xunit.Sdk.XunitException($"{error}\nBrowser: {string.Join("\n", startupDiagnostics)}\nUI: {await page.Locator("body").InnerTextAsync()}");
        }
        finally { release.TrySetResult(); }
    }
}
