using System.Text.Json;
using Microsoft.Playwright;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task OutfitWearBackgroundProposalChangeCannotLoseCommittedResult()
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            await page.EvaluateAsync("async () => { const m = await import('/js/wardrobe-indexeddb.js'); const e = JSON.parse(await m.read()); e.state.garments.W009 = {...e.state.garments.W001, id:'W009'}; e.state.outfits.O002 = {...e.state.outfits.O001, id:'O002', itemIds:['W009','W002','W003']}; await m.saveSnapshot(JSON.stringify(e.state), JSON.stringify(e.outbox)); }");
            await InstallWearWritePause(page);
            var cards = page.Locator("[data-today-outfit]");
            await cards.First.WaitForAsync();
            Assert.True(await cards.CountAsync() >= 2);
            var originalIds = (await cards.First.GetAttributeAsync("data-item-ids"))!.Split('|').Order().ToArray();
            await cards.First.ClickAsync();
            var dialog = page.Locator("#today-outfit-dialog");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Me lo he puesto hoy", Exact = true }).ClickAsync();
            await page.EvaluateAsync("window.__pauseWearWrite = true");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Confirmar uso", Exact = true }).ClickAsync();
            await page.WaitForFunctionAsync("window.__wearWriteEntered === true");
            // Simulate a parent replacing the input Session during the async write.
            await cards.Last.DispatchEventAsync("click");
            await page.EvaluateAsync("window.__releaseWearWrite?.()");
            var undo = dialog.GetByRole(AriaRole.Button, new() { Name = "Deshacer uso del outfit", Exact = true });
            await Assertions.Expect(undo).ToBeVisibleAsync();
            await Assertions.Expect(dialog.Locator("[data-outfit-preview] [data-garment-id='W009']")).ToHaveCountAsync(1);
            using var saved = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Equal(originalIds, saved.RootElement.GetProperty("state").GetProperty("wearHistory").EnumerateArray()
                .Select(w => w.GetProperty("itemId").GetString()).Order());
            await undo.ClickAsync();
            await dialog.GetByText("Solicitud de Deshacer guardada", new() { Exact = false }).WaitForAsync();
            using var undone = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Empty(undone.RootElement.GetProperty("state").GetProperty("wearHistory").EnumerateArray());
        });
    }

    [Fact]
    public async Task OutfitWearLogoutDuringWriteCannotProjectIntoReplacementDevice()
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            await InstallWearWritePause(page);
            await page.Locator("[data-today-outfit]").First.ClickAsync();
            var dialog = page.Locator("#today-outfit-dialog");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Me lo he puesto hoy", Exact = true }).ClickAsync();
            await page.EvaluateAsync("window.__pauseWearWrite = true");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Confirmar uso", Exact = true }).ClickAsync();
            await page.WaitForFunctionAsync("window.__wearWriteEntered === true");
            await page.EvaluateAsync("async () => { const m = await import('/js/wardrobe-indexeddb.js'); const e = JSON.parse(await m.read()); e.state.deviceId = 'dddddddd-dddd-dddd-dddd-dddddddddddd'; await m.saveSnapshot(JSON.stringify(e.state), JSON.stringify(e.outbox)); window.__releaseWearWrite(); }");
            await dialog.GetByText("El dispositivo ha cambiado", new() { Exact = false }).WaitForAsync();
            await Assertions.Expect(dialog.GetByRole(AriaRole.Button, new() { Name = "Deshacer uso del outfit", Exact = true })).ToHaveCountAsync(0);
            using var saved = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Empty(saved.RootElement.GetProperty("outbox").EnumerateArray());
            Assert.Empty(saved.RootElement.GetProperty("state").GetProperty("wearHistory").EnumerateArray());
        });
    }

    [Fact]
    public async Task OutfitWearDelayedWriteBlocksEditorMutationsAndRetainsUndo()
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            await InstallWearWritePause(page);
            await page.Locator("[data-today-outfit]").First.ClickAsync();
            var dialog = page.Locator("#today-outfit-dialog");
            var change = dialog.Locator("[data-select-change]").First;
            await change.ClickAsync();
            await dialog.GetByLabel("Nombre del outfit").FillAsync("No cambiar mientras se registra");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Me lo he puesto hoy", Exact = true }).ClickAsync();
            await page.EvaluateAsync("window.__pauseWearWrite = true");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Confirmar uso", Exact = true }).ClickAsync();
            await page.WaitForFunctionAsync("window.__wearWriteEntered === true");
            try
            {
                await Assertions.Expect(dialog.Locator("[data-change-selected]")).ToBeDisabledAsync();
                await Assertions.Expect(change).ToBeDisabledAsync();
                await Assertions.Expect(dialog.GetByLabel("Nombre del outfit")).ToBeDisabledAsync();
                await Assertions.Expect(dialog.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true })).ToBeDisabledAsync();
                await Assertions.Expect(dialog.Locator(".piece-photo-button").First).ToBeDisabledAsync();
                await Assertions.Expect(dialog.GetByRole(AriaRole.Button, new() { Name = "Cerrar outfit", Exact = true })).ToBeDisabledAsync();
                // Bypass normal click's disabled check: handlers must be guarded too.
                var before = await dialog.Locator("[data-outfit-preview]").InnerHTMLAsync();
                await dialog.Locator("[data-change-selected]").DispatchEventAsync("click");
                Assert.Equal(before, await dialog.Locator("[data-outfit-preview]").InnerHTMLAsync());
                await dialog.GetByLabel("Nombre del outfit").EvaluateAsync("e => { e.value = 'Cambio no permitido'; e.dispatchEvent(new Event('input', { bubbles:true })); }");
                await page.Keyboard.PressAsync("Escape");
                await Assertions.Expect(dialog).ToBeVisibleAsync();
            }
            finally { await page.EvaluateAsync("window.__releaseWearWrite?.()"); }
            var undo = dialog.GetByRole(AriaRole.Button, new() { Name = "Deshacer uso del outfit", Exact = true });
            await Assertions.Expect(undo).ToBeVisibleAsync();
            await Assertions.Expect(undo).ToBeFocusedAsync();
            await undo.ClickAsync();
            await dialog.GetByRole(AriaRole.Status).GetByText("Solicitud de Deshacer guardada", new() { Exact = false }).WaitForAsync();
            await Assertions.Expect(dialog.GetByText("Uso del outfit deshecho y sincronizado", new() { Exact = false })).ToHaveCountAsync(0);
            using var saved = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.All(saved.RootElement.GetProperty("outbox").EnumerateArray().Where(o => o.GetProperty("kind").GetInt32() is not (0 or 4)),
                o => Assert.Equal(3, o.GetProperty("kind").GetInt32()));
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true }).ClickAsync();
            await dialog.GetByText("Outfit guardado", new() { Exact = false }).First.WaitForAsync();
            using var named = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Contains(named.RootElement.GetProperty("state").GetProperty("outfits").EnumerateObject(),
                entry => entry.Value.GetProperty("name").GetString() == "No cambiar mientras se registra");
            Assert.DoesNotContain(named.RootElement.GetProperty("state").GetProperty("outfits").EnumerateObject(),
                entry => entry.Value.GetProperty("name").GetString() == "Cambio no permitido");
        });
    }

    [Fact]
    public async Task OutfitWearCheckboxNamesDescribePiecesAndOfflineUndoIsOnlyPending()
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            await page.GotoAsync(host.Url + "/outfits");
            await page.Locator("#outfit-O001").ClickAsync();
            var dialog = page.Locator("#outfit-dialog");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Me lo he puesto hoy", Exact = true }).ClickAsync();
            var checkbox = dialog.Locator("input[type=checkbox]").First;
            var name = await checkbox.GetAttributeAsync("aria-label");
            Assert.Contains("W001", name);
            Assert.NotEqual("Incluir W001", name);
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Confirmar uso", Exact = true }).ClickAsync();
            var undo = dialog.GetByRole(AriaRole.Button, new() { Name = "Deshacer uso del outfit", Exact = true });
            await undo.WaitForAsync(); await undo.ClickAsync();
            await dialog.GetByRole(AriaRole.Status).GetByText("Solicitud de Deshacer guardada. Pendiente de sincronización", new() { Exact = false }).WaitForAsync();
            using var saved = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Empty(saved.RootElement.GetProperty("state").GetProperty("wearHistory").EnumerateArray());
            Assert.Equal(3, saved.RootElement.GetProperty("outbox").EnumerateArray().Count(o => o.GetProperty("kind").GetInt32() == 3));
        });
    }

    private static async Task InstallWearWritePause(IPage page)
    {
        await page.RouteAsync("**/js/wardrobe-indexeddb.js", async route =>
        {
            var response = await route.FetchAsync();
            var source = await response.TextAsync();
            const string declaration = "export async function trySaveSnapshot(expectedEnvelopeJson, nextEnvelopeJson) {";
            Assert.Contains(declaration, source);
            var instrumented = source.Replace(declaration, declaration + "\nif (window.__pauseWearWrite) { window.__wearWriteEntered = true; await new Promise(resolve => window.__releaseWearWrite = resolve); window.__pauseWearWrite = false; }", StringComparison.Ordinal);
            await route.FulfillAsync(new() { Response = response, Body = instrumented });
        });
        await page.ReloadAsync();
    }
}
