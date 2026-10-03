using System.Text.Json;
using Microsoft.Playwright;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    private static Task WithStylePage(Dictionary<string, int> profiles, Func<IPage, IBrowserContext, PublishedPwaHost, Task> test,
        bool nullModel = false) => WithEditorPage(async (page, context, host) =>
    {
        await page.GotoAsync(host.Url + "/armario");
        await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
        await page.Locator("#garment-W002").WaitForAsync();
        await page.Locator("#garment-W003 img").WaitForAsync();
        await page.WaitForFunctionAsync("!!navigator.serviceWorker.controller");
        await context.SetOfflineAsync(true);
        await page.EvaluateAsync("""
            async ({profiles, nullModel}) => {
                const m = await import('/js/wardrobe-indexeddb.js'); const e = JSON.parse(await m.read());
                for (const item of Object.values(e.state.garments)) item.styleProfile = profiles[item.id] ?? 2;
                if (nullModel) e.state.garments.W002.model = null;
                await m.saveSnapshot(JSON.stringify(e.state), JSON.stringify(e.outbox));
            }
            """, new { profiles, nullModel });
        await page.ReloadAsync();
        await test(page, context, host);
    });

    private static async Task OpenStyleCreator(IPage page, PublishedPwaHost host)
    {
        await page.GotoAsync(host.Url + "/crear-outfit");
        await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
        await page.Locator("#base-W002").ClickAsync();
        await page.Locator("[data-outfit-preview]").WaitForAsync();
    }

    [Fact]
    public async Task OccasionPickerSeparatesColorStrategiesFromManualCatalog()
    {
        await WithStylePage(new() { ["W002"] = 3, ["W001"] = 3, ["W003"] = 1, ["W007"] = 4 }, async (page, context, host) =>
        {
            await OpenStyleCreator(page, host);
            await page.GetByRole(AriaRole.Button, new() { Name = "Cambiar calzado", Exact = true }).ClickAsync();
            var picker = page.Locator(".piece-picker");
            await picker.GetByRole(AriaRole.Button, new() { Name = "Todas las armonías", Exact = true }).ClickAsync();
            Assert.Equal(0, await page.Locator("#creator-candidate-Footwear-W003").CountAsync());
            await picker.GetByRole(AriaRole.Button, new() { Name = "Ver todas las prendas", Exact = true }).ClickAsync();
            await page.Locator("#creator-candidate-Footwear-W003 img").WaitForAsync();
            await page.Locator("#creator-candidate-Footwear-W003").ClickAsync();
            await Assertions.Expect(page.Locator("[data-slot='Footwear']")).ToHaveAttributeAsync("data-garment-id", "W003");
            await Assertions.Expect(page.Locator("[data-style-notice]")).ToBeVisibleAsync();
            await page.GetByLabel("Nombre del outfit").FillAsync("Mi elección manual");
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true })).ToBeEnabledAsync();
        });
    }

    [Fact]
    public async Task NoReviewedFootwearShowsGapInsteadOfFiller()
    {
        await WithStylePage(new() { ["W002"] = 3, ["W001"] = 3, ["W003"] = 0, ["W007"] = 0 }, async (page, context, host) =>
        {
            await OpenStyleCreator(page, host);
            Assert.Null(await page.Locator("[data-slot='Footwear']").GetAttributeAsync("data-garment-id"));
            await page.GetByRole(AriaRole.Button, new() { Name = "Cambiar calzado", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByText("Faltan prendas revisadas para esta combinación.", new() { Exact = true })).ToBeVisibleAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todas las prendas", Exact = true }).ClickAsync();
            await page.Locator("#creator-candidate-Footwear-W003").ClickAsync();
            await Assertions.Expect(page.GetByText("Estilo pendiente de revisar.", new() { Exact = false })).ToBeVisibleAsync();
        });
    }

    [Fact]
    public async Task OccasionControlsExposeSelectedStateAndKeepFocus()
    {
        await WithStylePage(new() { ["W002"] = 3, ["W001"] = 3, ["W007"] = 3 }, async (page, context, host) =>
        {
            await OpenStyleCreator(page, host);
            var occasions = page.GetByRole(AriaRole.Group, new() { Name = "Ocasión", Exact = true });
            await Assertions.Expect(occasions.GetByRole(AriaRole.Button, new() { Name = "Arreglado", Exact = false })).ToHaveAttributeAsync("aria-pressed", "true");
            var daily = occasions.GetByRole(AriaRole.Button, new() { Name = "Diario", Exact = false });
            await daily.FocusAsync(); await page.Keyboard.PressAsync("Enter");
            await Assertions.Expect(daily).ToBeFocusedAsync();
            await Assertions.Expect(daily).ToHaveAttributeAsync("aria-pressed", "true");
            Assert.Equal(1, await occasions.Locator("[data-selected-marker]").CountAsync());
            foreach (var size in new[] { (390, 844), (844, 390), (1280, 900) })
            {
                await page.SetViewportSizeAsync(size.Item1, size.Item2);
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= document.documentElement.clientWidth"));
                await Capture(page, $"style-editor-{size.Item1}-{size.Item2}");
            }
            await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= document.documentElement.clientWidth"));
            await Capture(page, "style-editor-text-200");
        });
    }

    [Fact]
    public async Task ProfileIsVisibleInGarmentDetails()
    {
        await WithStylePage(new() { ["W002"] = 3 }, async (page, context, host) =>
        {
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            await page.Locator("#garment-W002").ClickAsync();
            await page.GetByText("Datos y otras fotos", new() { Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Dialog).GetByText("Casual arreglado", new() { Exact = true })).ToBeVisibleAsync();
        });
    }

    [Fact]
    public async Task SelectedLegacyModelNullHasRealLabel()
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            await OpenStyleCreator(page, host);
            await Assertions.Expect(page.Locator("[data-slot='Bottoms'] p")).ToHaveTextAsync("Chino · Prueba");
        }, nullModel: true);
    }

    [Fact]
    public async Task TonalAnotherCombinationKeepsModeAndBaseInPublishedBrowser()
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            await OpenStyleCreator(page, host);
            var tonal = page.GetByRole(AriaRole.Group, new() { Name = "Armonía de color", Exact = true })
                .GetByRole(AriaRole.Button, new() { Name = "Tonal", Exact = false });
            await tonal.ClickAsync();
            var before = await page.Locator("[data-outfit-preview]").InnerHTMLAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Otra combinación", Exact = true }).ClickAsync();
            await Assertions.Expect(tonal).ToHaveAttributeAsync("aria-pressed", "true");
            Assert.NotEqual(before, await page.Locator("[data-outfit-preview]").InnerHTMLAsync());
            await Assertions.Expect(page.Locator("[data-slot='Bottoms']")).ToHaveAttributeAsync("data-garment-id", "W002");
        });
    }
}
