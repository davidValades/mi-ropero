using Microsoft.Playwright;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    private static ILocator VariationBar(IPage page) => page.GetByRole(AriaRole.Group, new() { Name = "Cambiar combinación", Exact = true });
    private static ILocator VariationAction(IPage page) => VariationBar(page).Locator("[data-change-selected]");
    private static async Task AssertNoHorizontalOverflow(IPage page)
    {
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= document.documentElement.clientWidth"),
            await page.EvaluateAsync<string>("""
                () => JSON.stringify([...document.querySelectorAll('body *')].filter(e => {
                    const r=e.getBoundingClientRect(); return r.width && (r.right>innerWidth+1 || r.left<0);
                }).map(e=>({tag:e.tagName,cls:e.className,box:e.getBoundingClientRect().toJSON(),text:e.textContent?.trim().slice(0,60)})))
                """));
    }
    private static async Task PickVariationMode(IPage page, string name)
    {
        await VariationBar(page).GetByRole(AriaRole.Button, new() { Name = "Modo de combinación", Exact = false }).ClickAsync();
        await page.GetByRole(AriaRole.Menuitemradio, new() { Name = name, Exact = false }).ClickAsync();
    }

    private static Task WithSelectivePage(Func<IPage, IBrowserContext, PublishedPwaHost, Task> test) => WithStylePage(new(), async (page, context, host) =>
    {
        // Controlled offline catalog only: two equivalent trousers and two equivalent shoes.
        await page.EvaluateAsync("""
            async ({navy, blue, cream}) => {
                const m = await import('/js/wardrobe-indexeddb.js'); const e = JSON.parse(await m.read());
                const g = e.state.garments;
                g.W001.primaryColor = navy; g.W002.primaryColor = blue; g.W003.primaryColor = cream;
                g.W009 = {...g.W002, id:'W009'}; g.W010 = {...g.W003, id:'W010'};
                e.state.garments = Object.fromEntries(['W001','W002','W003','W009','W010'].map(id => [id,g[id]]));
                await m.saveSnapshot(JSON.stringify(e.state), JSON.stringify(e.outbox));
            }
            """, new { navy = (int)ColorFamily.Navy, blue = (int)ColorFamily.LightBlue, cream = (int)ColorFamily.Cream });
        await page.ReloadAsync();
        await test(page, context, host);
    });

    [Fact]
    public async Task DropdownPreparesModeAndSelectedVariationCanBeUndoneAndSavedOffline()
    {
        await WithSelectivePage(async (page, context, host) =>
        {
            await page.GotoAsync(host.Url + "/crear-outfit");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            await page.Locator("#base-W001").ClickAsync();
            await CompleteSlot(page, "creator", "Bottoms", "W002", "Cambiar pantalón");
            await CompleteSlot(page, "creator", "Footwear", "W003", "Cambiar calzado");
            var bar = VariationBar(page);
            await Assertions.Expect(VariationAction(page)).ToBeDisabledAsync();
            Assert.Equal(0, await page.GetByRole(AriaRole.Group, new() { Name = "Armonía de color", Exact = true }).CountAsync());
            var before = await page.Locator("[data-outfit-preview]").InnerHTMLAsync();
            await PickVariationMode(page, "Tonal");
            Assert.Equal(before, await page.Locator("[data-outfit-preview]").InnerHTMLAsync());
            await Assertions.Expect(bar.GetByRole(AriaRole.Button, new() { Name = "Modo de combinación: Tonal" })).ToBeFocusedAsync();
            Assert.Equal(0, await page.Locator("[data-slot='Tops'] [data-select-change]").CountAsync());
            Assert.Equal(0, await page.Locator("[data-slot='Outerwear'] [data-select-change]").CountAsync());
            await page.GetByRole(AriaRole.Button, new() { Name = "Cambiar pantalón en la combinación", Exact = true }).ClickAsync();
            await Assertions.Expect(VariationAction(page)).ToHaveTextAsync("Cambiar solo pantalón");
            await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
            // Observe the real animation, but pause it before transport latency can
            // consume the entire highlight on a busy test runner.
            await page.Locator("[data-slot='Bottoms']").EvaluateAsync("""
                element => element.addEventListener('animationstart', () => {
                    for (const animation of element.getAnimations()) animation.pause();
                }, { once: true })
                """);
            await VariationAction(page).ClickAsync();
            await page.WaitForFunctionAsync("document.querySelector('[data-slot=Bottoms]').getAnimations().some(a => a.playState === 'paused')");
            Assert.NotEqual("none", await page.Locator("[data-slot='Bottoms']").EvaluateAsync<string>("e => getComputedStyle(e).boxShadow"));
            await page.Locator("[data-slot='Bottoms']").EvaluateAsync("e => e.getAnimations().forEach(a => a.play())");
            await page.WaitForFunctionAsync("getComputedStyle(document.querySelector('[data-slot=Bottoms]')).boxShadow === 'none'", null, new() { Timeout = 4000 });
            await Assertions.Expect(page.Locator("[data-slot='Bottoms']")).ToHaveAttributeAsync("data-garment-id", "W009");
            await Assertions.Expect(page.Locator("[data-slot='Footwear']")).ToHaveAttributeAsync("data-garment-id", "W003");
            await Assertions.Expect(page.Locator("[data-slot='Tops']")).ToHaveAttributeAsync("data-garment-id", "W001");
            await Assertions.Expect(page.Locator("[data-slot='Outerwear']")).Not.ToHaveAttributeAsync("data-garment-id", ".+");
            await page.GetByLabel("Nombre del outfit").FillAsync("Mi tonal sin conexión");
            await bar.GetByRole(AriaRole.Button, new() { Name = "Deshacer", Exact = true }).ClickAsync();
            await Assertions.Expect(page.Locator("[data-slot='Bottoms']")).ToHaveAttributeAsync("data-garment-id", "W002");
            await Assertions.Expect(page.GetByLabel("Nombre del outfit")).ToHaveValueAsync("Mi tonal sin conexión");
            await Assertions.Expect(bar.GetByRole(AriaRole.Button, new() { Name = "Deshacer", Exact = true })).ToBeDisabledAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Status).GetByText("Outfit guardado", new() { Exact = false }).WaitForAsync();
            var saved = Assert.Single(await ReadOutfits(page));
            Assert.Equal(new[] { "W001", "W002", "W003" }, saved.ItemIds.Order());
        });
    }

    [Theory]
    [InlineData(false, 320, 640, false)]
    [InlineData(false, 320, 844, true)]
    [InlineData(false, 390, 844, true)]
    [InlineData(false, 844, 390, false)]
    [InlineData(true, 390, 844, false)]
    [InlineData(true, 320, 844, true)]
    [InlineData(true, 390, 844, true)]
    [InlineData(true, 844, 390, false)]
    public async Task DropdownStaysWithinViewportAndSupportsKeyboard(bool modal, int width, int height, bool largeText)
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
            var trigger = VariationBar(page).GetByRole(AriaRole.Button, new() { Name = "Modo de combinación", Exact = false });
            await trigger.FocusAsync(); await page.Keyboard.PressAsync("Enter");
            await Assertions.Expect(trigger).ToHaveAttributeAsync("aria-expanded", "true");
            var menu = page.GetByRole(AriaRole.Menu, new() { Name = "Modo de combinación", Exact = true });
            var box = await menu.BoundingBoxAsync();
            Assert.True(box!.Y >= 0 && box.Y + box.Height <= height && box.X >= 0 && box.X + box.Width <= width,
                $"Menu ({box.X},{box.Y},{box.Width},{box.Height}) in {width}x{height}; trigger {await trigger.EvaluateAsync<string>("e => JSON.stringify(e.getBoundingClientRect().toJSON())")}");
            await Assertions.Expect(menu.GetByRole(AriaRole.Menuitemradio, new() { Name = "Fácil", Exact = false })).ToBeFocusedAsync();
            await page.Keyboard.PressAsync("ArrowDown");
            await Assertions.Expect(menu.GetByRole(AriaRole.Menuitemradio, new() { Name = "Tonal", Exact = false })).ToBeFocusedAsync();
            await page.Keyboard.PressAsync("Enter");
            await Assertions.Expect(trigger).ToHaveAttributeAsync("aria-expanded", "false");
            await Assertions.Expect(trigger).ToContainTextAsync("Tonal");
            await Assertions.Expect(trigger).ToBeFocusedAsync();
            await trigger.ClickAsync(); await page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(trigger).ToBeFocusedAsync();
            await Assertions.Expect(menu).ToHaveCountAsync(0);
            await AssertCombinationActionReachable(trigger);
            foreach (var tool in await VariationBar(page).Locator(".editor-combination-tools button").AllAsync())
                await AssertCombinationActionReachable(tool);
            Assert.True(await VariationAction(page).EvaluateAsync<bool>("""
                element => {
                    const node = element.firstChild;
                    const start = node.textContent.indexOf('cambiar');
                    const range = document.createRange();
                    range.setStart(node,start); range.setEnd(node,start+'cambiar'.length);
                    return range.getClientRects().length === 1;
                }
                """), "La palabra 'cambiar' no debe partirse ni con texto ampliado.");
            await AssertNoHorizontalOverflow(page);
            await Capture(page, $"selective-dropdown-{modal}-{width}-{height}-{largeText}");
        });
    }

    [Fact]
    public async Task KeyboardUndoReturnsFocusAndEscapeStillReachesModalGuard()
    {
        await WithSelectivePage(async (page, context, host) =>
        {
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            await page.Locator("#garment-W001").ClickAsync();
            await page.GetByRole(AriaRole.Tab, new() { Name = "Conjunto", Exact = true }).ClickAsync();
            await CompleteSlot(page, "modal", "Bottoms", "W002", "Cambiar pantalón");
            await page.GetByLabel("Nombre del outfit").FillAsync("Borrador pendiente de guardar");
            await PickVariationMode(page, "Tonal");
            await page.Locator("[data-slot='Bottoms'] [data-select-change]").ClickAsync();
            await VariationAction(page).ClickAsync();
            var undo = VariationBar(page).GetByRole(AriaRole.Button, new() { Name = "Deshacer", Exact = true });
            await Assertions.Expect(undo).ToBeEnabledAsync();
            await undo.FocusAsync(); await page.Keyboard.PressAsync("Enter");
            await Assertions.Expect(page.GetByLabel("Nombre del outfit")).ToHaveValueAsync("Borrador pendiente de guardar");
            await Assertions.Expect(VariationBar(page).GetByRole(AriaRole.Button, new() { Name = "Modo de combinación", Exact = false })).ToBeFocusedAsync();
            await page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("Tienes cambios sin guardar");
            await page.GetByRole(AriaRole.Button, new() { Name = "Descartar cambios", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(0);
        });
    }

    [Fact]
    public async Task NarrowLargeTextKeepsEnabledUndoAndSelectionToolsReachable()
    {
        await WithSelectivePage(async (page, context, host) =>
        {
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            await page.Locator("#garment-W001").ClickAsync();
            await page.GetByRole(AriaRole.Tab, new() { Name = "Conjunto", Exact = true }).ClickAsync();
            await CompleteSlot(page, "modal", "Bottoms", "W002", "Cambiar pantalón");
            await PickVariationMode(page, "Tonal");
            await page.Locator("[data-slot='Bottoms'] [data-select-change]").ClickAsync();
            await VariationAction(page).ClickAsync();
            await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
            await page.SetViewportSizeAsync(320, 844);
            var undo = VariationBar(page).GetByRole(AriaRole.Button, new() { Name = "Deshacer", Exact = true });
            await Assertions.Expect(undo).ToBeEnabledAsync();
            await AssertCombinationActionReachable(undo);
            await AssertCombinationActionReachable(VariationBar(page).GetByRole(AriaRole.Button, new() { Name = "Seleccionar todas", Exact = true }));
            await AssertNoHorizontalOverflow(page);
            await undo.ClickAsync();
            await Assertions.Expect(page.Locator("[data-slot='Bottoms']")).ToHaveAttributeAsync("data-garment-id", "W002");
            var name = page.GetByLabel("Nombre del outfit");
            await name.FillAsync("Mi outfit estrecho");
            await name.ScrollIntoViewIfNeededAsync();
            await AssertCombinationActionReachable(name);
            var save = page.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true });
            await save.ScrollIntoViewIfNeededAsync();
            await AssertCombinationActionReachable(save);
            await Capture(page, "selective-narrow-large-text-undo");
        });
    }

    [Theory]
    [InlineData(false, false)] [InlineData(true, false)]
    [InlineData(false, true)] [InlineData(true, true)]
    public async Task OpenDropdownKeepsFocusedOptionVisibleAfterRotation(bool largeText, bool withNotice)
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            await page.SetViewportSizeAsync(390, 844);
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            await page.Locator("#garment-W002").ClickAsync();
            await page.GetByRole(AriaRole.Tab, new() { Name = "Conjunto", Exact = true }).ClickAsync();
            if (withNotice)
            {
                await VariationBar(page).GetByRole(AriaRole.Button, new() { Name = "Seleccionar todas", Exact = true }).ClickAsync();
                await VariationAction(page).ClickAsync();
                await VariationBar(page).GetByRole(AriaRole.Status).WaitForAsync();
            }
            if (largeText) await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
            await VariationBar(page).GetByRole(AriaRole.Button, new() { Name = "Modo de combinación", Exact = false }).ClickAsync();
            await page.SetViewportSizeAsync(844, 390);
            var option = page.GetByRole(AriaRole.Menuitemradio, new() { Name = "Fácil", Exact = false });
            await Assertions.Expect(option).ToBeFocusedAsync();
            try { await page.WaitForFunctionAsync("""
                () => {
                    const menu=document.querySelector('.mode-menu');
                    if(!menu)return false;
                    const r=menu.getBoundingClientRect(), focused=document.activeElement;
                    const f=focused.getBoundingClientRect();
                    return r.top>=0 && r.bottom<=innerHeight && f.top>=r.top && f.bottom<=r.bottom &&
                        focused.contains(document.elementFromPoint(f.left+f.width/2,f.top+f.height/2));
                }
                """, null, new() { Timeout = 3000 }); }
            catch (TimeoutException)
            {
                await Capture(page, $"selective-rotation-failure-{largeText}-{withNotice}");
                Assert.Fail(await page.EvaluateAsync<string>("""
                    () => JSON.stringify({viewport:[innerWidth,innerHeight], active:document.activeElement.outerHTML,
                        layout:[document.querySelector('.mode-menu'),document.activeElement,
                            document.querySelector('.mode-trigger'),document.querySelector('.editor-combination-bar'),
                            document.querySelector('.outfit-editor'),document.querySelector('.garment-modal')].filter(Boolean)
                            .map(e=>({cls:e.className,box:e.getBoundingClientRect().toJSON(),height:getComputedStyle(e).maxHeight,
                                margin:getComputedStyle(e).scrollMarginBottom,scrollTop:e.scrollTop}))})
                    """));
            }
            await page.Keyboard.PressAsync("ArrowDown");
            await Assertions.Expect(page.GetByRole(AriaRole.Menuitemradio, new() { Name = "Tonal", Exact = false })).ToBeFocusedAsync();
        });
    }
}
