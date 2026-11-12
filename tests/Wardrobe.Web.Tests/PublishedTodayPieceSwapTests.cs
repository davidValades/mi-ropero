using System.Text.Json;
using Microsoft.Playwright;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task HomePhotoSwapsOnlyThatPieceAndRecordsTheDisplayedLook()
    {
        await WithHoyPage(async (page, context, _, _) =>
        {
            await page.Locator("[data-today-outfit]").First.WaitForAsync();
            await page.EvaluateAsync("""
                async () => {
                    const store = await import('/js/wardrobe-indexeddb.js');
                    const saved = JSON.parse(await store.read());
                    const shoe = saved.state.garments.W003;
                    for (const [id, model, availability] of [
                        ['W009', 'Calzado alternativo', 0],
                        ['W010', 'Calzado para elegir', 0],
                        ['W011', 'Calzado en lavado', 1]
                    ]) saved.state.garments[id] = {...shoe, id, model, availability, photos: []};
                    await store.saveSnapshot(JSON.stringify(saved.state), JSON.stringify(saved.outbox));
                }
                """);
            await page.ReloadAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Elegir prendas", Exact = true }).ClickAsync();
            var picker = page.Locator("#today-fixed-picker");
            await picker.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            await picker.Locator("#today-pick-W002").ClickAsync();
            await picker.GetByRole(AriaRole.Button, new() { Name = "Ver combinaciones", Exact = true }).ClickAsync();
            var card = page.Locator("[data-today-outfit-card]").Filter(new() { Has = page.Locator("[data-today-outfit][data-item-ids*='W003']") }).First;
            await card.WaitForAsync();
            await context.SetOfflineAsync(true);
            var cardId = (await card.Locator("[data-today-outfit]").GetAttributeAsync("id"))!;
            var open = page.Locator("#" + cardId);
            var swapPhoto = page.Locator("#" + cardId + "-piece-Footwear");
            var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Cambiar calzado", Exact = true });
            var original = (await open.GetAttributeAsync("data-item-ids"))!.Split('|');
            await Assertions.Expect(page.Locator("#" + cardId + "-piece-Bottoms")).ToHaveCountAsync(0);

            await swapPhoto.ClickAsync();
            await Assertions.Expect(dialog).ToBeVisibleAsync();
            await Assertions.Expect(dialog.GetByText("Calzado en lavado", new() { Exact = true })).ToHaveCountAsync(0);
            await Assertions.Expect(dialog.GetByRole(AriaRole.Button, new() { Name = "Cerrar alternativas", Exact = true })).ToBeFocusedAsync();
            await page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(dialog).ToHaveCountAsync(0);
            await Assertions.Expect(swapPhoto).ToBeFocusedAsync();
            Assert.Equal(original, (await open.GetAttributeAsync("data-item-ids"))!.Split('|'));

            await swapPhoto.ClickAsync();
            await dialog.Locator("#today-swap-W009").WaitForAsync();
            await page.EvaluateAsync("""
                async () => {
                    const store = await import('/js/wardrobe-indexeddb.js');
                    const saved = JSON.parse(await store.read());
                    saved.state.garments.W009.availability = 1;
                    await store.saveSnapshot(JSON.stringify(saved.state), JSON.stringify(saved.outbox));
                }
                """);
            await dialog.Locator("#today-swap-W009").ClickAsync();
            await Assertions.Expect(dialog.GetByRole(AriaRole.Status)).ToContainTextAsync("Esa prenda ya no está disponible");
            Assert.Equal(original, (await open.GetAttributeAsync("data-item-ids"))!.Split('|'));

            await dialog.Locator("#today-swap-W010").ClickAsync();
            await Assertions.Expect(dialog).ToHaveCountAsync(0);
            var expected = original.Where(id => id != "W003").Append("W010").Order().ToArray();
            Assert.Equal(expected, (await open.GetAttributeAsync("data-item-ids"))!.Split('|').Order());
            await page.Locator("#" + cardId + "-wear").ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Deshacer uso del outfit", Exact = true })).ToBeVisibleAsync();

            using var local = JsonDocument.Parse(await ReadHoyCatalog(page));
            var state = local.RootElement.GetProperty("state");
            Assert.Equal(expected, state.GetProperty("wearHistory").EnumerateArray()
                .Select(wear => wear.GetProperty("itemId").GetString()).Order());
            var savedOutfit = Assert.Single(state.GetProperty("outfits").EnumerateObject());
            Assert.Equal("O001", savedOutfit.Name);
            Assert.Contains(savedOutfit.Value.GetProperty("itemIds").EnumerateArray(), item => item.GetString() == "W003");
            Assert.DoesNotContain(savedOutfit.Value.GetProperty("itemIds").EnumerateArray(), item => item.GetString() == "W010");
        }, touch: true);
    }
}
