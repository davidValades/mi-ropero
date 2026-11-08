using Microsoft.Playwright;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using Wardrobe.Api.Identity;
using Cookie = Microsoft.Playwright.Cookie;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact] public async Task MobileShellRemainsLegibleWithReducedMotionAndLargeText()
    {
        await WithHoyPage(async (page, context, host, requests) => {
            await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
            foreach (var width in new[] { 320, 390 })
            foreach (var route in new[] { "", "armario", "descubrir", "outfits", "ajustes" })
            {
                await page.SetViewportSizeAsync(width, 844);
                await page.GotoAsync(host.Url + "/" + route);
                await page.Locator("[data-page-surface]").WaitForAsync();
                await page.EvaluateAsync("document.documentElement.style.fontSize='200%'");
                Assert.True(await page.Locator(".app-navigation").EvaluateAsync<bool>("e=>{const nav=e.getBoundingClientRect();return nav.left>=0&&nav.right<=innerWidth&&[...e.querySelectorAll('a')].every(a=>{const r=a.getBoundingClientRect();return r.left>=nav.left&&r.right<=nav.right&&r.height>=44;});}"));
                Assert.Equal(1, await page.Locator("[data-page-surface]").CountAsync());
                Assert.Equal(5, await page.Locator(".app-navigation a").CountAsync());
            }
        });
    }

    [Fact]
    public async Task StudioPhotoCannotReuseOldImageAfterMissingOrDelayedLoad()
    {
        await using var host = await PublishedPwaHost.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        await using var context = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 390, Height = 844 }, ServiceWorkers = ServiceWorkerPolicy.Block });
        await context.AddCookiesAsync([new Cookie { Name = "mi_ropero_session", Value = host.SessionToken, Url = host.Url }]);
        var page = await context.NewPageAsync();
        var intercepted = false;
        await page.RouteAsync("**/js/media-cache*.js", async route => {
            var response = await route.FetchAsync();
            var original = await response.TextAsync();
            Assert.Contains("export async function getCachedObjectUrl(sha256) {", original);
            intercepted = true;
            var script = original.Replace("export async function getCachedObjectUrl(sha256) {",
                "export async function getCachedObjectUrl(sha256) { if (window.testDelayPhotos) { window.testPhotoStarts = (window.testPhotoStarts || 0) + 1; await new Promise(resolve => (window.testPhotoReleases ||= []).push(resolve)); }");
            await route.FulfillAsync(new() { Response = response, Body = script });
        });
        await page.GotoAsync(host.Url); await SeedTrustedDeviceAsync(page, host.DeviceId);
        await page.GotoAsync(host.Url + "/armario");
        await page.GetByRole(AriaRole.Button, new() { Name = "Pantalones", Exact = false }).ClickAsync();
        await page.Locator("#garment-W002 img").WaitForAsync();
        Assert.True(intercepted, "La prueba debe retrasar el módulo real de fotos, incluido su nombre fingerprinted.");
        await page.GetByRole(AriaRole.Button, new() { Name = "Volver a familias" }).ClickAsync();
        var search = page.GetByLabel("Buscar prendas");
        await search.FillAsync("Camisa");
        await page.Locator("#garment-W001 img").WaitForAsync();
        Assert.Equal(2, await page.Locator(".garment-card").CountAsync());
        await search.FillAsync("Sin foto ni color");
        await page.Locator("#garment-W009").WaitForAsync();
        Assert.Equal(0, await page.Locator("#garment-W009 img").CountAsync());
        await search.FillAsync("no-existe");
        await page.GetByText("No hay prendas con este filtro.").WaitForAsync();
        await search.FillAsync("");
        await page.GetByRole(AriaRole.Button, new() { Name = "Otros", Exact = false }).WaitForAsync();
        Assert.Equal(0, await page.Locator(".garment-card").CountAsync());
        await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
        await page.Locator("#garment-W002").ClickAsync();
        await page.EvaluateAsync("window.testDelayPhotos = true");
        await page.GetByRole(AriaRole.Tab, new() { Name = "Conjunto", Exact = true }).ClickAsync();
        await page.WaitForFunctionAsync("window.testPhotoStarts > 0");
        await page.GetByRole(AriaRole.Button, new() { Name = "Cambiar parte de arriba", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Sin guía de color", Exact = true }).ClickAsync();
        await page.Locator("#modal-candidate-Tops-W009").ClickAsync();
        await page.EvaluateAsync("window.testDelayPhotos = false; window.testPhotoReleases.forEach(resolve => resolve())");
        await Assertions.Expect(page.Locator("[data-slot='Bottoms'] img")).ToBeVisibleAsync();
        Assert.Equal("W009", await page.Locator("[data-slot='Tops']").GetAttributeAsync("data-garment-id"));
        Assert.Equal(0, await page.Locator("[data-slot='Tops'] img").CountAsync());
    }
    [Fact]
    public async Task CompareAndSwapRejectsStaleSnapshotWithoutWriting()
    {
        await using var host = await PublishedPwaHost.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        await using var context = await browser.NewContextAsync();
        var first = await context.NewPageAsync();
        var second = await context.NewPageAsync();
        await first.GotoAsync(host.Url);
        await SeedTrustedDeviceAsync(first, host.DeviceId);
        await second.GotoAsync(host.Url);
        var expected = await first.EvaluateAsync<string>("async () => (await import('/js/wardrobe-indexeddb.js')).read()");
        var changed = await second.EvaluateAsync<bool>("""
            async ([expected]) => {
                const next = JSON.parse(expected);
                next.state.outfits.O001 = { id: 'O001', name: 'Otro guardado', itemIds: ['W001'], isDeleted: false, version: 0 };
                return (await import('/js/wardrobe-indexeddb.js')).trySaveSnapshot(expected, JSON.stringify(next));
            }
            """, new[] { expected });
        Assert.True(changed);

        var staleAccepted = await first.EvaluateAsync<bool>("""
            async ([expected]) => {
                const next = JSON.parse(expected);
                next.state.cursor = 99;
                return (await import('/js/wardrobe-indexeddb.js')).trySaveSnapshot(expected, JSON.stringify(next));
            }
            """, new[] { expected });

        Assert.False(staleAccepted);
        var actual = await first.EvaluateAsync<string>("async () => (await import('/js/wardrobe-indexeddb.js')).read()");
        using var envelope = System.Text.Json.JsonDocument.Parse(actual);
        Assert.Equal("Otro guardado", envelope.RootElement.GetProperty("state").GetProperty("outfits").GetProperty("O001").GetProperty("name").GetString());
        Assert.Equal(0, envelope.RootElement.GetProperty("state").GetProperty("cursor").GetInt64());
    }

    [Fact]
    public async Task IndexedDbOrdersEditsByTimestampInsteadOfUuid()
    {
        await using var host = await PublishedPwaHost.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        await using var context = await browser.NewContextAsync();
        await context.AddCookiesAsync([new Cookie { Name = "mi_ropero_session", Value = host.SessionToken, Url = host.Url }]);
        var page = await context.NewPageAsync();
        await page.GotoAsync(host.Url);
        await SeedTrustedDeviceAsync(page, host.DeviceId);
        await page.GotoAsync(host.Url + "/armario");
        await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
        await page.Locator("#garment-W001").WaitForAsync();
        await page.EvaluateAsync("""
            async ([deviceId]) => {
                const module = await import('/js/wardrobe-indexeddb.js');
                const envelope = JSON.parse(await module.read());
                const itemIds = ['W001', 'W002', 'W003'];
                const operation = (operationId, date, name) => ({operationId, deviceId, entityKind: 2, entityId: 'O-ORDER', kind: 0,
                    baseVersion: 0, clientChangedAtUtc: date, payloadJson: JSON.stringify({id:'O-ORDER',name,itemIds,isDeleted:false,version:0})});
                const before = operation('ffffffff-ffff-ffff-ffff-ffffffffffff', '2026-10-02T12:00:00.000Z', 'Primera');
                const after = operation('00000000-0000-0000-0000-000000000001', '2026-10-02T12:00:00.001Z', 'Última');
                envelope.state.outfits['O-ORDER'] = JSON.parse(after.payloadJson);
                await module.saveSnapshot(JSON.stringify(envelope.state), JSON.stringify([before, after]));
            }
            """, new[] { host.DeviceId.ToString("D") });
        var pushed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/api/sync/push", async route =>
        {
            pushed.TrySetResult(route.Request.PostData!);
            await route.ContinueAsync();
        });
        await page.ReloadAsync();
        var payload = await pushed.Task.WaitAsync(TimeSpan.FromSeconds(20));
        using var body = System.Text.Json.JsonDocument.Parse(payload);
        Assert.Equal(new[] { "ffffffff-ffff-ffff-ffff-ffffffffffff", "00000000-0000-0000-0000-000000000001" },
            body.RootElement.GetProperty("operations").EnumerateArray().Select(operation => operation.GetProperty("operationId").GetString()));
    }

    [Fact]
    public async Task GarmentModalCreatesContextualOutfitsOfflineWithoutReplacingThePageDraft()
    {
        await WithEditorPage(async (page, context, host) =>
        {
            await page.GotoAsync(host.Url + "/armario");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            await page.Locator("#garment-W002").ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog);
            await dialog.GetByRole(AriaRole.Tab, new() { Name = "Conjunto", Exact = true }).ClickAsync();
            await Assertions.Expect(dialog.Locator("[data-outfit-preview]")).ToHaveCountAsync(1);
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Añadir abrigo opcional" }).ClickAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Todas las armonías", Exact = true }).ClickAsync();
            await dialog.Locator("#modal-candidate-Outerwear-W006").ClickAsync();
            Assert.Equal("W006", await dialog.Locator("[data-slot='Outerwear']").GetAttributeAsync("data-garment-id"));
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Quitar abrigo", Exact = true }).ClickAsync();
            // Manual completion is intentional: Easy may be partial.
            await CompleteSlot(page, "modal", "Tops", "W005", "Cambiar parte de arriba");
            await CompleteSlot(page, "modal", "Footwear", "W003", "Cambiar calzado");
            await context.SetOfflineAsync(true);
            await dialog.GetByLabel("Nombre del outfit").FillAsync("Pantalón desde el modal");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true }).ClickAsync();
            await dialog.GetByRole(AriaRole.Status).GetByText("Outfit guardado", new() { Exact = false }).WaitForAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Cerrar detalle" }).ClickAsync();
            await page.Locator("#garment-W004").ClickAsync();
            await dialog.GetByRole(AriaRole.Tab, new() { Name = "Conjunto", Exact = true }).ClickAsync();
            Assert.Equal(0, await dialog.Locator("[data-slot='Bottoms']").CountAsync());
            Assert.Equal(0, await dialog.Locator("[data-slot='Outerwear']").CountAsync());
            await CompleteSlot(page, "modal", "Tops", "W005", "Cambiar parte de arriba");
            await CompleteSlot(page, "modal", "Footwear", "W003", "Cambiar calzado");
            await dialog.GetByLabel("Nombre del outfit").FillAsync("Playa sin conexión");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true }).ClickAsync();
            await dialog.GetByRole(AriaRole.Status).GetByText("Outfit guardado", new() { Exact = false }).WaitForAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Cambiar parte de arriba", Exact = true }).ClickAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Sin guía de color", Exact = true }).ClickAsync();
            Assert.Equal(0, await dialog.Locator("#modal-candidate-Tops-W009 img").CountAsync());
            Assert.Equal(1, await dialog.Locator("#modal-candidate-Tops-W009").CountAsync());
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Cerrar alternativas" }).ClickAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Cerrar detalle" }).ClickAsync();
            await context.SetOfflineAsync(false);
            await page.ReloadAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).WaitForAsync();
            // Catalog now renders before its background sync. Remote assertions must wait for acknowledgement.
            await page.GetByText("Al día", new() { Exact = true }).WaitForAsync();
            using var client = new HttpClient { BaseAddress = new Uri(host.Url) };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", host.SessionToken);
            var pull = await client.GetStringAsync("/api/sync/pull?after=0");
            Assert.Contains("Playa sin conexi", pull);
            Assert.Contains("Pantal", pull);
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= document.documentElement.clientWidth"));
        });
    }

    [Fact]
    public async Task SharedEditorPreservesBaseAndMarksManualSelection()
    {
        await WithEditorPage(async (page, context, host) =>
        {
            await page.GotoAsync(host.Url + "/crear-outfit");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            await page.Locator("#base-W002").ClickAsync();
            await Assertions.Expect(page.Locator("[data-outfit-preview]")).ToHaveCountAsync(1);
            Assert.Equal("W002", await page.Locator("[data-slot='Bottoms']").GetAttributeAsync("data-garment-id"));
            await CompleteSlot(page, "creator", "Tops", "W005", "Cambiar parte de arriba");
            // Manual choice is retained; the selector describes the NEXT variation, not this outfit.
            await Assertions.Expect(VariationBar(page).GetByRole(AriaRole.Button, new() { Name = "Modo de combinación: Fácil", Exact = true })).ToBeVisibleAsync();
            Assert.Equal("W005", await page.Locator("[data-slot='Tops']").GetAttributeAsync("data-garment-id"));
            Assert.Equal(0, await page.GetByRole(AriaRole.Dialog).CountAsync());
        });
    }

    [Fact]
    public async Task SwimwearAndJacketBasesRespectActiveSlots()
    {
        await WithEditorPage(async (page, context, host) =>
        {
            await page.GotoAsync(host.Url + "/crear-outfit");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            await page.Locator("#base-W004").ClickAsync();
            await Assertions.Expect(page.Locator("[data-slot='Swimwear']")).ToHaveCountAsync(1);
            Assert.Equal(0, await page.Locator("[data-slot='Bottoms']").CountAsync());
            Assert.Equal(1, await page.Locator("[data-slot='Swimwear']").CountAsync());
            await page.GetByRole(AriaRole.Button, new() { Name = "Cambiar base", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            await page.Locator("#base-W006").ClickAsync();
            Assert.Equal("W006", await page.Locator("[data-slot='Outerwear']").GetAttributeAsync("data-garment-id"));
            Assert.Equal(0, await page.GetByRole(AriaRole.Button, new() { Name = "Quitar abrigo", Exact = true }).CountAsync());
        });
    }

    [Fact]
    public async Task LeaveGuardKeepsDraftAndTrapsFocus()
    {
        await WithEditorPage(async (page, context, host) =>
        {
            await page.GotoAsync(host.Url + "/armario");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            await page.Locator("#garment-W002").ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog);
            await dialog.GetByRole(AriaRole.Tab, new() { Name = "Conjunto", Exact = true }).ClickAsync();
            await dialog.GetByLabel("Nombre del outfit").FillAsync("No perder");
            await page.Keyboard.PressAsync("Escape");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Seguir editando", Exact = true }).ClickAsync();
            Assert.Equal("No perder", await dialog.GetByLabel("Nombre del outfit").InputValueAsync());
            for (var i = 0; i < 25; i++) {
                await page.Keyboard.PressAsync("Tab");
                Assert.True(await page.EvaluateAsync<bool>("document.querySelector('[role=dialog]').contains(document.activeElement)"));
            }
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Cerrar detalle" }).ClickAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Descartar cambios", Exact = true }).ClickAsync();
            await Assertions.Expect(page.Locator("#garment-W002")).ToBeFocusedAsync();
            Assert.False(await page.EvaluateAsync<bool>("document.querySelector('main').inert"));
            Assert.NotEqual("hidden", await page.EvaluateAsync<string>("document.body.style.overflow"));
        });
    }

    [Fact]
    public async Task OutfitGalleryEditsSameIdAndDuplicatesOnlyOnSave()
    {
        await WithEditorPage(async (page, context, host) => {
            await page.GotoAsync(host.Url + "/crear-outfit");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            await page.Locator("#base-W002").ClickAsync();
            await CompleteSlot(page, "creator", "Tops", "W005", "Cambiar parte de arriba");
            await CompleteSlot(page, "creator", "Footwear", "W003", "Cambiar calzado");
            await page.GetByLabel("Nombre del outfit").FillAsync("Original");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Status).GetByText("Outfit guardado", new() { Exact = false }).WaitForAsync();
            var original = Assert.Single(await ReadOutfits(page));
            await page.GetByRole(AriaRole.Link, new() { Name = "Ver mis outfits", Exact = true }).ClickAsync();
            await page.Locator("#outfit-" + original.Id).ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog);
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Editar", Exact = true }).ClickAsync();
            await dialog.GetByLabel("Nombre del outfit").FillAsync("No guardar");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Cerrar outfit", Exact = true }).ClickAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Descartar cambios", Exact = true }).ClickAsync();
            var cancelled = Assert.Single(await ReadOutfits(page));
            Assert.Equal(original.Id, cancelled.Id);
            Assert.Equal(original.Name, cancelled.Name);
            Assert.Equal(original.ItemIds, cancelled.ItemIds);
            await context.SetOfflineAsync(true);
            await page.Locator("#outfit-" + original.Id).ClickAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Editar", Exact = true }).ClickAsync();
            await dialog.GetByLabel("Nombre del outfit").FillAsync("Editado offline");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Guardar cambios", Exact = true }).ClickAsync();
            await dialog.GetByRole(AriaRole.Status).GetByText("Outfit guardado", new() { Exact = false }).WaitForAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Cerrar outfit", Exact = true }).ClickAsync();
            await page.ReloadAsync();
            await page.Locator("#outfit-" + original.Id).ClickAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Duplicar", Exact = true }).ClickAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Cerrar outfit", Exact = true }).ClickAsync();
            Assert.Single(await ReadOutfits(page));
            await page.Locator("#outfit-" + original.Id).ClickAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Duplicar", Exact = true }).ClickAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true }).ClickAsync();
            await dialog.GetByRole(AriaRole.Status).GetByText("Outfit guardado", new() { Exact = false }).WaitForAsync();
            var saved = await ReadOutfits(page);
            Assert.Equal(2, saved.Length);
            Assert.Equal("Editado offline", saved.Single(o => o.Id == original.Id).Name);
            Assert.Equal("Editado offline — copia", saved.Single(o => o.Id != original.Id).Name);
            Assert.Equal(original.ItemIds.Order(), saved.Single(o => o.Id == original.Id).ItemIds.Order());
        });
    }

    [Fact]
    public async Task LegacyOutfitShowsMissingReferencesWithoutChangingSavedData()
    {
        await WithEditorPage(async (page, context, host) => {
            await page.GotoAsync(host.Url + "/armario");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).WaitForAsync();
            await SeedOutfits(page);
            var before = await ReadOutfits(page);
            await page.GotoAsync(host.Url + "/outfits");
            await page.Locator("#outfit-OMISSING").ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog);
            await Assertions.Expect(dialog.GetByText("Prenda no disponible · LOST", new() { Exact = true })).ToBeVisibleAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Editar", Exact = true }).ClickAsync();
            Assert.Equal(2, await dialog.Locator("[data-outfit-preview] [data-garment-id]").CountAsync());
            Assert.True(await dialog.GetByRole(AriaRole.Button, new() { Name = "Guardar cambios", Exact = true }).IsDisabledAsync());
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Cerrar outfit", Exact = true }).ClickAsync();
            await page.Locator("#outfit-ODUPLICATE").ClickAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Editar", Exact = true }).ClickAsync();
            await Assertions.Expect(dialog.GetByText("Este conjunto contiene piezas", new() { Exact = false })).ToBeVisibleAsync();
            Assert.Equal(0, await dialog.GetByRole(AriaRole.Button, new() { Name = "Guardar cambios", Exact = true }).CountAsync());
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Cerrar outfit", Exact = true }).ClickAsync();
            await page.Locator("#outfit-OEMPTY").ClickAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Editar", Exact = true }).ClickAsync();
            await Assertions.Expect(dialog.GetByText("Reemplaza la base no disponible.")).ToBeVisibleAsync();
            Assert.Equal(before.Select(o => System.Text.Json.JsonSerializer.Serialize(o)), (await ReadOutfits(page)).Select(o => System.Text.Json.JsonSerializer.Serialize(o)));
        });
    }

    [Fact]
    public async Task GalleryDoesNotNestInteractivePhotoButtons()
    {
        await WithEditorPage(async (page, context, host) => {
            await page.GotoAsync(host.Url + "/armario");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).WaitForAsync();
            await SeedOutfits(page);
            await page.GotoAsync(host.Url + "/outfits");
            var cards = page.Locator("button.outfit-card[id]");
            await Assertions.Expect(cards).ToHaveCountAsync(3);
            Assert.Equal(0, await page.Locator("button button").CountAsync());
            await page.GetByLabel("Buscar outfits").FillAsync("Ausente");
            await Assertions.Expect(cards).ToHaveCountAsync(1);
            await page.GetByLabel("Buscar outfits").FillAsync("no-existe");
            await Assertions.Expect(cards).ToHaveCountAsync(0);
            Assert.Equal(1, await page.GetByRole(AriaRole.Link, new() { Name = "Crear outfit", Exact = true }).CountAsync());
        });
    }

    [Fact]
    public async Task LegacyUnavailableBaseAndRejectedPendingRemainRecoverable()
    {
        await WithEditorPage(async (page, context, host) => {
            await page.GotoAsync(host.Url + "/armario");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).WaitForAsync();
            using var client = new HttpClient { BaseAddress = new Uri(host.Url) };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", host.SessionToken);
            var serverOutfit = new Wardrobe.Contracts.OutfitSnapshot("OCONFLICT", "Servidor más reciente", ["W001", "W002", "W003"], false, 0);
            var response = await client.PostAsJsonAsync("/api/sync/push", new Wardrobe.Contracts.SyncPushRequest([
                new Wardrobe.Contracts.SyncOperation(Guid.NewGuid(), host.DeviceId, Wardrobe.Contracts.SyncEntityKind.Outfit, "OCONFLICT", Wardrobe.Contracts.SyncOperationKind.Upsert, 0,
                    DateTimeOffset.UtcNow, System.Text.Json.JsonSerializer.Serialize(serverOutfit, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)))]));
            response.EnsureSuccessStatusCode();
            await page.EvaluateAsync("""
                async () => {
                    const module = await import('/js/wardrobe-indexeddb.js'); const e = JSON.parse(await module.read());
                    const outfit = {id:'OCONFLICT',name:'Conservar',itemIds:['W001','W002','W003'],isDeleted:false,version:0};
                    e.state.outfits.OCONFLICT = outfit;
                    e.outbox.push({operationId:'eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee',deviceId:e.state.deviceId,entityKind:2,entityId:'OCONFLICT',kind:0,baseVersion:0,
                        clientChangedAtUtc:'2020-01-01T00:00:00Z',payloadJson:JSON.stringify(outfit)});
                    await module.saveSnapshot(JSON.stringify(e.state),JSON.stringify(e.outbox));
                }
                """);
            await page.GotoAsync(host.Url + "/outfits");
            await page.Locator("#outfit-OCONFLICT").ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog);
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Duplicar", Exact = true }).ClickAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true }).ClickAsync();
            await dialog.GetByRole(AriaRole.Status).GetByText("Outfit guardado", new() { Exact = false }).WaitForAsync();
            Assert.Equal(2, (await ReadOutfits(page)).Length);
            var operationIds = await page.EvaluateAsync<string[]>("async () => JSON.parse(await (await import('/js/wardrobe-indexeddb.js')).read()).outbox.map(o => o.operationId)");
            // Rejected intent is durable in review, not retried indefinitely in the outbox.
            Assert.DoesNotContain("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee", operationIds);
            Assert.Single(operationIds);
            var rejected = await page.EvaluateAsync<string[]>("""
                async () => JSON.parse(await (await import('/js/wardrobe-indexeddb.js')).read()).state.changeReviews
                    .map(r => `${r.operationId}:${JSON.parse(r.attempted.payloadJson).name}`)
                """);
            Assert.Equal(["eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee:Conservar"], rejected);
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Cerrar outfit", Exact = true }).ClickAsync();
            await page.EvaluateAsync("""
                async () => { const m = await import('/js/wardrobe-indexeddb.js'); const e = JSON.parse(await m.read()); e.state.garments.W001.availability = 1;
                    await m.saveSnapshot(JSON.stringify(e.state), JSON.stringify(e.outbox)); }
                """);
            await context.SetOfflineAsync(true); await page.ReloadAsync();
            Assert.Equal(rejected, await page.EvaluateAsync<string[]>("""
                async () => JSON.parse(await (await import('/js/wardrobe-indexeddb.js')).read()).state.changeReviews
                    .map(r => `${r.operationId}:${JSON.parse(r.attempted.payloadJson).name}`)
                """));
            await page.Locator("#outfit-OCONFLICT").ClickAsync();
            await Assertions.Expect(dialog.GetByText("Prenda no disponible · W001", new() { Exact = true })).ToBeVisibleAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Editar", Exact = true }).ClickAsync();
            await Assertions.Expect(dialog.GetByText("Reemplaza la base no disponible.")).ToBeVisibleAsync();
            Assert.Equal(0, await dialog.Locator("[data-outfit-preview]").CountAsync());
            Assert.Equal(0, await dialog.GetByRole(AriaRole.Button, new() { Name = "Guardar cambios", Exact = true }).CountAsync());
        });
    }

    private static async Task<Wardrobe.Contracts.OutfitSnapshot[]> ReadOutfits(IPage page)
        => System.Text.Json.JsonSerializer.Deserialize<Wardrobe.Contracts.OutfitSnapshot[]>(await page.EvaluateAsync<string>("async () => JSON.stringify(Object.values(JSON.parse(await (await import('/js/wardrobe-indexeddb.js')).read()).state.outfits))"), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;

    private static Task SeedOutfits(IPage page) => page.EvaluateAsync("""
        async () => {
            const module = await import('/js/wardrobe-indexeddb.js'); const envelope = JSON.parse(await module.read());
            const outfit = (id, name, itemIds) => ({id,name,itemIds,isDeleted:false,version:0});
            envelope.state.outfits = {
                OMISSING: outfit('OMISSING','Ausente',['W001','LOST','W003']),
                ODUPLICATE: outfit('ODUPLICATE','Duplicadas',['W001','W005','W003']),
                OEMPTY: outfit('OEMPTY','Vacío',[])
            };
            await module.saveSnapshot(JSON.stringify(envelope.state), JSON.stringify(envelope.outbox));
        }
        """);

    [Fact]
    public async Task OneNavigationExposesGalleryAndSettings()
    {
        await WithEditorPage(async (page, context, host) => {
            foreach (var width in new[] { 390, 1280 }) {
                await page.SetViewportSizeAsync(width, 844);
                await page.GotoAsync(host.Url + "/armario");
                var nav = page.GetByRole(AriaRole.Navigation, new() { Name = "Navegación principal" });
                await Assertions.Expect(nav).ToBeVisibleAsync();
                Assert.Equal(1, await nav.CountAsync());
                Assert.Equal(new[] { "Inicio", "Armario", "Descubrir", "Mis outfits", "Ajustes" }, (await nav.GetByRole(AriaRole.Link).AllTextContentsAsync()).Select(s => s.Trim()));
                Assert.Equal(0, await page.Locator(".section-navigation").CountAsync());
                await page.GotoAsync(host.Url + "/crear-outfit");
                await Assertions.Expect(nav.GetByRole(AriaRole.Link, new() { Name = "Mis outfits", Exact = true })).ToHaveAttributeAsync("aria-current", "page");
                await page.GotoAsync(host.Url + "/seguridad");
                await Assertions.Expect(nav.GetByRole(AriaRole.Link, new() { Name = "Ajustes", Exact = true })).ToHaveAttributeAsync("aria-current", "page");
            }
        });
    }

    [Fact]
    public async Task SettingsKeepsSecurityAndOfflineDownloadsAccessible()
    {
        await WithEditorPage(async (page, context, host) => {
            await page.GotoAsync(host.Url + "/ajustes");
            await page.GetByRole(AriaRole.Heading, new() { Name = "Fotos en este dispositivo", Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Liberar espacio", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByText("Las fotos de estudio seguirán aquí.", new() { Exact = false })).ToBeVisibleAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Cancelar", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Seguridad y dispositivos", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Crear código / QR", Exact = true }).WaitForAsync();
            await Assertions.Expect(page.GetByText("Caduca a los diez minutos", new() { Exact = false })).ToBeVisibleAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Revocar", Exact = true }).ClickAsync();
            var confirmation = page.GetByRole(AriaRole.Alertdialog);
            await Assertions.Expect(confirmation).ToBeVisibleAsync();
            await confirmation.GetByRole(AriaRole.Button, new() { Name = "Cancelar", Exact = true }).ClickAsync();
            await context.SetOfflineAsync(true); await page.GotoAsync(host.Url + "/ajustes");
            await page.GetByRole(AriaRole.Heading, new() { Name = "Fotos en este dispositivo", Exact = true }).WaitForAsync();
        });
    }

    [Fact]
    public async Task FailedSyncWithPendingChangesDoesNotLookSuccessful()
    {
        await WithEditorPage(async (page, context, host) => {
            await page.GotoAsync(host.Url + "/armario");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).WaitForAsync();
            await page.EvaluateAsync("""
                async () => { const m = await import('/js/wardrobe-indexeddb.js'); const e = JSON.parse(await m.read());
                    const o = {id:'OFAIL',name:'Pendiente',itemIds:['W001','W002','W003'],version:0,isDeleted:false}; e.state.outfits.OFAIL=o;
                    e.outbox.push({operationId:crypto.randomUUID(),deviceId:e.state.deviceId,entityKind:2,entityId:o.id,kind:0,baseVersion:0,clientChangedAtUtc:new Date().toISOString(),payloadJson:JSON.stringify(o)});
                    await m.saveSnapshot(JSON.stringify(e.state),JSON.stringify(e.outbox)); }
                """);
            await page.RouteAsync("**/api/sync/push", route => route.FulfillAsync(new() { Status = 500, ContentType = "application/json", Body = "{\"code\":\"test_failure\",\"message\":\"Test\"}" }));
            await page.ReloadAsync();
            await Assertions.Expect(page.GetByText("Revisa la sincronización", new() { Exact = false })).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByText("1 cambio pendiente", new() { Exact = false })).ToBeVisibleAsync();
            Assert.Equal(0, await page.GetByText("Al día", new() { Exact = true }).CountAsync());
        });
    }

    [Fact]
    public async Task MobileActionsRemainVisibleWithKeyboardAndLandscape()
    {
        await WithEditorPage(async (page, context, host) => {
            await page.GotoAsync(host.Url + "/armario");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).WaitForAsync();
            await Capture(page, "visual-families");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            await page.Locator("#garment-W002").ClickAsync();
            await Capture(page, "visual-garment-modal");
            await page.GetByRole(AriaRole.Tab, new() { Name = "Conjunto", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Cambiar parte de arriba", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Todas las armonías", Exact = true }).ClickAsync();
            await Capture(page, "visual-piece-picker");
            await page.Locator("#modal-candidate-Tops-W005").ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Cerrar detalle", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Descartar cambios", Exact = true }).ClickAsync();
            await page.GotoAsync(host.Url + "/crear-outfit");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            await page.Locator("#base-W002").ClickAsync();
            await CompleteSlot(page, "creator", "Tops", "W005", "Cambiar parte de arriba");
            await CompleteSlot(page, "creator", "Footwear", "W003", "Cambiar calzado");
            await page.GetByLabel("Nombre del outfit").FillAsync("Responsive");
            foreach (var viewport in new[] { (390,844), (844,390), (390,420) }) {
                await page.SetViewportSizeAsync(viewport.Item1, viewport.Item2);
                await page.GetByLabel("Nombre del outfit").FocusAsync();
                var save = page.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true });
                await save.ScrollIntoViewIfNeededAsync();
                var bounds = (await save.BoundingBoxAsync())!;
                Assert.True(bounds.Y >= 0 && bounds.Y + bounds.Height <= viewport.Item2, $"Guardar queda fuera de {viewport}: {bounds.Y}+{bounds.Height}");
                if (viewport.Item1 < 768) {
                    var nav = (await page.GetByRole(AriaRole.Navigation, new() { Name = "Navegación principal" }).BoundingBoxAsync())!;
                    Assert.True(bounds.Y + bounds.Height <= nav.Y, "La navegación inferior no debe tapar Guardar.");
                }
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= document.documentElement.clientWidth"));
                await Capture(page, $"visual-editor-{viewport.Item1}-{viewport.Item2}");
            }
            await page.SetViewportSizeAsync(390,844);
            await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true }).ScrollIntoViewIfNeededAsync();
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= document.documentElement.clientWidth"));
            await Capture(page, "visual-editor-text-200");
            await page.EvaluateAsync("document.documentElement.style.fontSize = ''");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Status).GetByText("Outfit guardado", new() { Exact = false }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Ver mis outfits", Exact = true }).ClickAsync();
            await page.Locator(".outfit-card").First.WaitForAsync(); await Capture(page, "visual-gallery");
            await page.GetByRole(AriaRole.Link, new() { Name = "Ajustes", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Fotos en este dispositivo", Exact = true }).WaitForAsync(); await Capture(page, "visual-settings");
        });
    }

    [Fact]
    public async Task EditorDisablesSaveWithoutName()
    {
        await WithEditorPage(async (page, context, host) => {
            await page.GotoAsync(host.Url + "/crear-outfit");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            await page.Locator("#base-W002").ClickAsync();
            await CompleteSlot(page, "creator", "Tops", "W005", "Cambiar parte de arriba");
            await CompleteSlot(page, "creator", "Footwear", "W003", "Cambiar calzado");
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true })).ToBeDisabledAsync();
        });
    }

    [Fact]
    public async Task PublishedOfflineEditSurvivesReloadAndSynchronizesLatestOnly()
    {
        await WithEditorPage(async (page, context, host) => {
            await page.GotoAsync(host.Url + "/crear-outfit");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            await page.Locator("#base-W002").ClickAsync();
            await CompleteSlot(page, "creator", "Tops", "W005", "Cambiar parte de arriba");
            await CompleteSlot(page, "creator", "Footwear", "W003", "Cambiar calzado");
            await context.SetOfflineAsync(true);
            await page.GetByLabel("Nombre del outfit").FillAsync("Primero");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Status).GetByText("Outfit guardado", new() { Exact = false }).WaitForAsync();
            var original = Assert.Single(await ReadOutfits(page));
            await CompleteSlot(page, "creator", "Tops", "W001", "Cambiar parte de arriba");
            await page.GetByLabel("Nombre del outfit").FillAsync("Último");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar cambios", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Status).GetByText("Outfit guardado", new() { Exact = false }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Ver mis outfits", Exact = true }).ClickAsync();
            await page.Locator("#outfit-" + original.Id).WaitForAsync(); await page.ReloadAsync();
            await page.Locator("#outfit-" + original.Id).WaitForAsync();
            var latest = Assert.Single(await ReadOutfits(page));
            Assert.Equal(original.Id, latest.Id); Assert.Equal("Último", latest.Name);
            Assert.Equal(new[] { "W001", "W002", "W003" }, latest.ItemIds.Order());
            await context.SetOfflineAsync(false); await page.ReloadAsync();
            await page.GetByText("Al día", new() { Exact = true }).WaitForAsync();
            using var client = new HttpClient { BaseAddress = new Uri(host.Url) };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", host.SessionToken);
            var pull = (await client.GetFromJsonAsync<Wardrobe.Contracts.SyncPullResponse>("/api/sync/pull?after=0"))!;
            var final = System.Text.Json.JsonSerializer.Deserialize<Wardrobe.Contracts.OutfitSnapshot>(pull.Changes.Last(c => c.EntityId == original.Id).PayloadJson, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
            Assert.Equal(original.Id, final.Id); Assert.Equal("Último", final.Name); Assert.Equal(latest.ItemIds.Order(), final.ItemIds.Order());
            Assert.Single(await ReadOutfits(page));
        });
    }

    private static async Task Capture(IPage page, string name)
    {
        var directory = Path.Combine(RepositoryRoot(), "artifacts"); Directory.CreateDirectory(directory);
        await page.ScreenshotAsync(new() { Path = Path.Combine(directory, name + ".png") });
    }

    private static async Task CompleteSlot(IPage page, string prefix, string slot, string id, string action)
    {
        await page.GetByRole(AriaRole.Button, new() { Name = action, Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Ver todas las prendas", Exact = true }).ClickAsync();
        await page.Locator($"#{prefix}-candidate-{slot}-{id}").ClickAsync();
    }

    [Fact]
    public async Task EditorTransitionsKeepFocusInsideDialog()
    {
        await WithEditorPage(async (page, context, host) => {
            await page.GotoAsync(host.Url + "/armario");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).WaitForAsync();
            await SeedOutfits(page);
            await page.GotoAsync(host.Url + "/outfits");
            await page.Locator("#outfit-OMISSING").ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog);
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Editar", Exact = true }).ClickAsync();
            await dialog.GetByRole(AriaRole.Heading, new() { Name = "Editar outfit", Exact = true }).WaitForAsync();
            Assert.True(await page.EvaluateAsync<bool>("document.querySelector('#outfit-dialog').contains(document.activeElement)"), "Editar debe trasladar el foco, no dejarlo en BODY.");
            await CompleteSlot(page, "gallery", "Bottoms", "W002", "Cambiar pantalón");
            Assert.True(await page.EvaluateAsync<bool>("document.querySelector('#outfit-dialog').contains(document.activeElement)"), "Elegir una alternativa debe mantener el foco dentro.");
            await page.Keyboard.PressAsync("Escape");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Seguir editando", Exact = true }).ClickAsync();
            Assert.True(await page.EvaluateAsync<bool>("document.querySelector('#outfit-dialog').contains(document.activeElement)"), "Cerrar el aviso no debe perder el foco.");
        });
    }

    [Fact]
    public async Task PickerFiltersExposeSelectedState()
    {
        await WithEditorPage(async (page, context, host) => {
            await page.GotoAsync(host.Url + "/crear-outfit");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            await page.Locator("#base-W002").ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Cambiar parte de arriba", Exact = true }).ClickAsync();
            var picker = page.Locator(".piece-picker");
            var all = picker.GetByRole(AriaRole.Button, new() { Name = "Todas las armonías", Exact = true });
            await all.ClickAsync();
            await Assertions.Expect(all).ToHaveAttributeAsync("aria-pressed", "true");
            Assert.Equal(1, await picker.Locator("[data-selected-marker]").CountAsync());
            await picker.GetByRole(AriaRole.Button, new() { Name = "Tonal", Exact = true }).ClickAsync();
            await Assertions.Expect(all).ToHaveAttributeAsync("aria-pressed", "false");
            Assert.Equal(1, await picker.GetByRole(AriaRole.Group, new() { Name = "Armonías", Exact = true }).Locator("[aria-pressed='true']").CountAsync());
        });
    }

    [Fact]
    public async Task PreviewPhotosOpenThePieceSelector()
    {
        await WithEditorPage(async (page, context, host) => {
            await page.GotoAsync(host.Url + "/crear-outfit");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            await page.Locator("#base-W002").ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Elegir parte de arriba", Exact = true }).ClickAsync(new() { Timeout = 2500 });
            await Assertions.Expect(page.Locator(".piece-picker")).ToBeVisibleAsync();
            Assert.Equal(0, await page.Locator(".editor-piece button button").CountAsync());
        });
    }

    private static async Task WithEditorPage(Func<IPage, IBrowserContext, PublishedPwaHost, Task> test,
        Dictionary<string, Wardrobe.Domain.GarmentStyleProfile>? profiles = null)
    {
        await using var host = await PublishedPwaHost.StartAsync(profiles);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        await using var context = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 390, Height = 844 } });
        await context.AddCookiesAsync([new Cookie { Name = "mi_ropero_session", Value = host.SessionToken, Url = host.Url }]);
        var page = await context.NewPageAsync(); page.SetDefaultTimeout(10_000);
        await page.GotoAsync(host.Url);
        await page.GetByRole(AriaRole.Heading, new() { Name = "Tu armario, también fuera de casa.", Exact = true }).WaitForAsync();
        await SeedTrustedDeviceAsync(page, host.DeviceId);
        try { await test(page, context, host); }
        catch (Exception error) { throw new Xunit.Sdk.XunitException($"{error}\nUI: {await page.Locator("body").InnerTextAsync()}\nServer: {host.ServerDiagnostics}"); }
    }

    [Fact]
    public async Task DesktopCodePairingDeliversRevocableSessionToLocalAppWithoutPasskey()
    {
        await using var host = await PublishedPwaHost.StartAsync();
        using var phone = new HttpClient { BaseAddress = new Uri(host.Url) };
        phone.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", host.SessionToken);
        var ticketResponse = await phone.PostAsJsonAsync("/api/devices/pairings", new { deviceName = "PC de prueba" });
        ticketResponse.EnsureSuccessStatusCode();
        var ticket = (await ticketResponse.Content.ReadFromJsonAsync<PairingTicket>())!;

        var portReservation = new TcpListener(IPAddress.Loopback, 0);
        portReservation.Start();
        var port = ((IPEndPoint)portReservation.LocalEndpoint).Port;
        portReservation.Stop();
        using var callback = new HttpListener();
        var callbackUrl = $"http://127.0.0.1:{port}/mi-ropero-pairing/";
        callback.Prefixes.Add(callbackUrl);
        callback.Start();
        var callbackTask = callback.GetContextAsync();
        var state = new string('a', 64);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });
        var page = await browser.NewPageAsync();
        await page.GotoAsync(host.Url + "/desktop-pair?redirect_uri=" + Uri.EscapeDataString(callbackUrl) + "&state=" + state);
        await page.GetByLabel("Código de emparejamiento").FillAsync(ticket.Token);
        await page.GetByRole(AriaRole.Button, new() { Name = "Conectar con código" }).ClickAsync();

        var context = await callbackTask.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal("POST", context.Request.HttpMethod);
        Assert.Equal(host.Url, context.Request.Headers["Origin"]);
        using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
        var body = await reader.ReadToEndAsync();
        var form = body.Split('&').Select(part => part.Split('=', 2))
            .ToDictionary(part => part[0], part => Uri.UnescapeDataString(part[1].Replace('+', ' ')));
        Assert.Equal(state, form["state"]);
        Assert.NotEqual(host.DeviceId, Guid.Parse(form["deviceId"]));
        Assert.False(string.IsNullOrWhiteSpace(form["deviceToken"]));
        context.Response.ContentType = "text/html; charset=utf-8";
        var confirmation = Encoding.UTF8.GetBytes("<html><body>Conexión de prueba confirmada.</body></html>");
        await context.Response.OutputStream.WriteAsync(confirmation);
        context.Response.Close();
        await page.GetByText("Conexión de prueba confirmada.").WaitForAsync();

        using var desktop = new HttpClient { BaseAddress = new Uri(host.Url) };
        desktop.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", form["deviceToken"]);
        Assert.Equal(HttpStatusCode.OK, (await desktop.GetAsync("/api/sync/pull?after=0")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await phone.DeleteAsync("/api/devices/" + form["deviceId"])).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await desktop.GetAsync("/api/sync/pull?after=0")).StatusCode);
    }

    [Fact]
    public async Task PublishedPwaShowsCachedArmarioAndQueuesOutfitWhenOffline()
    {
        await using var host = await PublishedPwaHost.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });
        await using var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = 390, Height = 844 }
        });
        await context.AddCookiesAsync([
            new Cookie
            {
                Name = "mi_ropero_session",
                Value = host.SessionToken,
                Url = host.Url.ToString()
            }
        ]);
        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(10_000);
        page.SetDefaultNavigationTimeout(10_000);
        var browserDiagnostics = new List<string>();
        page.Console += (_, message) =>
        {
            if (string.Equals(message.Type, "error", StringComparison.OrdinalIgnoreCase))
                browserDiagnostics.Add($"console: {message.Text}");
        };
        page.PageError += (_, error) => browserDiagnostics.Add($"page: {error}");
        page.Response += (_, response) =>
        {
            if (response.Status >= 400)
                browserDiagnostics.Add($"HTTP {response.Status}: {response.Url}");
        };

        await page.GotoAsync(host.Url);
        await SeedTrustedDeviceAsync(page, host.DeviceId);
        await page.GotoAsync(host.Url + "/armario");
        var greenShirt = page.GetByRole(AriaRole.Button, new() { Name = "Prueba Camisa verde" }).First;
        await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
        try
        {
            await greenShirt.WaitForAsync(new LocatorWaitForOptions { Timeout = 10_000 });
        }
        catch (TimeoutException)
        {
            throw new Xunit.Sdk.XunitException(
                $"La prenda de prueba no se mostró. Pantalla actual: {await page.Locator("body").InnerTextAsync()}\nDiagnóstico del navegador: {string.Join(" | ", browserDiagnostics)}\nDiagnóstico del servidor: {host.ServerDiagnostics}");
        }

        await greenShirt.ClickAsync();
        Assert.True(await page.GetByRole(AriaRole.Dialog).IsVisibleAsync());
        await page.GetByRole(AriaRole.Button, new() { Name = "Cerrar detalle" }).ClickAsync();

        var workerControlsPage = await page.EvaluateAsync<bool>("""
            async () => {
                const deadline = Date.now() + 10_000;
                while (Date.now() < deadline) {
                    const registrations = await navigator.serviceWorker.getRegistrations();
                    if (navigator.serviceWorker.controller && registrations.some(registration => registration.active)) return true;
                    await new Promise(resolve => setTimeout(resolve, 100));
                }
                return false;
            }
            """);
        Assert.True(workerControlsPage, "El service worker publicado no tomó control de la página en 10 segundos.");
        await context.SetOfflineAsync(true);
        await page.ReloadAsync();
        var armarioTitle = page.GetByRole(AriaRole.Heading, new() { Name = "Elige con calma." });
        await armarioTitle.WaitForAsync();
        Assert.True(await armarioTitle.IsVisibleAsync());

        await page.GotoAsync(host.Url + "/crear-outfit");
        await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Prueba Camisa verde" }).First.ClickAsync();
        await Assertions.Expect(page.Locator("[data-outfit-preview]")).ToHaveCountAsync(1);
        await CompleteSlot(page, "creator", "Bottoms", "W002", "Cambiar pantalón");
        await CompleteSlot(page, "creator", "Footwear", "W003", "Cambiar calzado");

        await page.GetByLabel("Nombre del outfit").FillAsync("Verde sin conexión");
        await page.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit" }).ClickAsync();

        var queuedChange = page.GetByText("1 cambio pendiente");
        try
        {
            await queuedChange.WaitForAsync();
        }
        catch (TimeoutException)
        {
            throw new Xunit.Sdk.XunitException($"El outfit no quedó en cola. Pantalla actual: {await page.Locator("body").InnerTextAsync()}");
        }
        Assert.True(await queuedChange.IsVisibleAsync());
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= document.documentElement.clientWidth"));

        var artifactDirectory = Path.Combine(RepositoryRoot(), "artifacts");
        Directory.CreateDirectory(artifactDirectory);
        var screenshotPath = Path.Combine(artifactDirectory, "pwa-mobile-offline.png");
        await page.ScreenshotAsync(new PageScreenshotOptions { Path = screenshotPath, FullPage = true });
        Assert.True(File.Exists(screenshotPath));
    }

    private static async Task SeedTrustedDeviceAsync(IPage page, Guid deviceId)
    {
        await page.EvaluateAsync("""
            async ([id]) => {
                const request = indexedDB.open('mi-ropero', 1);
                const database = await new Promise((resolve, reject) => {
                    request.onupgradeneeded = () => {
                        const db = request.result;
                        if (!db.objectStoreNames.contains('state')) db.createObjectStore('state', { keyPath: 'id' });
                        if (!db.objectStoreNames.contains('outbox')) db.createObjectStore('outbox', { keyPath: 'operationId' });
                        if (!db.objectStoreNames.contains('media-index')) db.createObjectStore('media-index', { keyPath: 'sha256' });
                    };
                    request.onsuccess = () => resolve(request.result);
                    request.onerror = () => reject(request.error);
                });
                const transaction = database.transaction('state', 'readwrite');
                transaction.objectStore('state').put({
                    id: 'snapshot',
                    value: { cursor: 0, deviceId: id, isOfflineEligible: true, garments: {}, outfits: {}, favoriteItemIds: [], wearHistory: [] }
                });
                await new Promise((resolve, reject) => {
                    transaction.oncomplete = resolve;
                    transaction.onerror = () => reject(transaction.error);
                    transaction.onabort = () => reject(transaction.error);
                });
                database.close();
            }
            """, new[] { deviceId.ToString("D") });
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Wardrobe.sln")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio del ropero.");
    }
}
