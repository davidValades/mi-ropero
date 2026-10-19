using System.Text.Json;
using Microsoft.Playwright;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;
public sealed partial class PublishedPwaOfflineTests
{
    [Theory]
    [InlineData("Unavailable")]
    [InlineData("<html>Service unavailable</html>")]
    [InlineData("{}")]
    public async Task NonJsonSyncFailureKeepsLocalCopyUsable(string body)
    {
        var local = new FakeLocalWardrobeStore(); await local.SaveSnapshotAsync(WardrobeGapStateTests.UsefulCatalog(), default);
        var original = local.RawJson;
        using var http = new HttpClient(new UnavailableSyncHandler(body)) { BaseAddress = new Uri("https://test.invalid") };
        var sync = new WebSyncClient(new HttpWardrobeApiClient(http), local);
        Assert.Equal(SyncStatus.Failed, await sync.SynchronizeAsync(default));
        Assert.Equal(original, local.RawJson);
    }

    private sealed class UnavailableSyncHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable) { Content = new StringContent(body) });
    }
    [Fact]
    public async Task GapIdeasAppearAfterMainHoyAndNeverSendWardrobeData()
    {
        await WithGapPage(async (page, context, host, requests) =>
        {
            var errors = new List<string>(); page.PageError += (_, error) => errors.Add(error);
            await page.Locator("[data-today-outfit]").First.WaitForAsync();
            await page.Locator("[data-gap-idea]").First.WaitForAsync();
            var before = await ReadHoyCatalog(page);
            Assert.InRange(await page.Locator("[data-gap-idea]").CountAsync(), 1, 2);
            Assert.InRange(int.Parse((await page.Locator("[data-gap-block]").GetAttributeAsync("data-gap-searches"))!), 1, 216);
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver por qué", Exact = true }).First.ClickAsync();
            await page.Locator("#gap-idea-dialog").WaitForAsync();
            await page.Keyboard.PressAsync("Escape");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ocultar por ahora", Exact = true }).First.ClickAsync();
            Assert.Equal(before, await ReadHoyCatalog(page));
            Assert.Empty(requests); Assert.Empty(errors);
            Assert.Equal(0, await page.EvaluateAsync<int>("window.hoyPositionCalls || 0"));
            await CaptureToday(page, "hoy-gap-cards");
        }, blockCatalogHydration: true);
    }

    [Fact]
    public async Task GapWitnessModalCannotSaveAndRestoresFocus()
    {
        await WithGapPage(async (page, context, host, requests) =>
        {
            var open = page.GetByRole(AriaRole.Button, new() { Name = "Ver por qué", Exact = true }).First;
            await open.ClickAsync(); var dialog = page.Locator("#gap-idea-dialog"); await dialog.WaitForAsync();
            await Assertions.Expect(dialog.GetByText("Idea de compra · no está en tu armario", new() { Exact = true })).ToBeVisibleAsync();
            Assert.Equal(0, await dialog.GetByRole(AriaRole.Button, new() { Name = "Guardar", Exact = false }).CountAsync());
            var real = dialog.Locator("[data-real-garment-id]"); Assert.True(await real.CountAsync() >= 4);
            await page.Keyboard.PressAsync("Tab");
            Assert.True(await page.EvaluateAsync<bool>("document.querySelector('#gap-idea-dialog').contains(document.activeElement)"));
            await CaptureToday(page, "hoy-gap-modal");
            await page.Keyboard.PressAsync("Escape"); await Assertions.Expect(open).ToBeFocusedAsync();
            await open.ClickAsync(); await dialog.Locator("[data-real-garment-id]").First.ClickAsync();
            await Assertions.Expect(dialog).ToHaveCountAsync(0);
            await page.Locator(".garment-modal").WaitForAsync();
            Assert.Equal(1, await page.Locator("[role=dialog]").CountAsync());
            await page.GetByRole(AriaRole.Button, new() { Name = "Cerrar detalle", Exact = true }).ClickAsync();
            await Assertions.Expect(page.Locator(".garment-modal")).ToHaveCountAsync(0);
            await Assertions.Expect(open).ToBeFocusedAsync();
        });
    }

    [Fact]
    public async Task GapEntirelyPendingWardrobeOffersRealReviewLinksWithoutPurchaseIdeas()
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            var catalog = WardrobeGapStateTests.UsefulCatalog() with { DeviceId = host.DeviceId };
            catalog = catalog with { Garments = catalog.Garments.ToDictionary(p => p.Key, p => p.Value with { PrimaryColor = ColorFamily.Unknown, Colors = null, StyleProfile = GarmentStyleProfile.Unknown }) };
            await SaveGapCatalog(page, catalog); await page.ReloadAsync();
            var before = await ReadHoyCatalog(page);
            await page.GetByText("Hay prendas con datos pendientes", new() { Exact = true }).ClickAsync();
            Assert.Equal(0, await page.Locator("[data-gap-idea]").CountAsync());
            await page.GetByRole(AriaRole.Button, new() { Name = "Revisar Camisa · W001", Exact = true }).ClickAsync();
            await page.Locator("#garment-dialog").WaitForAsync();
            Assert.Equal(before, await ReadHoyCatalog(page)); Assert.Empty(requests);
        });
    }

    [Fact]
    public async Task GapGarmentReturnUsesSectionWhenOriginIsGone()
    {
        await WithGapPage(async (page, context, host, requests) =>
        {
            await page.Locator("#gap-open-0").ClickAsync();
            await page.Locator("#gap-idea-dialog [data-real-garment-id]").First.ClickAsync();
            await page.Locator("#garment-dialog").WaitForAsync();
            await page.EvaluateAsync("document.getElementById('gap-open-0').remove()");
            await page.GetByRole(AriaRole.Button, new() { Name = "Cerrar detalle", Exact = true }).ClickAsync();
            await Assertions.Expect(page.Locator("#gap-heading")).ToBeFocusedAsync();
        });
    }

    [Fact]
    public async Task GapRecomputesOnLocalAndRemoteEditsWithoutTouchingDraft()
    {
        await WithGapPage(async (page, context, host, requests) =>
        {
            await page.Locator("[data-gap-idea]").First.WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Deportivo", Exact = true }).ClickAsync();
            await page.GetByText("No vemos un hueco claro con los datos actuales", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Diario", Exact = true }).ClickAsync();
            await page.Locator("[data-gap-idea]").First.WaitForAsync();
            await page.Locator("[data-today-outfit]").First.ClickAsync();
            var draft = page.Locator("#today-outfit-dialog");
            await draft.GetByLabel("Nombre del outfit").FillAsync("Conservar borrador");
            var ids = await draft.Locator("[data-outfit-preview] [data-garment-id]").EvaluateAllAsync<string[]>("els=>els.map(e=>e.dataset.garmentId)");
            // A same-version local edit must trigger a new semantic analysis, not overwrite a draft.
            await page.EvaluateAsync("""async()=>{const m=await import('/js/wardrobe-indexeddb.js');const c=JSON.parse(await m.read()); c.state.garments.W004.primaryColor=8; await m.saveSnapshot(JSON.stringify(c.state),JSON.stringify(c.outbox)); window.dispatchEvent(new Event('focus'));}""");
            await Assertions.Expect(draft.GetByLabel("Nombre del outfit")).ToHaveValueAsync("Conservar borrador");
            Assert.Equal(ids, await draft.Locator("[data-outfit-preview] [data-garment-id]").EvaluateAllAsync<string[]>("els=>els.map(e=>e.dataset.garmentId)"));
            await page.Keyboard.PressAsync("Escape");
            await draft.GetByRole(AriaRole.Button, new() { Name = "Descartar cambios", Exact = true }).ClickAsync();
            await page.Locator("[data-gap-block][data-gap-busy=false]").WaitForAsync();
            // Simulates a remote tombstone persisted by sync in another tab, then returning to Hoy.
            var other = await context.NewPageAsync(); await other.GotoAsync(host.Url);
            await other.EvaluateAsync("""async()=>{const m=await import('/js/wardrobe-indexeddb.js');const c=JSON.parse(await m.read()); c.state.garments.W003.isDeleted=true; c.state.garments.W003.version++; await m.saveSnapshot(JSON.stringify(c.state),JSON.stringify(c.outbox));}""");
            await page.EvaluateAsync("window.dispatchEvent(new Event('focus'))");
            // Before background refresh finishes, revalidation already forbids a stale modal.
            var open = page.GetByRole(AriaRole.Button, new() { Name = "Ver por qué", Exact = true });
            if (await open.CountAsync() > 0) await open.First.ClickAsync();
            Assert.Equal(0, await page.Locator("#gap-idea-dialog [data-real-garment-id=W003]").CountAsync());
            using var persisted = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Empty(persisted.RootElement.GetProperty("outbox").EnumerateArray());
            Assert.Empty(persisted.RootElement.GetProperty("state").GetProperty("wearHistory").EnumerateArray());
        });
    }

    [Fact]
    public async Task GapOfflineGuestAndLogoutStayPrivate()
    {
        await WithGapPage(async (page, context, host, requests) =>
        {
            await page.Locator("[data-gap-idea]").First.WaitForAsync();
            await context.SetOfflineAsync(true);
            await page.Locator(".app-navigation a[href='/armario']").ClickAsync();
            await page.Locator(".app-navigation a[href='/']").ClickAsync();
            await page.GetByText("Según tu armario guardado", new() { Exact = true }).WaitForAsync();
            await page.Locator("[data-gap-idea]").First.WaitForAsync();
            await context.SetOfflineAsync(false);
            var other = await context.NewPageAsync(); await other.GotoAsync(host.Url);
            await other.EvaluateAsync("async()=> (await import('/js/wardrobe-indexeddb.js')).clearForSignOut()");
            await page.GetByRole(AriaRole.Heading, new() { Name = "Tu armario, también fuera de casa." }).WaitForAsync();
            Assert.Equal(0, await page.Locator("[data-gap-block]").CountAsync()); Assert.Empty(requests);
        });
    }

    [Fact]
    public async Task GapThousandItemAnalysisKeepsNavigationInteractive()
    {
        await WithGapPage(async (page, context, host, requests) =>
        {
            await page.Locator("[data-gap-block][data-gap-busy=true]").WaitForAsync();
            await page.Locator(".app-navigation a[href='/armario']").ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(host.Url + "/armario");
            await page.Locator(".app-navigation a[href='/']").ClickAsync();
            await page.Locator("[data-gap-idea]").First.WaitForAsync(new() { Timeout = 30000 });
            Assert.InRange(int.Parse((await page.Locator("[data-gap-block]").GetAttributeAsync("data-gap-searches"))!), 1, 216);
            Assert.Empty(requests);
        }, thousand: true, wait: false);
    }

    private static Task WithGapPage(Func<IPage, IBrowserContext, PublishedPwaHost, List<IRequest>, Task> test, bool thousand = false,
        bool wait = true, bool blockCatalogHydration = false) =>
        WithHoyPage(async (page, context, host, requests) =>
        {
            var errors = new List<string>();
            page.PageError += (_, error) => errors.Add(error);
            page.Console += (_, message) => { if (message.Type == "error" && !message.Text.StartsWith("Failed to load resource", StringComparison.Ordinal)) errors.Add(message.Text); };
            if (blockCatalogHydration)
                await context.RouteAsync(host.Url + "/health", route => route.FulfillAsync(new() { Status = 503, Body = "Unavailable" }));
            var catalog = WardrobeGapStateTests.UsefulCatalog() with { DeviceId = host.DeviceId };
            if (thousand)
            {
                var garments = catalog.Garments.ToDictionary();
                for (var n = 0; n < 996; n++) garments[$"EX{n:000}"] = garments["W001"] with { Id = $"EX{n:000}" };
                catalog = catalog with { Garments = garments };
            }
            await SaveGapCatalog(page, catalog); await page.ReloadAsync();
            if (wait) await page.Locator("[data-gap-idea]").First.WaitForAsync();
            try { await test(page, context, host, requests); }
            finally { Assert.True(errors.Count == 0, string.Join("\n", errors)); }
        });

    private static Task SaveGapCatalog(IPage page, LocalWardrobeState catalog) => page.EvaluateAsync(
        "async json=>{const m=await import('/js/wardrobe-indexeddb.js');await m.saveSnapshot(json,'[]');}",
        JsonSerializer.Serialize(catalog, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
}
