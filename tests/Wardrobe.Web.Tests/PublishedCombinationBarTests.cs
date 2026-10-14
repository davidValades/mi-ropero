using Microsoft.Playwright;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    // Removing the floating action, or placing it under the mobile navigation,
    // must fail through the button's actual visibility/hit target after scrolling.
    [Theory]
    [InlineData(false, 320, 640, false)]
    [InlineData(false, 390, 844, false)]
    [InlineData(false, 844, 390, false)]
    [InlineData(false, 1280, 900, false)]
    [InlineData(true, 390, 844, false)]
    [InlineData(true, 844, 390, false)]
    [InlineData(true, 1280, 900, false)]
    [InlineData(false, 390, 844, true)]
    [InlineData(true, 390, 844, true)]
    public async Task FloatingCombinationActionStaysReachableWhileBrowsingPieces(bool modal, int width, int height, bool largeText)
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            await page.SetViewportSizeAsync(width, height);
            if (modal)
            {
                await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
                await page.Locator("#garment-W002").ClickAsync();
                await page.GetByRole(AriaRole.Tab, new() { Name = "Conjunto", Exact = true }).ClickAsync();
            }
            else await OpenStyleCreator(page, host);

            if (largeText) await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
            var action = VariationAction(page);
            await AssertCombinationActionReachable(action);
            await page.GetByRole(AriaRole.Button, new() { Name = "Cambiar parte de arriba", Exact = true }).ClickAsync();
            var picker = page.Locator(".piece-picker");
            await picker.GetByRole(AriaRole.Button, new() { Name = "Todas las armonías", Exact = true }).ClickAsync();
            await picker.Locator(".garment-card").Last.ScrollIntoViewIfNeededAsync();
            await AssertCombinationActionReachable(action);
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= document.documentElement.clientWidth"));
            await Capture(page, $"floating-combination-{(modal ? "modal" : "page")}-{width}-{height}-{(largeText ? "large-text" : "normal")}");
        });
    }

    [Fact]
    public async Task FloatingCombinationActionKeepsKeyboardFocusAndExplainsNoAlternative()
    {
        await WithStylePage(new() { ["W002"] = 3, ["W005"] = 3, ["W007"] = 3, ["W001"] = 0, ["W008"] = 0, ["W003"] = 0 }, async (page, context, host) =>
        {
            await OpenStyleCreator(page, host);
            await PickVariationMode(page, "Tonal");
            await VariationBar(page).GetByRole(AriaRole.Button, new() { Name = "Seleccionar todas", Exact = true }).ClickAsync();
            var bar = page.GetByRole(AriaRole.Group, new() { Name = "Cambiar combinación", Exact = true });
            var action = VariationAction(page);
            var before = await page.Locator("[data-outfit-preview]").InnerHTMLAsync();
            await action.FocusAsync();
            await page.Keyboard.PressAsync("Enter");
            await Assertions.Expect(action).ToBeFocusedAsync();
            Assert.Equal(before, await page.Locator("[data-outfit-preview]").InnerHTMLAsync());
            await Assertions.Expect(bar.GetByRole(AriaRole.Status)).ToContainTextAsync("No hay otra combinación disponible dentro de Tonal.");
            await AssertCombinationActionReachable(action);
        });
    }

    [Fact]
    public async Task FloatingCombinationActionShowsAndPreservesTonalMode()
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            await OpenStyleCreator(page, host);
            await PickVariationMode(page, "Tonal");
            var bar = page.GetByRole(AriaRole.Group, new() { Name = "Cambiar combinación", Exact = true });
            await bar.GetByRole(AriaRole.Button, new() { Name = "Seleccionar todas", Exact = true }).ClickAsync();
            var tonal = bar.GetByRole(AriaRole.Button, new() { Name = "Modo de combinación: Tonal", Exact = true });
            await Assertions.Expect(tonal).ToBeVisibleAsync();
            var before = await page.Locator("[data-outfit-preview]").InnerHTMLAsync();
            await VariationAction(page).ClickAsync();
            Assert.NotEqual(before, await page.Locator("[data-outfit-preview]").InnerHTMLAsync());
            await Assertions.Expect(tonal).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator("[data-slot='Bottoms']")).ToHaveAttributeAsync("data-garment-id", "W002");
        });
    }

    [Theory]
    [InlineData(390, 420)]
    [InlineData(844, 390)]
    public async Task FloatingCombinationActionDoesNotCoverSavingWithShortViewport(int width, int height)
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            await OpenStyleCreator(page, host);
            await CompleteSlot(page, "creator", "Tops", "W005", "Cambiar parte de arriba");
            await CompleteSlot(page, "creator", "Footwear", "W003", "Cambiar calzado");
            await page.SetViewportSizeAsync(width, height);
            await page.GetByLabel("Nombre del outfit").FillAsync("Barra sin solapamientos");
            var save = page.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true });
            await save.ScrollIntoViewIfNeededAsync();
            await Capture(page, $"floating-combination-save-{width}-{height}");
            await AssertCombinationActionReachable(save);
            await save.ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Status).GetByText("Outfit guardado", new() { Exact = false })).ToBeVisibleAsync();
        });
    }

    [Theory]
    [InlineData(false, 320, 640, false)]
    [InlineData(false, 390, 844, true)]
    [InlineData(true, 390, 844, true)]
    [InlineData(true, 844, 390, false)]
    public async Task FloatingCombinationBarKeepsFocusedCandidateLabelAccessible(bool modal, int width, int height, bool largeText)
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            await page.SetViewportSizeAsync(width, height);
            if (modal)
            {
                await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
                await page.Locator("#garment-W002").ClickAsync();
                await page.GetByRole(AriaRole.Tab, new() { Name = "Conjunto", Exact = true }).ClickAsync();
            }
            else await OpenStyleCreator(page, host);
            if (largeText) await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
            await page.GetByRole(AriaRole.Button, new() { Name = "Cambiar parte de arriba", Exact = true }).ClickAsync();
            var picker = page.Locator(".piece-picker");
            await picker.GetByRole(AriaRole.Button, new() { Name = "Todas las armonías", Exact = true }).ClickAsync();
            var candidate = picker.Locator(".garment-card").Last;
            await candidate.FocusAsync();
            await Capture(page, $"floating-candidate-focus-{modal}-{width}-{height}-{largeText}");
            var bar = await page.GetByRole(AriaRole.Group, new() { Name = "Cambiar combinación", Exact = true }).BoundingBoxAsync();
            var label = await candidate.Locator(".garment-card-copy").BoundingBoxAsync();
            Assert.True(label!.Y >= 0 && label.Y + label.Height <= bar!.Y,
                $"La etiqueta enfocada debe verse encima de la barra: etiqueta {label.Y}+{label.Height}, barra {bar!.Y}.");
            Assert.True(await candidate.Locator(".garment-card-copy").EvaluateAsync<bool>("""
                element => {
                    const r = element.getBoundingClientRect();
                    return element.closest('button').contains(document.elementFromPoint(r.left+r.width/2,r.top+r.height/2));
                }
                """));
            await Assertions.Expect(candidate).ToBeFocusedAsync();
            await page.Keyboard.PressAsync("Enter");
            await Assertions.Expect(page.Locator("[data-slot='Tops']")).ToHaveAttributeAsync("data-garment-id", "W009");
        });
    }

    [Fact]
    public async Task FloatingCombinationActionWorksWhenEditingSavedOutfitInModal()
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            await OpenStyleCreator(page, host);
            await CompleteSlot(page, "creator", "Tops", "W005", "Cambiar parte de arriba");
            await CompleteSlot(page, "creator", "Footwear", "W003", "Cambiar calzado");
            await page.GetByLabel("Nombre del outfit").FillAsync("Editar con barra flotante");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Status).GetByText("Outfit guardado", new() { Exact = false }).WaitForAsync();
            var savedOutfit = Assert.Single(await ReadOutfits(page));
            await page.GetByRole(AriaRole.Link, new() { Name = "Ver mis outfits", Exact = true }).ClickAsync();
            await page.Locator("#outfit-" + savedOutfit.Id).ClickAsync();
            await page.SetViewportSizeAsync(844, 390);
            var dialog = page.GetByRole(AriaRole.Dialog);
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Editar", Exact = true }).ClickAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Seleccionar todas", Exact = true }).ClickAsync();
            var action = VariationAction(page);
            await AssertCombinationActionReachable(action);
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Cambiar calzado", Exact = true }).ClickAsync();
            await page.Locator(".piece-picker .garment-card").Last.FocusAsync();
            await AssertCombinationActionReachable(action);
            await action.ClickAsync();
            await Assertions.Expect(dialog.Locator("[data-slot='Tops']")).ToHaveAttributeAsync("data-garment-id", "W005");
            Assert.Single(await ReadOutfits(page));
        });
    }

    private static async Task AssertCombinationActionReachable(ILocator action)
    {
        var reachable = await action.EvaluateAsync<bool>("""
            element => {
                const r = element.getBoundingClientRect();
                const x = r.left + r.width / 2, y = r.top + r.height / 2;
                return r.width > 0 && r.height >= 44 && r.left >= 0 && r.right <= innerWidth &&
                    r.top >= 0 && r.bottom <= innerHeight && element.contains(document.elementFromPoint(x, y));
            }
            """);
        var diagnostic = reachable ? "" : await action.EvaluateAsync<string>("""
            element => {
                const r = element.getBoundingClientRect();
                return JSON.stringify({bounds:r.toJSON(), viewport:[innerWidth,innerHeight],
                    hit:document.elementFromPoint(r.left+r.width/2,r.top+r.height/2)?.outerHTML,
                    layout:[element.closest('.editor-combination-bar'),element.closest('.outfit-editor'),
                        element.closest('.garment-modal'),document.querySelector('.app-navigation')].filter(Boolean).map(e=>({
                            cls:e.className,box:e.getBoundingClientRect().toJSON(),bottom:getComputedStyle(e).bottom,
                            padding:getComputedStyle(e).padding,position:getComputedStyle(e).position,
                            gap:getComputedStyle(e).getPropertyValue('--editor-navigation-gap')}))});
            }
            """);
        Assert.True(reachable, "La acción debe quedar visible y libre de la navegación, el modal y otros controles después de hacer scroll. " + diagnostic);
    }
}
