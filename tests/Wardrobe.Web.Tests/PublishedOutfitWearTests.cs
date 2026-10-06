using System.Text.Json;
using System.Net.Http.Headers;
using Microsoft.Playwright;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task OutfitWearSurvivesOfflineReloadAndSynchronizesToAnotherDevice()
    {
        await WithEditorPage(async (page, context, host) =>
        {
            await OpenStyleCreator(page, host);
            await CompleteSlot(page, "creator", "Tops", "W005", "Cambiar parte de arriba");
            await CompleteSlot(page, "creator", "Footwear", "W003", "Cambiar calzado");
            await page.GetByLabel("Nombre del outfit").FillAsync("Uso sin conexión");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Status).GetByText("Outfit guardado", new() { Exact = false }).WaitForAsync();
            var outfit = Assert.Single(await ReadOutfits(page));
            await page.GotoAsync(host.Url + "/outfits");
            await page.GetByText("Al día", new() { Exact = true }).WaitForAsync();
            await page.WaitForFunctionAsync("!!navigator.serviceWorker.controller");
            await context.SetOfflineAsync(true);
            await page.Locator("#outfit-" + outfit.Id).ClickAsync();
            var dialog = page.Locator("#outfit-dialog");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Me lo he puesto hoy", Exact = true }).ClickAsync();
            await dialog.Locator("[data-outfit-wear-confirmation]").GetByRole(AriaRole.Button, new() { Name = "Confirmar uso", Exact = true }).ClickAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Deshacer uso del outfit", Exact = true }).WaitForAsync();
            await page.ReloadAsync();
            await page.Locator("#outfit-" + outfit.Id).ClickAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Me lo he puesto hoy", Exact = true }).ClickAsync();
            await dialog.Locator("[data-outfit-wear-confirmation]").GetByRole(AriaRole.Button, new() { Name = "Confirmar uso", Exact = true }).ClickAsync();
            await dialog.GetByRole(AriaRole.Status).GetByText("No se ha sumado otro uso.", new() { Exact = false }).WaitForAsync();
            using (var offline = JsonDocument.Parse(await ReadHoyCatalog(page)))
            {
                Assert.Equal(3, offline.RootElement.GetProperty("outbox").GetArrayLength());
                Assert.Equal(new[] { "W002", "W003", "W005" }, offline.RootElement.GetProperty("state").GetProperty("wearHistory").EnumerateArray().Select(w => w.GetProperty("itemId").GetString()).Order());
            }
            await context.SetOfflineAsync(false);
            await page.ReloadAsync();
            await page.GetByText("Al día", new() { Exact = true }).WaitForAsync();
            using (var synced = JsonDocument.Parse(await ReadHoyCatalog(page))) Assert.Empty(synced.RootElement.GetProperty("outbox").EnumerateArray());
            using var client = new HttpClient { BaseAddress = new Uri(host.Url) };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", host.SecondSessionToken);
            using var response = await client.GetAsync("/api/sync/pull?after=0");
            response.EnsureSuccessStatusCode();
            using var remote = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var wear = remote.RootElement.GetProperty("changes").EnumerateArray().Where(c => c.GetProperty("entityKind").GetInt32() == 3).ToArray();
            Assert.Equal(3, wear.Length);
            Assert.All(wear, entry => Assert.Equal(0, entry.GetProperty("kind").GetInt32()));
            Assert.Single(await ReadOutfits(page));
        });
    }

    [Theory]
    [InlineData(320, 640, false)]
    [InlineData(390, 844, true)]
    [InlineData(1280, 900, false)]
    public async Task OutfitWearConfirmationFitsSmallScreensAndLargeText(int width, int height, bool largeText)
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            await page.SetViewportSizeAsync(width, height);
            if (largeText) await page.AddStyleTagAsync(new() { Content = "html { font-size: 200%; }" });
            await page.GotoAsync(host.Url + "/outfits");
            if (largeText) await page.AddStyleTagAsync(new() { Content = "html { font-size: 200%; }" });
            await page.Locator("#outfit-O001").ClickAsync();
            var dialog = page.Locator("#outfit-dialog");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Me lo he puesto hoy", Exact = true }).ClickAsync();
            await dialog.GetByLabel("Incluir Camisa (W001)").WaitForAsync();
            Assert.False(await dialog.EvaluateAsync<bool>("e => e.scrollWidth > e.clientWidth + 1"));
            var confirm = dialog.GetByRole(AriaRole.Button, new() { Name = "Confirmar uso", Exact = true });
            await confirm.ScrollIntoViewIfNeededAsync();
            await Assertions.Expect(confirm).ToBeInViewportAsync();
            await CaptureToday(page, $"outfit-wear-{width}-{largeText}");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Cancelar", Exact = true }).ClickAsync();
            using var saved = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Empty(saved.RootElement.GetProperty("state").GetProperty("wearHistory").EnumerateArray());
        });
    }

    [Fact]
    public async Task OutfitWearCancelKeepsHistoryAndReturnsKeyboardFocus()
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            await page.GotoAsync(host.Url + "/outfits");
            await page.Locator("#outfit-O001").ClickAsync();
            var dialog = page.Locator("#outfit-dialog");
            var before = await ReadHoyCatalog(page);
            var start = dialog.GetByRole(AriaRole.Button, new() { Name = "Me lo he puesto hoy", Exact = true });
            await start.ClickAsync();
            var confirmation = dialog.Locator("[data-outfit-wear-confirmation]");
            await confirmation.GetByRole(AriaRole.Button, new() { Name = "Cancelar", Exact = true }).ClickAsync();
            await Assertions.Expect(confirmation).ToHaveCountAsync(0);
            await Assertions.Expect(start).ToBeFocusedAsync();
            Assert.Equal(before, await ReadHoyCatalog(page));
            await start.ClickAsync();
            await confirmation.GetByLabel("Incluir Chino (W002)").FocusAsync();
            await page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(confirmation).ToHaveCountAsync(0);
            await Assertions.Expect(dialog).ToBeVisibleAsync();
            await Assertions.Expect(start).ToBeFocusedAsync();
            Assert.Equal(before, await ReadHoyCatalog(page));
        });
    }

    [Fact]
    public async Task SavedOutfitWearLetsUserExcludePiecesWithoutChangingOutfit()
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            await page.GotoAsync(host.Url + "/outfits");
            await page.Locator("#outfit-O001").ClickAsync();
            var dialog = page.Locator("#outfit-dialog");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Me lo he puesto hoy", Exact = true }).ClickAsync();
            var confirmation = dialog.Locator("[data-outfit-wear-confirmation]");
            await confirmation.GetByLabel("Incluir Zapatillas (W003)", new() { Exact = true }).UncheckAsync();
            await confirmation.GetByRole(AriaRole.Button, new() { Name = "Confirmar uso", Exact = true }).ClickAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Deshacer uso del outfit", Exact = true }).WaitForAsync();
            using var saved = JsonDocument.Parse(await ReadHoyCatalog(page));
            var state = saved.RootElement.GetProperty("state");
            Assert.Equal(new[] { "W001", "W002" }, state.GetProperty("wearHistory").EnumerateArray().Select(w => w.GetProperty("itemId").GetString()).Order());
            Assert.Equal(new[] { "W001", "W002", "W003" }, state.GetProperty("outfits").GetProperty("O001").GetProperty("itemIds").EnumerateArray().Select(id => id.GetString()));
            Assert.Equal(2, saved.RootElement.GetProperty("outbox").GetArrayLength());
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Deshacer uso del outfit", Exact = true }).ClickAsync();
            await Assertions.Expect(dialog.GetByRole(AriaRole.Button, new() { Name = "Deshacer uso del outfit", Exact = true })).ToHaveCountAsync(0);
            using var undone = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Empty(undone.RootElement.GetProperty("state").GetProperty("wearHistory").EnumerateArray());
        });
    }

    [Fact]
    public async Task HoyWearRegistersCurrentProposalWithoutSavingAnOutfit()
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            var card = page.Locator("[data-today-outfit]").First;
            await card.WaitForAsync();
            var ids = (await card.GetAttributeAsync("data-item-ids"))!.Split('|').Order().ToArray();
            await card.ClickAsync();
            var dialog = page.Locator("#today-outfit-dialog");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Me lo he puesto hoy", Exact = true }).ClickAsync();
            await dialog.Locator("[data-outfit-wear-confirmation]").GetByRole(AriaRole.Button, new() { Name = "Confirmar uso", Exact = true }).ClickAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Deshacer uso del outfit", Exact = true }).WaitForAsync();
            using var saved = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Equal(ids, saved.RootElement.GetProperty("state").GetProperty("wearHistory").EnumerateArray().Select(w => w.GetProperty("itemId").GetString()).Order());
            Assert.Single(saved.RootElement.GetProperty("state").GetProperty("outfits").EnumerateObject());
            Assert.Equal(ids.Length, saved.RootElement.GetProperty("outbox").GetArrayLength());
            Assert.Empty(requests);
        });
    }
}
