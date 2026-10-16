using System.Text.Json;
using Microsoft.Playwright;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task PendingRediscoveryCannotOverlayAGarmentEditorOrDiscardItsEdits()
    {
        await WithEditorPage(async (page, context, host) =>
        {
            var catalog = WebFixtures.OutfitReadyWardrobe() with { DeviceId = host.DeviceId };
            var garments = catalog.Garments.ToDictionary(p => p.Key, p => p.Value with { StyleProfile = GarmentStyleProfile.Casual });
            for (var n = 0; n < 300; n++) garments[$"T{n:000}"] = garments["W001"] with { Id = $"T{n:000}" };
            await SeedUsageCatalog(page, catalog with { Garments = garments });
            await context.SetOfflineAsync(true);
            await page.GotoAsync(host.Url + "/estadisticas");
            await page.Locator(".usage-quality-details > summary").ClickAsync();
            await page.EvaluateAsync("""() => { document.querySelector('[data-rediscovery-item] button').click(); document.querySelector('#quality-next').click(); }""");
            var editor = page.Locator("#garment-dialog");
            await Assertions.Expect(editor).ToBeVisibleAsync();
            await editor.GetByLabel("Modelo", new() { Exact = true }).FillAsync("Edición que no se debe perder");
            await Assertions.Expect(page.Locator("[data-rediscovery-item] button").First).ToBeEnabledAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(1);
            await Assertions.Expect(page.Locator("#today-outfit-dialog")).ToHaveCountAsync(0);
            await Assertions.Expect(editor.GetByLabel("Modelo", new() { Exact = true })).ToHaveValueAsync("Edición que no se debe perder");
            using var state = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Empty(state.RootElement.GetProperty("outbox").EnumerateArray());
        });
    }

    [Fact]
    public async Task HomeWidgetsStayAboveWeatherAndNavigateDirectly()
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            var widgets = page.GetByRole(AriaRole.Navigation, new() { Name = "Accesos rápidos" });
            await Assertions.Expect(widgets).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "Crear outfit", Exact = true })).ToHaveCountAsync(1);
            Assert.True(await widgets.EvaluateAsync<bool>("e=>!!(e.compareDocumentPosition(document.querySelector('.today-weather'))&Node.DOCUMENT_POSITION_FOLLOWING)"));
            Assert.Equal(2, await widgets.Locator("a").CountAsync());
            await widgets.GetByRole(AriaRole.Link, new() { Name = "Tu armario" }).ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(host.Url + "/armario");
            await page.GotoAsync(host.Url);
            await page.GetByRole(AriaRole.Navigation, new() { Name = "Accesos rápidos" }).GetByRole(AriaRole.Link, new() { Name = "Crear outfit" }).ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(host.Url + "/crear-outfit");
            Assert.Empty(requests);
        });
    }

    [Fact]
    public async Task StatisticsRediscoveryOpensEditableLookAndRecordsWearWithoutSavingOffline()
    {
        await WithEditorPage(async (page, context, host) =>
        {
            var catalog = WebFixtures.OutfitReadyWardrobe() with { DeviceId = host.DeviceId };
            catalog = catalog with { Garments = catalog.Garments.ToDictionary(p => p.Key, p => p.Value with { StyleProfile = GarmentStyleProfile.Casual }) };
            await SeedUsageCatalog(page, catalog);
            await context.SetOfflineAsync(true);
            await page.GotoAsync(host.Url + "/estadisticas");
            var cards = page.Locator("[data-rediscovery-item]");
            await Assertions.Expect(cards).ToHaveCountAsync(3);
            using (var before = JsonDocument.Parse(await ReadHoyCatalog(page))) Assert.Empty(before.RootElement.GetProperty("outbox").EnumerateArray());
            await cards.First.GetByRole(AriaRole.Button, new() { Name = "Crear conjunto", Exact = true }).ClickAsync();
            var modal = page.Locator("#today-outfit-dialog");
            await Assertions.Expect(modal).ToBeVisibleAsync();
            await Assertions.Expect(modal.Locator("[data-outfit-preview]")).ToHaveCountAsync(1);
            await Assertions.Expect(modal.Locator("[data-garment-id='W001']")).ToBeVisibleAsync();
            using (var opened = JsonDocument.Parse(await ReadHoyCatalog(page))) { Assert.Empty(opened.RootElement.GetProperty("outbox").EnumerateArray()); Assert.Empty(opened.RootElement.GetProperty("state").GetProperty("outfits").EnumerateObject()); }
            await modal.GetByRole(AriaRole.Button, new() { Name = "Me lo pongo hoy", Exact = true }).ClickAsync();
            await Assertions.Expect(modal.GetByRole(AriaRole.Button, new() { Name = "Deshacer uso del outfit", Exact = true })).ToBeVisibleAsync();
            using var after = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Empty(after.RootElement.GetProperty("state").GetProperty("outfits").EnumerateObject());
            Assert.Equal(3, after.RootElement.GetProperty("state").GetProperty("wearHistory").GetArrayLength());
            var operations = after.RootElement.GetProperty("outbox").EnumerateArray().ToArray();
            Assert.Equal(3, operations.Length);
            Assert.All(operations, operation => Assert.Equal((int)SyncOperationKind.WearWithLaundry, operation.GetProperty("kind").GetInt32()));
            await modal.GetByRole(AriaRole.Button, new() { Name = "Cerrar outfit", Exact = true }).ClickAsync();
            await Assertions.Expect(modal).ToHaveCountAsync(0);
            await Assertions.Expect(cards).ToHaveCountAsync(2); // Existing policy washes the shirt, not chinos or footwear.
            Assert.Equal(new[] { "W002", "W003" }, await cards.EvaluateAllAsync<string[]>("es=>es.map(e=>e.dataset.rediscoveryItem)"));
        });
    }
}
