using System.Text.Json;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Playwright;
using Wardrobe.Contracts;
using Cookie = Microsoft.Playwright.Cookie;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task BrowserStorageFailureAfterAcceptedPushRemainsRetryableWithoutLosingTheOutfit()
    {
        await using var host = await PublishedPwaHost.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        await using var context = await browser.NewContextAsync(new() { ServiceWorkers = ServiceWorkerPolicy.Block });
        await context.AddCookiesAsync([new Cookie { Name = "mi_ropero_session", Value = host.SessionToken, Url = host.Url }]);
        var page = await context.NewPageAsync();
        var intercepted = false;
        var failAfterPush = false;
        var submittedIds = new List<string>();
        await page.RouteAsync("**/api/sync/push", async route =>
        {
            using var submitted = JsonDocument.Parse(route.Request.PostData!);
            submittedIds.Add(Assert.Single(submitted.RootElement.GetProperty("operations").EnumerateArray()).GetProperty("operationId").GetString()!);
            if (!failAfterPush) { await route.ContinueAsync(); return; }
            var response = await route.FetchAsync();
            if (response.Ok)
            {
                failAfterPush = false;
                // Capability reads can also save the snapshot before any push.
                // Arm the storage error only after the server accepts this push.
                await page.EvaluateAsync("sessionStorage.setItem('testFailLocalCommit', '1')");
            }
            await route.FulfillAsync(new() { Response = response });
        });
        await page.RouteAsync("**/js/wardrobe-indexeddb*.js", async route =>
        {
            var response = await route.FetchAsync();
            var script = await response.TextAsync();
            const string declaration = "export async function trySaveSnapshot(expectedEnvelopeJson, nextEnvelopeJson) {";
            Assert.Contains(declaration, script);
            intercepted = true;
            await route.FulfillAsync(new() { Response = response, Body = script.Replace(declaration,
                declaration + " if (sessionStorage.getItem('testFailLocalCommit') === '1') throw new DOMException('PRIVATE_STORAGE_DETAIL', 'QuotaExceededError');") });
        });
        await page.GotoAsync(host.Url);
        await SeedTrustedDeviceAsync(page, host.DeviceId);
        await page.GotoAsync(host.Url + "/armario");
        await page.GetByText("Al día", new() { Exact = true }).WaitForAsync();
        Assert.True(intercepted);
        await page.EvaluateAsync("""
            async () => {
                const m = await import('/js/wardrobe-indexeddb.js');
                const e = JSON.parse(await m.read());
                const outfit = {id:'OSTORAGE',name:'Conjunto conservado',itemIds:['W001','W002','W003'],version:0,isDeleted:false};
                e.state.outfits.OSTORAGE = outfit;
                e.outbox.push({operationId:crypto.randomUUID(),deviceId:e.state.deviceId,entityKind:2,
                    entityId:outfit.id,kind:0,baseVersion:0,clientChangedAtUtc:new Date().toISOString(),payloadJson:JSON.stringify(outfit)});
                await m.saveSnapshot(JSON.stringify(e.state),JSON.stringify(e.outbox));
            }
            """);
        failAfterPush = true;
        var pushed = page.WaitForResponseAsync(r => r.Url.EndsWith("/api/sync/push", StringComparison.Ordinal) && r.Status == 200);
        await page.GotoAsync(host.Url + "/ajustes");
        await pushed;
        var notice = page.Locator("[data-sync-failure]");
        await Assertions.Expect(notice).ToContainTextAsync("No se pudo acceder al almacenamiento de este dispositivo.");
        await Assertions.Expect(notice).ToContainTextAsync("Actualizar copia local");
        await Assertions.Expect(page.Locator("body")).Not.ToContainTextAsync("PRIVATE_STORAGE_DETAIL");
        var pending = await ReadLocalEnvelope(page);
        var operationId = Assert.Single(pending.GetProperty("outbox").EnumerateArray()).GetProperty("operationId").GetString();
        Assert.Equal("Conjunto conservado", pending.GetProperty("state").GetProperty("outfits").GetProperty("OSTORAGE").GetProperty("name").GetString());
        await page.EvaluateAsync("sessionStorage.removeItem('testFailLocalCommit')");
        await page.GetByRole(AriaRole.Button, new() { Name = "Sincronizar ahora", Exact = true }).ClickAsync();
        await page.GetByText("Al día", new() { Exact = true }).WaitForAsync();
        await Assertions.Expect(notice).ToHaveCountAsync(0);
        Assert.Empty((await ReadLocalEnvelope(page)).GetProperty("outbox").EnumerateArray());
        Assert.Equal(new[] { operationId, operationId }, submittedIds);
        using var client = new HttpClient { BaseAddress = new Uri(host.Url) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", host.SessionToken);
        var pull = (await client.GetFromJsonAsync<SyncPullResponse>("/api/sync/pull?after=0"))!;
        var remote = Assert.Single(pull.Changes, c => c.EntityKind == SyncEntityKind.Outfit && c.EntityId == "OSTORAGE");
        Assert.Equal(1, remote.EntityVersion);
    }

    [Theory]
    [InlineData("sync_write_contention", "El servidor está ocupado. Reintenta en unos segundos.")]
    [InlineData("sync_payload_too_large", "Hay demasiados cambios para enviarlos de una vez.")]
    [InlineData("unknown_server_error", "El servidor no pudo completar la sincronización.")]
    public async Task SettingsExplainsFailedPushAndCanRetryWithoutLosingTheOutfit(string code, string explanation)
    {
        await WithEditorPage(async (page, context, host) =>
        {
            await page.GotoAsync(host.Url + "/armario");
            await page.GetByText("Al día", new() { Exact = true }).WaitForAsync();
            var fail = true;
            await page.RouteAsync("**/api/sync/push", route => fail
                ? route.FulfillAsync(new() { Status = 503, ContentType = "application/json",
                    Body = JsonSerializer.Serialize(new { code, message = "PRIVATE_SERVER_DETAIL_MUST_NOT_APPEAR" }) })
                : route.ContinueAsync());
            await page.EvaluateAsync("""
                async () => {
                    const m = await import('/js/wardrobe-indexeddb.js');
                    const e = JSON.parse(await m.read());
                    const outfit = {id:'ODIAG',name:'Mi conjunto pendiente',itemIds:['W001','W002','W003'],version:0,isDeleted:false};
                    e.state.outfits.ODIAG = outfit;
                    e.outbox.push({operationId:crypto.randomUUID(),deviceId:e.state.deviceId,entityKind:2,
                        entityId:outfit.id,kind:0,baseVersion:0,clientChangedAtUtc:new Date().toISOString(),payloadJson:JSON.stringify(outfit)});
                    await m.saveSnapshot(JSON.stringify(e.state),JSON.stringify(e.outbox));
                }
                """);
            await page.GotoAsync(host.Url + "/ajustes");
            var notice = page.Locator("[data-sync-failure]");
            await Assertions.Expect(notice).ToContainTextAsync(explanation);
            await Assertions.Expect(notice).ToContainTextAsync("Enviar cambios");
            await Assertions.Expect(notice).ToContainTextAsync("Tus cambios siguen guardados en este dispositivo.");
            await Assertions.Expect(page.Locator("body")).Not.ToContainTextAsync("PRIVATE_SERVER_DETAIL_MUST_NOT_APPEAR");
            var pending = await ReadLocalEnvelope(page);
            Assert.Single(pending.GetProperty("outbox").EnumerateArray());
            Assert.Equal("Mi conjunto pendiente", pending.GetProperty("state").GetProperty("outfits").GetProperty("ODIAG").GetProperty("name").GetString());
            fail = false;
            await page.GetByRole(AriaRole.Button, new() { Name = "Sincronizar ahora", Exact = true }).ClickAsync();
            await page.GetByText("Al día", new() { Exact = true }).WaitForAsync();
            await Assertions.Expect(notice).ToHaveCountAsync(0);
            Assert.Empty((await ReadLocalEnvelope(page)).GetProperty("outbox").EnumerateArray());
        });
    }
}
