using Microsoft.Playwright;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WebKitEnteringGarmentEditorDoesNotRaiseRendererError(bool delayPhotoModule)
    {
        await using var host = await PublishedPwaHost.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Webkit.LaunchAsync(new() { Headless = true });
        await using var context = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 390, Height = 844 }, HasTouch = true, IsMobile = true, ServiceWorkers = ServiceWorkerPolicy.Block });
        await context.AddCookiesAsync([new() { Name = "mi_ropero_session", Value = host.SessionToken, Url = host.Url }]);
        var page = await context.NewPageAsync();
        if (delayPhotoModule)
            await page.RouteAsync("**/Components/GarmentEditPhoto*.js", async route =>
            {
                var response = await route.FetchAsync();
                await route.FulfillAsync(new() { Response = response, Body = "await new Promise(resolve => { window.releaseGarmentPhotoModule = resolve; });\n" + await response.TextAsync() });
            });
        var errors = new List<string>();
        page.Console += (_, message) => { if (message.Type == "error") errors.Add(message.Text); };
        page.PageError += (_, error) => errors.Add(error);
        await page.GotoAsync(host.Url);
        await page.GetByRole(AriaRole.Heading, new() { Name = "Tu armario, también fuera de casa.", Exact = true }).WaitForAsync();
        await SeedTrustedDeviceAsync(page, host.DeviceId);
        await page.GotoAsync(host.Url + "/armario");
        await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
        await page.Locator("#garment-W002").ClickAsync();
        if (delayPhotoModule) await page.WaitForFunctionAsync("typeof window.releaseGarmentPhotoModule === 'function'");
        await page.Locator(".information-heading button").ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Combobox, new() { Name = "Marca", Exact = true })).ToBeVisibleAsync();
        await page.GetByLabel("Modelo", new() { Exact = true }).FillAsync("Modelo de prueba");
        if (delayPhotoModule)
        {
            await page.EvaluateAsync("window.releaseGarmentPhotoModule()");
            await page.WaitForFunctionAsync("!!document.querySelector('.garment-metadata-editor [data-edit-photo]')?.style.getPropertyValue('--edit-photo-width')");
        }
        Assert.False(await page.Locator("#blazor-error-ui").IsVisibleAsync(), string.Join("\n", errors));
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpeningAndEditingGarmentKeepsGlobalErrorBannerHidden(bool save)
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            var errors = new List<string>();
            page.Console += (_, message) =>
            {
                // Offline photo/network requests may fail; renderer exceptions must never be ignored.
                if (message.Type == "error" && !message.Text.StartsWith("Failed to load resource:", StringComparison.Ordinal)) errors.Add(message.Text);
            };
            page.PageError += (_, error) => errors.Add(error);
            await EnsureGarmentCardsAsync(page);
            for (var i = 0; i < 3; i++)
            {
                await page.Locator("#garment-W002").ClickAsync();
                await Assertions.Expect(page.Locator(".garment-information [data-edit-photo]")).ToBeVisibleAsync();
                await page.Locator(".information-heading button").ClickAsync();
                await Assertions.Expect(page.GetByRole(AriaRole.Combobox, new() { Name = "Marca", Exact = true })).ToBeVisibleAsync();
                await page.GetByRole(AriaRole.Combobox, new() { Name = "Marca", Exact = true }).FillAsync("sca");
                await Assertions.Expect(page.GetByRole(AriaRole.Option, new() { Name = "Scalpers", Exact = false })).ToBeVisibleAsync();
                Assert.False(await page.Locator("#blazor-error-ui").IsVisibleAsync(), string.Join("\n", errors));
                if (save)
                {
                    await page.GetByRole(AriaRole.Option, new() { Name = "Scalpers", Exact = false }).ClickAsync();
                    await page.GetByRole(AriaRole.Button, new() { Name = "Guardar información", Exact = true }).ClickAsync();
                }
                else
                {
                    await page.GetByRole(AriaRole.Button, new() { Name = "Cancelar", Exact = true }).ClickAsync();
                    await page.GetByRole(AriaRole.Button, new() { Name = "Descartar cambios", Exact = true }).ClickAsync();
                }
                await Assertions.Expect(page.Locator(".garment-information")).ToBeVisibleAsync();
                await Assertions.Expect(page.Locator("#garment-modal-title")).ToContainTextAsync(save ? "Scalpers" : "Prueba");
                await page.GetByRole(AriaRole.Button, new() { Name = "Cerrar detalle", Exact = true }).ClickAsync();
                await Assertions.Expect(page.Locator("#garment-dialog")).ToHaveCountAsync(0);
                Assert.False(await page.Locator("#blazor-error-ui").IsVisibleAsync(), string.Join("\n", errors));
            }
            Assert.Empty(errors);
        });
    }
}
