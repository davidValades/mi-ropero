using System.Text.Json;
using Microsoft.Playwright;
using Wardrobe.Contracts;
using Wardrobe.Web.Offline;
using Wardrobe.Web.Sync;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class PublishedWearLookSyncTests
{
    [Fact]
    public async Task DirectUseOfflineReloadKeepsOneLookCalendarAndLaundry()
    {
        await PublishedPwaOfflineTests.WithWearSyncPage(async (page, context, host) =>
        {
            await page.GotoAsync(host.Url + "/armario");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            await page.Locator("#garment-W001").ClickAsync();
            await page.WaitForFunctionAsync("!!navigator.serviceWorker.controller");
            await context.SetOfflineAsync(true);
            await page.GetByRole(AriaRole.Button, new() { Name = "La he usado hoy", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar uso", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Deshacer uso de hoy", Exact = true }).WaitForAsync();
            await page.ReloadAsync();
            using (var saved = JsonDocument.Parse(await page.EvaluateAsync<string>("async()=> (await import('/js/wardrobe-indexeddb.js')).read()")))
            {
                var state = saved.RootElement.GetProperty("state");
                var look = Assert.Single(state.GetProperty("wearLooks").EnumerateArray());
                Assert.Equal(new[] { "W001" }, look.GetProperty("itemIds").EnumerateArray().Select(id => id.GetString()));
                Assert.NotEqual(JsonValueKind.Null, state.GetProperty("garments").GetProperty("W001").GetProperty("laundry").ValueKind);
            }
            await page.GotoAsync(host.Url + "/outfits");
            await page.GetByRole(AriaRole.Tab, new() { Name = "Calendario", Exact = true }).ClickAsync();
            await Assertions.Expect(page.Locator("[data-history-item='W001']")).ToBeVisibleAsync();
        });
    }

    [Fact]
    public async Task RejectedWearLookGroupShowsCapturedContextAndGuidedReconfirmation()
    {
        await PublishedPwaOfflineTests.WithWearSyncPage(async (page, context, host) =>
        {
            await ConfirmCapturedOutfitWear(page, host);
            var source = Assert.Single((await PublishedPwaOfflineTests.ReadWearFlowCatalog(page)).Outbox,
                operation => operation.EntityId.StartsWith("W001|", StringComparison.Ordinal));
            var envelope = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(source.PayloadJson, PublishedPwaOfflineTests.WearFlowJson)!;
            Assert.Equal("Uso de prueba", envelope.Look!.SourceOutfitName);
            await page.EvaluateAsync("""
                async () => {
                    const m = await import('/js/wardrobe-indexeddb.js');
                    const saved = JSON.parse(await m.read());
                    saved.state.outfits.O001 = { ...saved.state.outfits.O001, name: 'Editado después', isDeleted: true };
                    saved.state.garments.W002 = { ...saved.state.garments.W002, photos: [] };
                    await m.saveSnapshot(JSON.stringify(saved.state), JSON.stringify(saved.outbox));
                }
                """);
            await page.ReloadAsync();

            using var other = PublishedPwaOfflineTests.WearFlowClient(host, second: true);
            var winner = WearOperationPayload.Read(source.Kind, source.EntityId, source.PayloadJson, 0);
            var remoteWinner = source with
            {
                OperationId = Guid.NewGuid(),
                DeviceId = host.SecondDeviceId,
                Kind = SyncOperationKind.Upsert,
                ClientChangedAtUtc = DateTimeOffset.UtcNow.AddSeconds(2),
                PayloadJson = JsonSerializer.Serialize(winner, PublishedPwaOfflineTests.WearFlowJson)
            };
            Assert.Equal(SyncApplyStatus.Applied, Assert.Single(await PublishedPwaOfflineTests.WearFlowPush(other, [remoteWinner])).Status);

            await context.UnrouteAsync(PublishedPwaOfflineTests.WearSyncRoute);
            await PublishedPwaOfflineTests.SyncWearFromOtherTab(context, host);
            var local = await PublishedPwaOfflineTests.ReadWearFlowCatalog(page);
            Assert.Equal(3, local.ChangeReviews.Count);
            Assert.DoesNotContain((await PublishedPwaOfflineTests.WearFlowPull(other)).Changes, change => change.EntityKind == SyncEntityKind.WearLook);

            await page.GotoAsync(host.Url + "/ajustes");
            await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Uso de prueba", Exact = true })).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByText("El uso y el lavado se rechazaron como un único grupo.", new() { Exact = true })).ToBeVisibleAsync();
            Assert.Equal(new[] { "W001 · Prueba Camisa verde", "W002 · Prueba Pantalón blanco", "W003 · Prueba Zapatillas azul marino" }, await page.Locator(".pending-change-items li").AllTextContentsAsync());
            var reconfirm = page.GetByRole(AriaRole.Link, new() { Name = "Crear un outfit con estas prendas", Exact = true });
            await Assertions.Expect(reconfirm).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByText("El outfit original ya no está disponible. Elige o crea un outfit y confirma el uso de nuevo.", new() { Exact = true })).ToBeVisibleAsync();
            Assert.Equal(0, await page.GetByRole(AriaRole.Button, new() { Name = "Reenviar uso revisado", Exact = true }).CountAsync());
            await reconfirm.ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(host.Url + "/crear-outfit");
            await page.GotoAsync(host.Url + "/ajustes");
            await page.GetByRole(AriaRole.Button, new() { Name = "Descartar grupo rechazado", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Sí, descartar grupo", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByText("Grupo rechazado descartado; se conservan los usos posteriores.", new() { Exact = true })).ToBeVisibleAsync();
            using (var discarded = JsonDocument.Parse(await page.EvaluateAsync<string>("async()=> (await import('/js/wardrobe-indexeddb.js')).read()")))
            {
                var state = discarded.RootElement.GetProperty("state");
                Assert.Empty(state.GetProperty("changeReviews").EnumerateArray());
                Assert.DoesNotContain(state.GetProperty("wearLooks").EnumerateArray(), look => look.GetProperty("id").GetString() == envelope.Look.Id.ToString());
                Assert.Empty(discarded.RootElement.GetProperty("outbox").EnumerateArray());
            }
            Assert.DoesNotContain((await PublishedPwaOfflineTests.WearFlowPull(other)).Changes, change => change.EntityKind == SyncEntityKind.WearLook);
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
            var settings = page.GetByRole(AriaRole.Link, new() { Name = "Ajustes", Exact = true });
            await settings.FocusAsync();
            await Assertions.Expect(settings).ToBeFocusedAsync();
            await page.ScreenshotAsync(new() { Path = ScreenshotPath(), FullPage = true });
        });
    }

    private static async Task ConfirmCapturedOutfitWear(IPage page, PublishedPwaHost host)
    {
        await page.GotoAsync(host.Url + "/outfits");
        await page.Locator("#outfit-O001").ClickAsync();
        var dialog = page.Locator("#outfit-dialog");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Me lo he puesto hoy", Exact = true }).ClickAsync();
        await dialog.Locator("[data-outfit-wear-confirmation]").GetByRole(AriaRole.Button, new() { Name = "Confirmar uso", Exact = true }).ClickAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Deshacer uso del outfit", Exact = true }).WaitForAsync();
    }

    private static string ScreenshotPath()
    {
        for (var root = new DirectoryInfo(AppContext.BaseDirectory); root is not null; root = root.Parent)
            if (File.Exists(Path.Combine(root.FullName, "Wardrobe.sln")))
                return Path.Combine(root.FullName, ".superpowers", "sdd", "2026-10-11-wardrobe-usage-insights", "task-9-mobile390.png");
        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio del ropero.");
    }
}
