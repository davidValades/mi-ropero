using Microsoft.Playwright;
using Xunit;

namespace Wardrobe.Web.Tests;
public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task TodayPrivacy_OpenHoyDraftSurvivesWeatherInvalidationUntilCrossTabLogout()
    {
        await WithHoyPage(async (page, context, host, requests) => {
            await OpenWeatherDetails(page);
            await page.GetByRole(AriaRole.Button,new() { Name="Usar mi ubicación",Exact=true }).ClickAsync();
            await page.GetByText("Previsión de hoy",new() { Exact=true }).WaitForAsync();
            await page.Keyboard.PressAsync("Escape");
            await page.Locator("[data-today-outfit]").First.ClickAsync();
            var dialog=page.Locator("#today-outfit-dialog"); await dialog.WaitForAsync();
            await dialog.GetByLabel("Nombre del outfit").FillAsync("No reemplazar");
            var selection=await dialog.Locator("[data-outfit-preview] [data-garment-id]").EvaluateAllAsync<string[]>("els=>els.map(e=>e.dataset.garmentId).filter(Boolean)");
            var other=await context.NewPageAsync(); await other.GotoAsync(host.Url);
            await other.EvaluateAsync("""async id=>{const m=await import('/js/wardrobe-indexeddb.js');const r=JSON.parse(await m.readToday(id));await m.forgetToday(id,r.generation);} """,host.DeviceId.ToString());
            await Assertions.Expect(dialog.GetByLabel("Nombre del outfit")).ToHaveValueAsync("No reemplazar");
            Assert.Equal(selection,await dialog.Locator("[data-outfit-preview] [data-garment-id]").EvaluateAllAsync<string[]>("els=>els.map(e=>e.dataset.garmentId).filter(Boolean)"));
            Assert.Contains("\"outbox\":[]",await ReadHoyCatalog(page));
            await other.EvaluateAsync("async()=> (await import('/js/wardrobe-indexeddb.js')).clearForSignOut()");
            await page.GetByRole(AriaRole.Heading,new() { Name="Tu armario, también fuera de casa." }).WaitForAsync();
            await Assertions.Expect(dialog).ToHaveCountAsync(0);
        });
    }
    [Fact]
    public async Task TodayPrivacy_LateForecastCannotRestoreForgottenZoneOrSameDeviceReconnect()
    {
        await using var host = await PublishedPwaHost.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        await using var context = await browser.NewContextAsync(new() { ServiceWorkers = ServiceWorkerPolicy.Block });
        var page = await context.NewPageAsync(); await page.GotoAsync(host.Url); await SeedTrustedDeviceAsync(page, host.DeviceId);
        var valid = await page.EvaluateAsync<bool>("""
            async deviceId => {
              const m = await import('/js/wardrobe-indexeddb.js'); const initial = JSON.parse(await m.read());
              const r = JSON.parse(await m.readToday(deviceId));
              const selection = {mode:2, area:{cell:{latitude:40.4,longitude:-3.7},label:'Madrid'}};
              const lease = JSON.parse(await m.changeTodaySelection(deviceId,r.generation,JSON.stringify(selection)));
              const forecast = {area:selection.area,day:'2026-10-05',timeZone:'Europe/Madrid',downloadedAtUtc:'2026-10-05T12:00:00Z',temperatureC:21};
              if (!await m.saveTodayForecast(deviceId,lease.generation,JSON.stringify(selection),JSON.stringify(forecast))) return false;
              const second = await contextMarker();
              async function contextMarker() { return JSON.parse(await m.read()); }
              if (JSON.stringify(second) !== JSON.stringify(initial)) return false;
              await m.forgetToday(deviceId,lease.generation);
              if (await m.saveTodayForecast(deviceId,lease.generation,JSON.stringify(selection),JSON.stringify(forecast))) return false;
              await m.clearForSignOut();
              await m.saveSnapshot(JSON.stringify(initial.state),JSON.stringify(initial.outbox));
              if (await m.saveTodayForecast(deviceId,lease.generation,JSON.stringify(selection),JSON.stringify(forecast))) return false;
              const fresh = JSON.parse(await m.readToday(deviceId));
              return fresh.selection.mode === 0 && fresh.forecast === null && fresh.generation > lease.generation;
            }
            """, host.DeviceId.ToString());
        Assert.True(valid);
        // A separate tab must observe the atomic tombstone before accepting a write.
        var other = await context.NewPageAsync(); await other.GotoAsync(host.Url);
        var lease = await page.EvaluateAsync<long>("""async id => { const m=await import('/js/wardrobe-indexeddb.js'); return JSON.parse(await m.readToday(id)).generation; }""", host.DeviceId.ToString());
        await other.EvaluateAsync("""async () => { const m=await import('/js/wardrobe-indexeddb.js'); await m.clearForSignOut(); }""");
        Assert.Null(await page.EvaluateAsync<string?>("""async ({id,generation})=> {const m=await import('/js/wardrobe-indexeddb.js');return await m.changeTodaySelection(id,generation,JSON.stringify({mode:0,area:null}));} """, new { id = host.DeviceId.ToString(), generation = lease }));
    }
    [Fact]
    public async Task TodayPrivacy_DeviceSwitchAndAccessRevocationClearWeather()
    {
        await using var host = await PublishedPwaHost.StartAsync(); using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var page = await browser.NewPageAsync(); await page.GotoAsync(host.Url); await SeedTrustedDeviceAsync(page, host.DeviceId);
        Assert.True(await page.EvaluateAsync<bool>("""
            async id => {
              const m=await import('/js/wardrobe-indexeddb.js');
              const empty=JSON.parse(await m.readToday(id));
              await m.changeTodaySelection(id,empty.generation,JSON.stringify({mode:1,area:{cell:{latitude:40.4,longitude:-3.7},label:'Mi zona'}}));
              const before=JSON.parse(await m.read()); const next=structuredClone(before); next.state.isOfflineEligible=false;
              if (!await m.trySaveSnapshot(JSON.stringify(before),JSON.stringify(next))) return false;
              const cleared=JSON.parse(await m.readToday(id));
              return cleared.selection.mode===0 && cleared.forecast===null && cleared.generation>empty.generation;
            }
            """, host.DeviceId.ToString()));
    }
}
