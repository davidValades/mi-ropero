using System.Text.Json;
using Microsoft.Playwright;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task UsageCalendarTabsNavigateMonthsKeepCapturedOrderAndOpenGarment()
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            var day = DateOnly.FromDateTime(DateTime.Now);
            var lookId = Guid.NewGuid();
            var catalog = WebFixtures.EditingWardrobe() with { DeviceId = host.DeviceId,
                WearHistory = [new("W001", day, false, 1), new("W003", day, false, 1), new("W002", day, false, 1)],
                WearLooks = [new(lookId, day, ["W003", "W001"], "O001", "Nombre al usarlo", 0, false)],
                WearLookProjections = new Dictionary<Guid, WearLookProjection> { [lookId] = new(WearLookPhase.Pending, []) } };
            await SeedUsageCatalog(page, catalog);
            await page.GotoAsync(host.Url + "/outfits");
            var saved = page.GetByRole(AriaRole.Tab, new() { Name = "Guardados", Exact = true });
            var calendar = page.GetByRole(AriaRole.Tab, new() { Name = "Calendario", Exact = true });
            await Assertions.Expect(saved).ToHaveAttributeAsync("aria-selected", "true");
            await Assertions.Expect(page.Locator(".gallery-controls")).ToBeVisibleAsync();
            await saved.FocusAsync(); await saved.PressAsync("ArrowRight");
            await Assertions.Expect(calendar).ToBeFocusedAsync();
            await Assertions.Expect(calendar).ToHaveAttributeAsync("aria-selected", "true");
            await Assertions.Expect(page.Locator(".calendar-detail")).ToContainTextAsync("Nombre al usarlo");
            await Assertions.Expect(page.Locator(".calendar-detail")).ToContainTextAsync("Pendiente de sincronización");
            Assert.Equal(new[] { "W003", "W001" }, await page.Locator("[data-history-item]").EvaluateAllAsync<string[]>("els=>els.map(e=>e.dataset.historyItem)"));
            await Assertions.Expect(page.Locator(".history-legacy")).ToContainTextAsync("Sin outfit guardado");
            await page.GetByRole(AriaRole.Button, new() { Name = "Mes siguiente", Exact = true }).ClickAsync();
            await Assertions.Expect(page.Locator(".calendar-heading h2")).ToHaveTextAsync(day.AddMonths(1).ToString("MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("es-ES")));
            await page.GetByRole(AriaRole.Button, new() { Name = "Mes anterior", Exact = true }).ClickAsync();
            await page.Locator($"[data-calendar-day='{day:yyyy-MM-dd}']").ClickAsync();
            foreach (var width in new[] { 320, 390 })
            {
                await page.SetViewportSizeAsync(width, 844);
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth<=innerWidth"));
                Assert.True(await page.Locator(".calendar-day").First.EvaluateAsync<bool>("e=>e.getBoundingClientRect().height>=44"));
                await CaptureUsage(page, $"calendar-{width}");
            }
            await page.Locator("[data-history-item='W003'] button").ClickAsync();
            await Assertions.Expect(page.Locator("#garment-dialog")).ToBeVisibleAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Cerrar detalle", Exact = true }).ClickAsync();
            await Assertions.Expect(page.Locator("[data-history-item='W003'] button")).ToBeFocusedAsync();
            await calendar.PressAsync("ArrowLeft");
            await Assertions.Expect(saved).ToBeFocusedAsync();
            Assert.Empty(requests);
        });
    }

    [Fact]
    public async Task QualityOpensExistingEditorBeforeCollapsedLaundryAndShowsLastWornAndSafeUndo()
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            var day = DateOnly.FromDateTime(DateTime.Now);
            var catalog = WebFixtures.EditingWardrobe(); var garments = catalog.Garments.ToDictionary();
            var now = DateTimeOffset.UtcNow;
            garments["W008"] = garments["W008"] with { Availability = Availability.Laundry, Laundry = new(Guid.NewGuid(), Guid.NewGuid(), now, now.AddHours(96)) };
            catalog = catalog with { DeviceId = host.DeviceId, Garments = garments,
                WearHistory = [new("W001", day.AddDays(-7), false, 1), new("W008", day, false, 1)] };
            await SeedUsageCatalog(page, catalog); await page.ReloadAsync();
            var quality = page.Locator("[data-quality-garment]"); await quality.WaitForAsync();
            Assert.True(await page.EvaluateAsync<bool>("document.querySelector('.data-quality-queue').compareDocumentPosition(document.querySelector('.laundry-basket')) & Node.DOCUMENT_POSITION_FOLLOWING"));
            Assert.False(await page.Locator(".laundry-basket").EvaluateAsync<bool>("e=>e.open"));
            await Assertions.Expect(page.Locator(".today-outfits")).ToContainTextAsync("Último uso:");
            foreach (var width in new[] { 320, 390 })
            {
                await page.SetViewportSizeAsync(width, 844);
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth<=innerWidth"));
                await CaptureUsage(page, $"quality-{width}");
            }
            await quality.ClickAsync();
            await Assertions.Expect(page.Locator(".garment-metadata-editor")).ToBeVisibleAsync();
            await page.GetByLabel("Marca", new() { Exact = true }).FillAsync("Editada desde Inicio");
            await page.GetByRole(AriaRole.Button, new() { Name = "+ Añadir nueva marca", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar nueva marca", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar información", Exact = true }).ClickAsync();
            await Assertions.Expect(page.Locator(".garment-information")).ToContainTextAsync("Editada desde Inicio");
            await Assertions.Expect(page.GetByText("Pasará 4 días en lavado.", new() { Exact = true })).ToBeVisibleAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Cerrar detalle", Exact = true }).ClickAsync();
            await page.Locator(".laundry-basket summary").ClickAsync();
            await page.Locator(".laundry-basket-item").GetByRole(AriaRole.Button, new() { Name = "Ver Accesorio", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Deshacer uso de hoy", Exact = true })).ToBeDisabledAsync();
            await Assertions.Expect(page.GetByText("Deshaz este uso desde el dispositivo de origen.", new() { Exact = true })).ToBeVisibleAsync();
            Assert.Empty(requests);
        });
    }

    [Fact]
    public async Task CalendarGuestCannotSeeHistory()
    {
        await WithHoyPage(async (page, context, host, requests) => {
            await page.GotoAsync(host.Url + "/outfits");
            await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Inicia sesión para ver tus outfits." })).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator(".wear-calendar")).ToHaveCountAsync(0);
        }, trusted: false);
    }

    [Fact]
    public async Task UsageCalendarCachedOfflineReloadKeepsHistoryAndDirectUseRequiresConfirmation()
    {
        await WithEditorPage(async (page, context, host) =>
        {
            await page.GotoAsync(host.Url + "/outfits");
            await page.GetByRole(AriaRole.Tab, new() { Name = "Calendario", Exact = true }).ClickAsync();
            await page.WaitForFunctionAsync("!!navigator.serviceWorker.controller");
            await context.SetOfflineAsync(true);
            var day = DateOnly.FromDateTime(DateTime.Now); var lookId = Guid.NewGuid();
            await SeedUsageCatalog(page, WebFixtures.EditingWardrobe() with { DeviceId = host.DeviceId,
                WearLooks = [new(lookId, day, ["W001"], null, "Uso offline", 1, false)], WearHistory = [new("W001", day, false, 1)] });
            await page.ReloadAsync();
            await page.GetByRole(AriaRole.Tab, new() { Name = "Calendario", Exact = true }).ClickAsync();
            await Assertions.Expect(page.Locator(".calendar-detail")).ToContainTextAsync("Uso offline");
            await page.Locator("[data-history-item='W001'] button").ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Deshacer uso de hoy", Exact = true })).ToBeDisabledAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Cerrar detalle", Exact = true }).ClickAsync();
            // A second, unworn legacy row gives access to the existing information action.
            var catalog = WebFixtures.EditingWardrobe() with { DeviceId = host.DeviceId, WearHistory = [new("W002", day.AddDays(-1), false, 1)] };
            await SeedUsageCatalog(page, catalog); await page.ReloadAsync();
            await page.GetByRole(AriaRole.Tab, new() { Name = "Calendario", Exact = true }).ClickAsync();
            var previous = day.AddDays(-1);
            if (previous.Month != day.Month) await page.GetByRole(AriaRole.Button, new() { Name = "Mes anterior", Exact = true }).ClickAsync();
            await page.Locator($"[data-calendar-day='{previous:yyyy-MM-dd}']").ClickAsync();
            await page.Locator("[data-legacy-item='W002'] button").ClickAsync();
            await Assertions.Expect(page.GetByText("Pasará 4 días en lavado.", new() { Exact = true })).ToBeVisibleAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "La he usado hoy", Exact = true }).ClickAsync();
            using var unconfirmed = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Empty(unconfirmed.RootElement.GetProperty("outbox").EnumerateArray());
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar uso", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByText("✓ Registrada hoy", new() { Exact = true })).ToBeVisibleAsync();
            using var confirmed = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Equal((int)SyncOperationKind.WearWithLaundry, Assert.Single(confirmed.RootElement.GetProperty("outbox").EnumerateArray()).GetProperty("kind").GetInt32());
        });
    }

    private static Task SeedUsageCatalog(IPage page, LocalWardrobeState catalog) => page.EvaluateAsync("async json=>{const m=await import('/js/wardrobe-indexeddb.js');await m.saveSnapshot(json,'[]');}", JsonSerializer.Serialize(catalog, JsonSerializerOptions.Web));
    private static Task CaptureUsage(IPage page, string name)
    {
        var root = Path.Combine(PublishedUsageReportRoot(), "mobile"); Directory.CreateDirectory(root);
        return page.ScreenshotAsync(new() { Path = Path.Combine(root, name + ".png"), FullPage = true });
    }
    private static string PublishedUsageReportRoot()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Wardrobe.sln"))) root = root.Parent;
        return Path.Combine(root!.FullName, ".superpowers", "sdd", "2026-10-11-wardrobe-usage-insights");
    }
}
