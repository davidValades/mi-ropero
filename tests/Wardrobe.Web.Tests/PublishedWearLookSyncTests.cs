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
    public async Task RejectedWearLookGroupShowsCapturedContextAndGuidedReconfirmation()
    {
        await PublishedPwaOfflineTests.WithWearSyncPage(async (page, context, host) =>
        {
            await ConfirmCapturedOutfitWear(page, host);
            var source = Assert.Single((await PublishedPwaOfflineTests.ReadWearFlowCatalog(page)).Outbox,
                operation => operation.EntityId.StartsWith("W001|", StringComparison.Ordinal));
            var envelope = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(source.PayloadJson, PublishedPwaOfflineTests.WearFlowJson)!;
            Assert.Equal("Uso de prueba", envelope.Look!.SourceOutfitName);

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
            await Assertions.Expect(page.GetByText("Confirma de nuevo el outfit desde su ficha; no se puede reenviar solo una prenda.", new() { Exact = true })).ToBeVisibleAsync();
            Assert.Equal(0, await page.GetByRole(AriaRole.Button, new() { Name = "Reenviar uso revisado", Exact = true }).CountAsync());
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
