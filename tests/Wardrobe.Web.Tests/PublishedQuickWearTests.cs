using System.Text.Json;
using Microsoft.Playwright;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task QuickWearDirectlyFromHomeCardCanBeUndoneAfterIdeasRefresh()
    {
        await WithHoyPage(async (page, context, _, _) =>
        {
            var card = page.Locator("[data-today-outfit-card]").First;
            var preview = page.Locator("[data-today-outfit]").First;
            await Assertions.Expect(preview).ToBeVisibleAsync();
            var ids = (await preview.GetAttributeAsync("data-item-ids"))!.Split('|').Order().ToArray();
            await context.SetOfflineAsync(true);
            using var before = JsonDocument.Parse(await ReadHoyCatalog(page));
            await card.GetByRole(AriaRole.Button, new() { Name = "Me lo pongo hoy", Exact = true }).ClickAsync();
            var undo = page.GetByRole(AriaRole.Button, new() { Name = "Deshacer uso del outfit", Exact = true });
            await Assertions.Expect(undo).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator("#today-outfit-dialog")).ToHaveCountAsync(0);
            await Assertions.Expect(page.Locator("[data-outfit-wear-confirmation]")).ToHaveCountAsync(0);
            using var after = JsonDocument.Parse(await ReadHoyCatalog(page));
            var state = after.RootElement.GetProperty("state");
            Assert.Equal(before.RootElement.GetProperty("state").GetProperty("outfits").GetRawText(), state.GetProperty("outfits").GetRawText());
            Assert.Equal(ids, state.GetProperty("wearHistory").EnumerateArray().Select(wear => wear.GetProperty("itemId").GetString()).Order());
            Assert.Equal(JsonValueKind.Null, Assert.Single(state.GetProperty("wearLooks").EnumerateArray()).GetProperty("sourceOutfitId").ValueKind);

            await undo.ClickAsync();
            await Assertions.Expect(page.GetByText("Solicitud de Deshacer guardada.", new() { Exact = false })).ToBeVisibleAsync();
            using var undone = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.DoesNotContain(undone.RootElement.GetProperty("state").GetProperty("wearHistory").EnumerateArray(),
                wear => !wear.GetProperty("isDeleted").GetBoolean());
            await page.Locator("[data-today-outfit]").First.ClickAsync();
            await Assertions.Expect(page.Locator("#today-outfit-dialog")).ToBeVisibleAsync();
        }, touch: true);
    }

    [Fact]
    public async Task QuickWearFromTodayKeepsSuggestionUnsaved()
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            await page.Locator("[data-today-outfit]").First.ClickAsync();
            var dialog = page.Locator("#today-outfit-dialog");
            await Assertions.Expect(dialog).ToBeVisibleAsync();
            await context.SetOfflineAsync(true);
            var ids = await dialog.Locator("[data-outfit-preview] [data-garment-id]").EvaluateAllAsync<string[]>("els=>els.map(e=>e.dataset.garmentId).filter(Boolean).sort()");
            using var before = JsonDocument.Parse(await ReadHoyCatalog(page));
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Me lo pongo hoy", Exact = true }).ClickAsync();
            await Assertions.Expect(dialog.GetByRole(AriaRole.Button, new() { Name = "Deshacer uso del outfit", Exact = true })).ToBeVisibleAsync();
            using var after = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Equal(before.RootElement.GetProperty("state").GetProperty("outfits").GetRawText(), after.RootElement.GetProperty("state").GetProperty("outfits").GetRawText());
            Assert.Equal(ids, after.RootElement.GetProperty("state").GetProperty("wearHistory").EnumerateArray().Select(w=>w.GetProperty("itemId").GetString()).Order());
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Cerrar outfit", Exact = true }).ClickAsync();
            await Assertions.Expect(dialog).ToHaveCountAsync(0);
        });
    }

    [Fact]
    public async Task QuickWearRequiresReviewWhenOnePieceIsUnavailable()
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            await OpenStyleCreator(page, host);
            await CompleteSlot(page, "creator", "Tops", "W005", "Cambiar parte de arriba");
            await CompleteSlot(page, "creator", "Footwear", "W003", "Cambiar calzado");
            await page.EvaluateAsync("""
                async () => {
                    const m = await import('/js/wardrobe-indexeddb.js'); const saved = JSON.parse(await m.read());
                    saved.state.garments.W005.availability = 1;
                    await m.saveSnapshot(JSON.stringify(saved.state), JSON.stringify(saved.outbox));
                }
                """);
            await page.GetByRole(AriaRole.Button, new() { Name = "Me lo pongo hoy", Exact = true }).ClickAsync();
            var confirmation = page.Locator("[data-outfit-wear-confirmation]");
            await Assertions.Expect(confirmation).ToBeVisibleAsync();
            await Assertions.Expect(confirmation.GetByLabel("Incluir Camiseta blanca (W005)")).ToBeDisabledAsync();
            using (var pending = JsonDocument.Parse(await ReadHoyCatalog(page))) Assert.Empty(pending.RootElement.GetProperty("state").GetProperty("wearHistory").EnumerateArray());
            await confirmation.GetByRole(AriaRole.Button, new() { Name = "Confirmar uso", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Deshacer uso del outfit", Exact = true })).ToBeVisibleAsync();
            using var recorded = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Equal(new[] { "W002", "W003" }, recorded.RootElement.GetProperty("state").GetProperty("wearHistory").EnumerateArray().Select(w=>w.GetProperty("itemId").GetString()).Order());
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QuickWearFromDraftDoesNotRequireNameOrCreateSavedOutfit(bool fromGarment)
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            if (fromGarment)
            {
                await EnsureGarmentCardsAsync(page);
                await page.Locator("#garment-W002").ClickAsync();
                await page.GetByRole(AriaRole.Tab, new() { Name = "Conjunto", Exact = true }).ClickAsync();
            }
            else await OpenStyleCreator(page, host);
            var prefix = fromGarment ? "modal" : "creator";
            await CompleteSlot(page, prefix, "Tops", "W005", "Cambiar parte de arriba");
            await CompleteSlot(page, prefix, "Footwear", "W003", "Cambiar calzado");
            var ids = await page.Locator("[data-outfit-preview] [data-garment-id]").EvaluateAllAsync<string[]>("els=>els.map(e=>e.dataset.garmentId).filter(Boolean).sort()");
            using var before = JsonDocument.Parse(await ReadHoyCatalog(page));
            await Assertions.Expect(page.GetByLabel("Nombre del outfit")).ToHaveValueAsync("");
            await page.GetByRole(AriaRole.Button, new() { Name = "Me lo pongo hoy", Exact = true }).ClickAsync();
            var undo = page.GetByRole(AriaRole.Button, new() { Name = "Deshacer uso del outfit", Exact = true });
            await Assertions.Expect(undo).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator("[data-outfit-wear-confirmation]")).ToHaveCountAsync(0);
            using var after = JsonDocument.Parse(await ReadHoyCatalog(page));
            var state = after.RootElement.GetProperty("state");
            Assert.Equal(before.RootElement.GetProperty("state").GetProperty("outfits").GetRawText(), state.GetProperty("outfits").GetRawText());
            Assert.Equal(ids, state.GetProperty("wearHistory").EnumerateArray().Where(w=>!w.GetProperty("isDeleted").GetBoolean()).Select(w=>w.GetProperty("itemId").GetString()).Order());
            Assert.Equal(JsonValueKind.Null, Assert.Single(state.GetProperty("wearLooks").EnumerateArray()).GetProperty("sourceOutfitId").ValueKind);
            Assert.Equal(JsonValueKind.Null, state.GetProperty("garments").GetProperty("W003").GetProperty("laundry").ValueKind);
            Assert.NotEqual(JsonValueKind.Null, state.GetProperty("garments").GetProperty("W005").GetProperty("laundry").ValueKind);
            await undo.ClickAsync();
            await Assertions.Expect(page.GetByText("Solicitud de Deshacer guardada.", new() { Exact = false })).ToBeVisibleAsync();
            using var undone = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.DoesNotContain(undone.RootElement.GetProperty("state").GetProperty("wearHistory").EnumerateArray(), w=> !w.GetProperty("isDeleted").GetBoolean());
            if (fromGarment)
            {
                await page.GetByRole(AriaRole.Button, new() { Name = "Cerrar detalle", Exact = true }).ClickAsync();
                await Assertions.Expect(page.Locator("#garment-dialog")).ToHaveCountAsync(0);
            }
            else
            {
                await page.GetByRole(AriaRole.Button, new() { Name = "Cambiar base", Exact = true }).ClickAsync();
                await Assertions.Expect(page.Locator("#creator-editor")).ToHaveCountAsync(0);
            }
        });
    }
}
