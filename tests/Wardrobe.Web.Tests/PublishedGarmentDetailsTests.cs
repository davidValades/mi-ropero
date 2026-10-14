using Microsoft.Playwright;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    private static async Task EnsureGarmentCardsAsync(IPage page)
    {
        if (await page.Locator("#garment-W002").CountAsync() == 0)
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
        await page.Locator("#garment-W002").WaitForAsync();
    }

    [Fact]
    public async Task MidnightRefreshOffersRegisterTodayInsteadOfYesterdayUndo()
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            // JS interop caches the callable; change its clock value, not its identity.
            await page.EvaluateAsync("()=>{window.__wardrobeTestDate='2026-10-05';window.wardrobeUi.localDate=()=>window.__wardrobeTestDate;}");
            await EnsureGarmentCardsAsync(page); await page.Locator("#garment-W002").ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "La he usado hoy", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar uso", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name="Deshacer uso de hoy", Exact=true })).ToBeVisibleAsync();
            await page.EvaluateAsync("()=>{window.__wardrobeTestDate='2026-10-06';window.dispatchEvent(new Event('focus'));}");
            await Assertions.Expect(page.GetByRole(AriaRole.Button,new(){Name="La he usado hoy",Exact=true})).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator("[data-wear-count]")).ToHaveTextAsync("1");
        });
    }
    [Fact]
    public async Task InformationAndOutfitTabsPreserveMarkedPiecesAndUndoSession()
    {
        await WithSelectivePage(async (page, context, host) =>
        {
            await EnsureGarmentCardsAsync(page); await page.Locator("#garment-W001").ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog);
            await Assertions.Expect(dialog.GetByRole(AriaRole.Tab, new() { Name = "Información", Exact = true })).ToHaveAttributeAsync("aria-selected", "true");
            await dialog.GetByRole(AriaRole.Tab, new() { Name = "Conjunto", Exact = true }).ClickAsync();
            await page.Locator("#modal-editor").WaitForAsync();
            await CompleteSlot(page, "modal", "Bottoms", "W002", "Cambiar pantalón");
            await CompleteSlot(page, "modal", "Footwear", "W003", "Cambiar calzado");
            await PickVariationMode(page, "Tonal");
            var marked = page.Locator("[data-slot='Bottoms'] [data-select-change]");
            var unmarked = page.Locator("[data-slot='Footwear'] [data-select-change]");
            await marked.ClickAsync();
            await VariationAction(page).ClickAsync();
            await Assertions.Expect(page.Locator("[data-slot='Bottoms']")).ToHaveAttributeAsync("data-garment-id", "W009");
            var undo = VariationBar(page).GetByRole(AriaRole.Button, new() { Name = "Deshacer", Exact = true });
            await Assertions.Expect(undo).ToBeEnabledAsync();
            await Assertions.Expect(page.Locator(".editor-preview .garment-image-frame[aria-busy='true']")).ToHaveCountAsync(0);
            var preview = await page.Locator("[data-outfit-preview]").InnerHTMLAsync();
            var name = page.Locator("#modal-outfit-name");
            await name.FillAsync("Mi camisa tonal");
            await dialog.GetByRole(AriaRole.Tab, new() { Name = "Información", Exact = true }).ClickAsync();
            await dialog.GetByRole(AriaRole.Tab, new() { Name = "Conjunto", Exact = true }).ClickAsync();
            Assert.Equal(preview, await page.Locator("[data-outfit-preview]").InnerHTMLAsync());
            await Assertions.Expect(undo).ToBeEnabledAsync();
            await Assertions.Expect(marked).ToHaveAttributeAsync("aria-pressed", "true");
            await Assertions.Expect(unmarked).ToHaveAttributeAsync("aria-pressed", "false");
            await Assertions.Expect(name).ToHaveValueAsync("Mi camisa tonal");
            await Assertions.Expect(page.Locator(".mode-trigger")).ToContainTextAsync("Tonal");
            await undo.ClickAsync();
            await Assertions.Expect(page.Locator("[data-slot='Bottoms']")).ToHaveAttributeAsync("data-garment-id", "W002");
            await Assertions.Expect(page.Locator("[data-slot='Footwear']")).ToHaveAttributeAsync("data-garment-id", "W003");
            await Assertions.Expect(name).ToHaveValueAsync("Mi camisa tonal");
        });
    }

    [Fact]
    public async Task InformationShowsCostAndNoOriginalFallback()
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            await page.EvaluateAsync("""
                async () => {
                    const m = await import('/js/wardrobe-indexeddb.js'); const e = JSON.parse(await m.read());
                    e.state.garments.W002.price = 29.95;
                    const photo=e.state.garments.W002.photos[0];
                    photo.sourceSha256=photo.sha256; photo.sourceBytes=photo.bytes; photo.sourceContentType=photo.contentType;
                    photo.sha256='a'.repeat(64); // studio is absent, but the old source hash is cached
                    e.state.wearHistory = [1,2,3].map(day => ({itemId:'W002',date:`2026-10-0${day}`,version:1,isDeleted:false}));
                    await m.saveSnapshot(JSON.stringify(e.state), JSON.stringify(e.outbox));
                }
                """);
            await page.ReloadAsync(); await EnsureGarmentCardsAsync(page); await page.Locator("#garment-W002").ClickAsync();
            await Assertions.Expect(page.Locator("[data-wear-count]")).ToHaveTextAsync("3");
            await Assertions.Expect(page.Locator("[data-cost-per-wear]")).ToHaveTextAsync("9,98 €");
            await Assertions.Expect(page.Locator(".garment-information .edit-photo-image .garment-image-frame")).ToHaveAttributeAsync("aria-busy", "false");
            await Assertions.Expect(page.Locator(".garment-information .edit-photo-image .garment-image-placeholder")).ToBeVisibleAsync();
            Assert.Equal(0, await page.Locator(".garment-information .edit-photo-image img").CountAsync());
        });
    }

    [Fact]
    public async Task TabsWorkWithKeyboardAndReturnFocus()
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            await EnsureGarmentCardsAsync(page); await page.Locator("#garment-W002").ClickAsync();
            var information = page.Locator("#garment-tab-information"); var outfit = page.Locator("#garment-tab-outfit");
            await information.FocusAsync(); await information.PressAsync("ArrowRight");
            await Assertions.Expect(outfit).ToHaveAttributeAsync("aria-selected", "true");
            await outfit.PressAsync("Home"); await Assertions.Expect(information).ToBeFocusedAsync();
            await information.PressAsync("End"); await Assertions.Expect(outfit).ToBeFocusedAsync();
            await outfit.PressAsync("ArrowLeft"); await information.PressAsync("Escape");
            await Assertions.Expect(page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(0);
            await Assertions.Expect(page.Locator("#garment-W002")).ToBeFocusedAsync();
        });
    }
}
