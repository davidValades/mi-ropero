using Microsoft.Playwright;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class PublishedPasswordSignInTests
{
    [Fact]
    public async Task MobileBrowserCanUsePasswordWithoutPasskeyAndOpenSyncedWardrobe()
    {
        await using var host = await PublishedPwaHost.StartAsync();
        var password = Guid.NewGuid().ToString("N");
        await host.EnableTestPasswordAsync(password);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        await using var context = await browser.NewContextAsync(new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, IsMobile = true, HasTouch = true,
            ServiceWorkers = ServiceWorkerPolicy.Block
        });
        var page = await context.NewPageAsync();
        var passkeyRequests = 0;
        page.Request += (_, request) =>
        {
            if (request.Url.EndsWith("/api/auth/begin", StringComparison.Ordinal)) passkeyRequests++;
        };
        await page.GotoAsync(host.Url + "/signin");
        var input = page.GetByLabel("Contraseña", new() { Exact = true });
        await input.WaitForAsync();
        Assert.Equal(string.Empty, await input.InputValueAsync());
        Assert.True(await input.EvaluateAsync<bool>("el => parseFloat(getComputedStyle(el).fontSize) >= 16"));
        await input.FillAsync("wrong");
        await page.GetByRole(AriaRole.Button, new() { Name = "Entrar con contraseña", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Alert).GetByText("La contraseña no es correcta.").WaitForAsync();
        Assert.Equal(string.Empty, await input.InputValueAsync());
        await input.FillAsync(password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Entrar con contraseña", Exact = true }).ClickAsync();
        await page.GetByText("Este dispositivo ya puede consultar tu copia privada sin conexión.").WaitForAsync();
        var cookies = await context.CookiesAsync();
        var session = Assert.Single(cookies, cookie => cookie.Name == "mi_ropero_session");
        Assert.True(session.HttpOnly);
        Assert.True(session.Secure);
        await page.GetByRole(AriaRole.Link, new() { Name = "Abrir mi armario", Exact = true }).ClickAsync();
        await page.Locator("[data-page-surface]").WaitForAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
        await page.Locator("#garment-W001").WaitForAsync();
        Assert.True(await page.Locator(".garment-card").CountAsync() >= 2);
        Assert.Equal(0, passkeyRequests);
        Assert.DoesNotContain(password, await page.EvaluateAsync<string>("async () => { const {read}=await import('/js/wardrobe-indexeddb.js'); return JSON.stringify(await read()); }"));
        var proof = Path.Combine(FindRepositoryRoot(), "artifacts", "password-access", "mobile-password-signin.png");
        await page.GotoAsync(host.Url + "/signin");
        await input.WaitForAsync();
        await page.GetByText("Acceso privado", new() { Exact = true }).ClickAsync();
        await page.ScreenshotAsync(new() { Path = proof, FullPage = true });
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Wardrobe.sln"))) return directory.FullName;
        throw new DirectoryNotFoundException("No se encuentra el repositorio de pruebas.");
    }
}
