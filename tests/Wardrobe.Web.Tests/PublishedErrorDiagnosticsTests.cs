using Microsoft.Playwright;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task RendererFailureShowsExpandableLocalDiagnosticOnMobile()
    {
        await using var host = await PublishedPwaHost.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        await using var context = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 390, Height = 844 }, ServiceWorkers = ServiceWorkerPolicy.Block });
        await context.AddCookiesAsync([new() { Name = "mi_ropero_session", Value = host.SessionToken, Url = host.Url }]);
        var page = await context.NewPageAsync();
        await page.RouteAsync("**/Components/GarmentEditPhoto*.js", route => route.FulfillAsync(new()
        {
            ContentType = "application/javascript",
            Body = "export function initialize() { throw new Error('Diagnostic-probe <img src=x onerror=alert(1)>'); } export function dispose() {}"
        }));
        await page.GotoAsync(host.Url);
        await page.GetByRole(AriaRole.Heading, new() { Name = "Tu armario, también fuera de casa.", Exact = true }).WaitForAsync();
        await SeedTrustedDeviceAsync(page, host.DeviceId);
        await page.GotoAsync(host.Url + "/armario");
        await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
        await page.Locator("#garment-W002").ClickAsync();
        await Assertions.Expect(page.Locator("#blazor-error-ui")).ToBeVisibleAsync();
        await page.GetByText("Ver detalle del error", new() { Exact = true }).ClickAsync();
        var details = page.Locator("#error-diagnostic-text");
        await Assertions.Expect(details).ToBeVisibleAsync();
        await Assertions.Expect(details).ToContainTextAsync("Diagnostic-probe <img src=x onerror=alert(1)>");
        await Assertions.Expect(details).ToContainTextAsync("Ruta: /armario");
        Assert.Equal(0, await details.Locator("img").CountAsync());
        Assert.True(await details.EvaluateAsync<bool>("e => e.getBoundingClientRect().width <= innerWidth && e.scrollHeight >= e.clientHeight"));
        await page.GetByText("Ver detalle del error", new() { Exact = true }).ClickAsync();
        await page.Locator("#garment-dialog button").Last.FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator("#blazor-error-ui .reload")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator(".error-diagnostic-details summary")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(details).ToBeVisibleAsync();
    }
}
