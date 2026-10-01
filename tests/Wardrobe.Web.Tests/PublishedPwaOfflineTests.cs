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
