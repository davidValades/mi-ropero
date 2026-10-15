using Microsoft.Playwright;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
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
