using Microsoft.Playwright;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task OfflineChangeButtonCyclesFiveWhiteTopsAndPreservesUnmarkedPieces()
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            await page.EvaluateAsync("""
                async ({navy, white, cream}) => {
                    const m = await import('/js/wardrobe-indexeddb.js'); const e = JSON.parse(await m.read());
                    const source = e.state.garments;
                    const garments = {
                        W002: {...source.W002, primaryColor:navy},
                        W003: {...source.W003, primaryColor:cream}
                    };
                    for (const id of ['W020','W021','W022','W023','W024'])
                        garments[id] = {...source.W001, id, category:'Camiseta', primaryColor:white};
                    e.state.garments = garments;
                    await m.saveSnapshot(JSON.stringify(e.state), JSON.stringify(e.outbox));
                }
                """, new { navy = (int)ColorFamily.Navy, white = (int)ColorFamily.White, cream = (int)ColorFamily.Cream });
            await page.ReloadAsync();
            await OpenStyleCreator(page, host);
            var top = page.Locator("[data-slot='Tops']");
            var seen = new HashSet<string> { (await top.GetAttributeAsync("data-garment-id"))! };
            await top.Locator("[data-select-change]").ClickAsync();
            for (var n = 0; n < 4; n++)
            {
                var before = await top.GetAttributeAsync("data-garment-id");
                await VariationAction(page).ClickAsync();
                await Assertions.Expect(top).Not.ToHaveAttributeAsync("data-garment-id", before!);
                Assert.True(seen.Add((await top.GetAttributeAsync("data-garment-id"))!));
                await Assertions.Expect(page.Locator("[data-slot='Bottoms']")).ToHaveAttributeAsync("data-garment-id", "W002");
                await Assertions.Expect(page.Locator("[data-slot='Footwear']")).ToHaveAttributeAsync("data-garment-id", "W003");
            }
            Assert.Equal(new[] { "W020", "W021", "W022", "W023", "W024" }, seen.Order());
            await Assertions.Expect(VariationBar(page).GetByRole(AriaRole.Button, new() { Name = "Modo de combinación: Fácil" })).ToBeVisibleAsync();
            var current = await top.GetAttributeAsync("data-garment-id");
            await VariationAction(page).ClickAsync();
            var restart = page.GetByRole(AriaRole.Button, new() { Name = "Volver a ver combinaciones", Exact = true });
            await Assertions.Expect(restart).ToBeVisibleAsync();
            await Assertions.Expect(top).ToHaveAttributeAsync("data-garment-id", current!);
            await restart.ClickAsync();
            await VariationAction(page).ClickAsync();
            await Assertions.Expect(top).Not.ToHaveAttributeAsync("data-garment-id", current!);
            await page.GetByLabel("Nombre del outfit").FillAsync("Rotación sin conexión");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Status).GetByText("Outfit guardado", new() { Exact = false }).WaitForAsync();
            var saved = Assert.Single(await ReadOutfits(page));
            Assert.Equal(new[] { "W002", "W003", (await top.GetAttributeAsync("data-garment-id"))! }.Order(), saved.ItemIds.Order());
        });
    }
}
