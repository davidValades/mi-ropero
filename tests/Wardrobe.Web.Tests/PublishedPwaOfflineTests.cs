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

public sealed class PublishedPwaOfflineTests
{
    [Fact]
    public async Task StudioPhotoCannotReuseOldImageAfterMissingOrDelayedLoad()
    {
        await using var host = await PublishedPwaHost.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        await using var context = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 390, Height = 844 } });
        await context.AddCookiesAsync([new Cookie { Name = "mi_ropero_session", Value = host.SessionToken, Url = host.Url }]);
        var page = await context.NewPageAsync();
        await page.GotoAsync(host.Url); await SeedTrustedDeviceAsync(page, host.DeviceId);
        await page.GotoAsync(host.Url + "/armario");
        await page.GetByRole(AriaRole.Button, new() { Name = "Pantalones", Exact = false }).ClickAsync();
        await page.Locator("#garment-W002 img").WaitForAsync();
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
        await using var host = await PublishedPwaHost.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        await using var context = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 390, Height = 844 } });
        await context.AddCookiesAsync([new Cookie { Name = "mi_ropero_session", Value = host.SessionToken, Url = host.Url }]);
        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(10_000);
        await page.GotoAsync(host.Url);
        await SeedTrustedDeviceAsync(page, host.DeviceId);
        await page.GotoAsync(host.Url + "/crear-outfit");
        await page.Locator("#base-W001").ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Armario", Exact = true }).Last.ClickAsync();
        await page.Locator("#garment-W002").ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog);
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Combinar", Exact = true }).ClickAsync();
        var proposals = dialog.GetByLabel("Propuestas con esta prenda");
        Assert.Equal(3, await proposals.Locator("details").CountAsync());
        Assert.True(await proposals.Locator("img").CountAsync() >= 3);
        var cardBounds = (await proposals.Locator("details[open] .garment-card").First.BoundingBoxAsync())!;
        var modalBounds = (await dialog.BoundingBoxAsync())!;
        Assert.True(cardBounds.Width < modalBounds.Width / 2, "Las fotos de las propuestas deben verse juntas, no apiladas a tamaño completo.");
        var draft = dialog.GetByLabel("Tu outfit con esta prenda");
        Assert.Equal(3, await draft.Locator(".garment-card").CountAsync());
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Añadir abrigo opcional" }).ClickAsync();
        await dialog.Locator("#modal-candidate-Outerwear-W006").ClickAsync();
        Assert.Equal(4, await draft.Locator(".garment-card").CountAsync());
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Quitar abrigo" }).ClickAsync();
        Assert.Equal(3, await draft.Locator(".garment-card").CountAsync());
        await context.SetOfflineAsync(true);
        await dialog.GetByLabel("Nombre del outfit").FillAsync("Pantalón desde el modal");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true }).ClickAsync();
        await dialog.GetByRole(AriaRole.Status).GetByText("Outfit guardado", new() { Exact = false }).WaitForAsync();
        Assert.Equal(host.Url + "/armario", page.Url);
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Cerrar detalle" }).ClickAsync();
        await page.Locator("#garment-W004").ClickAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Combinar", Exact = true }).ClickAsync();
        Assert.Equal(3, await draft.Locator(".garment-card").CountAsync());
        Assert.Equal(0, await dialog.GetByRole(AriaRole.Button, new() { Name = "Añadir abrigo opcional" }).CountAsync());
        Assert.Equal(0, await draft.Locator("[data-slot='Bottoms']").CountAsync());
        Assert.Equal(1, await draft.Locator("[data-slot='Swimwear'] .garment-card").CountAsync());
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Cambiar parte de arriba", Exact = true }).ClickAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Equilibradas", Exact = true }).ClickAsync();
        await dialog.Locator("#modal-candidate-Tops-W005").ClickAsync();
        Assert.Equal(1, await draft.Locator("#modal-selected-Tops-W005").CountAsync());
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Fotos y datos", Exact = true }).ClickAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Combinar", Exact = true }).ClickAsync();
        Assert.Equal(1, await draft.Locator("#modal-selected-Tops-W005").CountAsync());
        await dialog.GetByLabel("Nombre del outfit").FillAsync("Playa sin conexión");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true }).ClickAsync();
        await dialog.GetByRole(AriaRole.Status).GetByText("Outfit guardado", new() { Exact = false }).WaitForAsync();
        var saved = await page.EvaluateAsync<string[]>("""
            async () => {
                const db = await new Promise((resolve, reject) => {
                    const r = indexedDB.open('mi-ropero', 1); r.onsuccess = () => resolve(r.result); r.onerror = () => reject(r.error);
                });
                const snapshot = await new Promise((resolve, reject) => {
                    const r = db.transaction('state').objectStore('state').get('snapshot');
                    r.onsuccess = () => resolve(r.result.value); r.onerror = () => reject(r.error);
                });
                db.close();
                return Object.values(snapshot.outfits).filter(o => o.name === 'Playa sin conexión')[0].itemIds;
            }
            """);
        Assert.Equal(new[] { "W003", "W004", "W005" }, saved.Order());
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Cambiar parte de arriba", Exact = true }).ClickAsync();
        var unrated = dialog.Locator("details").Filter(new() { HasText = "Sin guía de color" }).Last;
        await unrated.Locator("summary").ClickAsync();
        await unrated.Locator("#modal-candidate-Tops-W009").ClickAsync();
        Assert.Equal(0, await draft.Locator("#modal-selected-Tops-W009 img").CountAsync());
        Assert.Equal(1, await draft.Locator("#modal-selected-Tops-W009 .garment-image-placeholder").CountAsync());
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= document.documentElement.clientWidth"));
        Directory.CreateDirectory(Path.Combine(RepositoryRoot(), "artifacts"));
        await page.ScreenshotAsync(new() { Path = Path.Combine(RepositoryRoot(), "artifacts", "pwa-modal-outfit-mobile.png") });
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Cerrar detalle" }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Crear outfit", Exact = true }).Last.ClickAsync();
        Assert.Equal("W001", await page.Locator(".base-summary strong").InnerTextAsync());
        await page.GetByText("2 cambios pendientes", new() { Exact = true }).WaitForAsync();
        await context.SetOfflineAsync(false);
        await page.ReloadAsync();
        await page.GetByRole(AriaRole.Heading, new() { Name = "Empieza por una prenda." }).WaitForAsync();
        await page.GetByText("2 cambios pendientes", new() { Exact = true }).WaitForAsync(new() { State = WaitForSelectorState.Detached });
        using var client = new HttpClient { BaseAddress = new Uri(host.Url) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", host.SessionToken);
        var response = await client.GetStringAsync("/api/sync/pull?after=0");
        Assert.Contains("Playa sin conexi", response);
        Assert.Contains("Pantal", response);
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

        await page.GetByRole(AriaRole.Link, new() { Name = "Crear outfit" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Prueba Camisa verde" }).First.ClickAsync();
        var proposals = page.GetByLabel("Propuestas de combinación");
        Assert.True(await proposals.GetByText("Fácil y equilibrada").IsVisibleAsync());
        Assert.True(await proposals.GetByText("Tonal y análoga").IsVisibleAsync());
        Assert.True(await proposals.GetByText("Contraste medido").IsVisibleAsync());

        await page.Locator("#outfit-name").FillAsync("Verde sin conexión");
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
