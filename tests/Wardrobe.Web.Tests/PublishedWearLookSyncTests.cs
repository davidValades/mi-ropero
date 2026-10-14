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
    public async Task RejectedWearLookGroupCanBeReconfirmedAfterSourceDeletion()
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

            await context.RouteAsync(PublishedPwaOfflineTests.WearSyncRoute, route => route.FulfillAsync(new() { Status = 503, Body = "Unavailable" }));
            await page.GotoAsync(host.Url + "/crear-outfit");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            await page.Locator("#base-W001").ClickAsync();
            foreach (var (slot, id, action) in new[] { ("Bottoms", "W002", "Cambiar pantalón"), ("Footwear", "W003", "Cambiar calzado") })
            {
                await page.GetByRole(AriaRole.Button, new() { Name = action, Exact = true }).ClickAsync();
                await page.GetByRole(AriaRole.Button, new() { Name = "Ver todas las prendas", Exact = true }).ClickAsync();
                await page.Locator($"#creator-candidate-{slot}-{id}").ClickAsync();
            }
            await page.GetByLabel("Nombre del outfit").FillAsync("Uso reconfirmado");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Status).GetByText("Outfit guardado", new() { Exact = false }).WaitForAsync();
            using var created = JsonDocument.Parse(await page.EvaluateAsync<string>("async()=> (await import('/js/wardrobe-indexeddb.js')).read()"));
            var newOutfit = Assert.Single(created.RootElement.GetProperty("state").GetProperty("outfits").EnumerateObject(),
                outfit => !outfit.Value.GetProperty("isDeleted").GetBoolean());
            await ConfirmCapturedOutfitWear(page, host, newOutfit.Name);
            var confirmed = await AssertReconfirmedWear(page, envelope);
            await page.ReloadAsync();
            await page.GetByRole(AriaRole.Tab, new() { Name = "Guardados", Exact = true }).WaitForAsync();
            Assert.Equal(confirmed, await AssertReconfirmedWear(page, envelope));

            var submitted = new List<SyncOperation>();
            await context.UnrouteAsync(PublishedPwaOfflineTests.WearSyncRoute);
            await context.RouteAsync(PublishedPwaOfflineTests.WearSyncRoute, async route =>
            {
                if (route.Request.Method == "POST" && route.Request.Url.EndsWith("/push", StringComparison.Ordinal))
                    submitted.AddRange(JsonSerializer.Deserialize<SyncPushRequest>(route.Request.PostData!, PublishedPwaOfflineTests.WearFlowJson)!.Operations);
                await route.ContinueAsync();
            });
            await PublishedPwaOfflineTests.SyncWearFromOtherTab(context, host);
            var synchronized = await PublishedPwaOfflineTests.ReadWearFlowCatalog(page);
            Assert.Empty(synchronized.Outbox);
            Assert.Empty(synchronized.ChangeReviews);
            Assert.DoesNotContain(submitted, operation => envelope.GroupOperationIds.Contains(operation.OperationId));
            Assert.DoesNotContain(submitted, operation => operation.EntityKind == SyncEntityKind.WearLook);
            Assert.Equal(confirmed, submitted.Where(operation => operation.Kind == SyncOperationKind.WearWithLaundry)
                .OrderBy(operation => operation.OperationId.ToString("N"), StringComparer.Ordinal).ToArray());
            Assert.Equal(new WearSnapshot("W001", envelope.Look.Date, false, 1), Assert.Single(synchronized.WearHistory, wear => wear.ItemId == "W001"));
            var remote = await PublishedPwaOfflineTests.WearFlowPull(other);
            var accepted = Assert.Single(remote.Changes, change => change.EntityKind == SyncEntityKind.WearLook);
            var expectedLook = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(confirmed[0].PayloadJson, PublishedPwaOfflineTests.WearFlowJson)!.Look!;
            Assert.Equal(expectedLook.Id.ToString(), accepted.EntityId);
            Assert.Equal(SyncOperationKind.Upsert, accepted.Kind);
            Assert.Equal(1, accepted.EntityVersion);
            Assert.Equal(JsonSerializer.Serialize(expectedLook with { Version = 1 }, PublishedPwaOfflineTests.WearFlowJson), accepted.PayloadJson);
            Assert.Equal(3, remote.Changes.Count(change => change.EntityKind == SyncEntityKind.Wear));
            Assert.DoesNotContain(remote.Changes, change => change.EntityId == envelope.Look.Id.ToString());
        });
    }

    private static async Task<SyncOperation[]> AssertReconfirmedWear(IPage page, WearWithLaundrySnapshot rejected)
    {
        var catalog = await PublishedPwaOfflineTests.ReadWearFlowCatalog(page);
        var operations = catalog.Outbox.Where(operation => operation.Kind == SyncOperationKind.WearWithLaundry)
            .OrderBy(operation => operation.OperationId.ToString("N"), StringComparer.Ordinal).ToArray();
        Assert.Equal(2, operations.Length); // W001 already has authoritative remote wear for today.
        Assert.Equal(new[] { "W002", "W003" }, operations.Select(operation => operation.EntityId.Split('|')[0]).Order());
        Assert.DoesNotContain(catalog.Outbox, operation => rejected.GroupOperationIds.Contains(operation.OperationId));
        Assert.DoesNotContain(catalog.Outbox, operation => operation.EntityKind == SyncEntityKind.WearLook);
        Assert.Empty(catalog.ChangeReviews);
        Assert.Equal(new WearSnapshot("W001", rejected.Look!.Date, false, 1), Assert.Single(catalog.WearHistory, wear => wear.ItemId == "W001"));
        var manifest = operations.Select(operation => operation.OperationId).OrderBy(id => id.ToString("N"), StringComparer.Ordinal).ToArray();
        var payloads = operations.Select(operation => JsonSerializer.Deserialize<WearWithLaundrySnapshot>(operation.PayloadJson, PublishedPwaOfflineTests.WearFlowJson)!).ToArray();
        var first = payloads[0];
        Assert.NotEqual(rejected.GroupId, first.GroupId);
        Assert.NotEqual(rejected.Look!.Id, first.Look!.Id);
        Assert.Equal(first.GroupId, first.Look.Id);
        Assert.Equal(rejected.Look.Date, first.Look.Date);
        Assert.Equal(new[] { "W001", "W002", "W003" }, first.Look.ItemIds);
        Assert.NotEqual("O001", first.Look.SourceOutfitId);
        Assert.Equal("Uso reconfirmado", first.Look.SourceOutfitName);
        Assert.Equal(0, first.Look.Version);
        Assert.False(first.Look.IsDeleted);
        foreach (var (operation, payload) in operations.Zip(payloads))
        {
            Assert.Equal(SyncEntityKind.Wear, operation.EntityKind);
            Assert.Equal(0, operation.BaseVersion);
            Assert.Equal(new WearSnapshot(operation.EntityId.Split('|')[0], rejected.Look.Date, false, 0), payload.Wear);
            Assert.Equal(first.GroupId, payload.GroupId);
            Assert.Equal(manifest, payload.GroupOperationIds);
            Assert.Equal(JsonSerializer.Serialize(first.Look, PublishedPwaOfflineTests.WearFlowJson), JsonSerializer.Serialize(payload.Look, PublishedPwaOfflineTests.WearFlowJson));
            Assert.Equal(first.StartedAtUtc, payload.StartedAtUtc);
            Assert.Equal(payload.StartedAtUtc.AddHours(96), payload.AvailableAtUtc);
        }
        using var saved = JsonDocument.Parse(await page.EvaluateAsync<string>("async()=> (await import('/js/wardrobe-indexeddb.js')).read()"));
        var state = saved.RootElement.GetProperty("state");
        var look = Assert.Single(state.GetProperty("wearLooks").EnumerateArray());
        Assert.Equal(JsonSerializer.Serialize(first.Look, PublishedPwaOfflineTests.WearFlowJson), look.GetRawText());
        Assert.True(state.GetProperty("outfits").GetProperty("O001").GetProperty("isDeleted").GetBoolean());
        var outfit = state.GetProperty("outfits").GetProperty(first.Look.SourceOutfitId!);
        Assert.Equal("Uso reconfirmado", outfit.GetProperty("name").GetString());
        Assert.Equal(new[] { "W001", "W002", "W003" }, outfit.GetProperty("itemIds").EnumerateArray().Select(id => id.GetString()));
        foreach (var (operation, payload) in operations.Zip(payloads))
        {
            var hold = state.GetProperty("garments").GetProperty(payload.Wear.ItemId).GetProperty("laundry");
            Assert.Equal(payload.Wear.ItemId == "W001", payload.HasTimedLaundryHold);
            if (payload.Wear.ItemId == "W001")
            {
                Assert.Equal(operation.OperationId.ToString(), hold.GetProperty("id").GetString());
                Assert.Equal(operation.OperationId.ToString(), hold.GetProperty("sourceWearOperationId").GetString());
            }
            else
                Assert.Equal(JsonValueKind.Null, hold.ValueKind);
        }
        return operations;
    }

    private static async Task ConfirmCapturedOutfitWear(IPage page, PublishedPwaHost host, string outfitId = "O001")
    {
        // Like a user returning to navigation, scroll up to reveal the auto-hidden capsule.
        await page.EvaluateAsync("window.scrollTo({top:0,behavior:'instant'})");
        await page.GetByRole(AriaRole.Link, new() { Name = "Mis outfits", Exact = true }).ClickAsync();
        await page.Locator("#outfit-" + outfitId).ClickAsync();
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
