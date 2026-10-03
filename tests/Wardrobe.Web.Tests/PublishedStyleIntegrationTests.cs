using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Microsoft.Playwright;
using Wardrobe.Contracts;
using Wardrobe.DesktopSync;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Sync;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task LegacyPendingDesktopEditCannotEraseReviewedProfile()
    {
        await using var host = await PublishedPwaHost.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(host.Url) };
        var cloud = new CloudWardrobeClient(http, host.SessionToken);
        var firstPull = await cloud.PullAsync(0, CancellationToken.None);
        var reviewed = CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(firstPull.Changes.Single(change => change.EntityId == "W002").PayloadJson) with { StyleProfile = GarmentStyleProfile.SmartCasual };
        var receipt = Assert.Single(await cloud.PushAsync(new([new(Guid.NewGuid(), host.DeviceId, SyncEntityKind.Garment, "W002", SyncOperationKind.Upsert, 0,
            DateTimeOffset.UtcNow, CatalogSnapshotMapper.Serialize(reviewed))]), CancellationToken.None));
        Assert.Equal(SyncApplyStatus.Applied, receipt.Status);
        var scratch = Directory.CreateTempSubdirectory("wardrobe-style-legacy-integration-");
        var database = Path.Combine(scratch.FullName, "catalog.db");
        var store = new WardrobeStore(database); store.Initialize();
        using (var connection = new SqliteConnection("Data Source=" + database + ";Pooling=False"))
        {
            connection.Open(); using var command = connection.CreateCommand(); command.CommandText = "UPDATE sync_state SET device_id=$device";
            command.Parameters.AddWithValue("$device", host.DeviceId.ToString("D")); command.ExecuteNonQuery();
        }
        var item = ClothingItem.Create("W002", "Chino"); item.Size = "42"; store.Save(item);
        var operation = Assert.Single(store.GetPendingSyncOperations()).Operation;
        var legacy = JsonNode.Parse(operation.PayloadJson)!.AsObject(); legacy.Remove("styleProfile");
        using (var connection = new SqliteConnection("Data Source=" + database + ";Pooling=False"))
        {
            connection.Open(); using var command = connection.CreateCommand(); command.CommandText = "UPDATE sync_outbox SET payload_json=$payload WHERE operation_id=$id";
            command.Parameters.AddWithValue("$payload", legacy.ToJsonString()); command.Parameters.AddWithValue("$id", operation.OperationId.ToString("D")); command.ExecuteNonQuery();
        }
        try
        {
            var coordinator = new DesktopSyncCoordinator(store, cloud, new LocalPhotoProvider(Path.Combine(scratch.FullName, "photos")), new RemoteChangeApplier(store), TimeProvider.System);
            var result = await coordinator.SynchronizeAsync(CancellationToken.None);
            Assert.Equal(0, result.PendingCount); Assert.Empty(result.RecoverableErrors);
            Assert.Equal(GarmentStyleProfile.SmartCasual, store.GetById("W002")!.StyleProfile);
            Assert.Equal("42", store.GetById("W002")!.Size);
            var final = await cloud.PullAsync(0, CancellationToken.None);
            Assert.Equal(GarmentStyleProfile.SmartCasual, CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(final.Changes.Last(change => change.EntityId == "W002").PayloadJson).StyleProfile);
            var count = final.Changes.Count;
            await coordinator.SynchronizeAsync(CancellationToken.None);
            Assert.Equal(count, (await cloud.PullAsync(0, CancellationToken.None)).Changes.Count);
        }
        finally { scratch.Delete(recursive: true); }
    }

    [Fact]
    public async Task StyleProfilesReachWebAndOfflineOutfitSurvivesReload()
    {
        await WithEditorPage(async (page, context, host) =>
        {
            await page.GotoAsync(host.Url + "/armario");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            await page.Locator("#garment-W003 img").WaitForAsync();
            Assert.Equal(3, await ReadProfile(page, "W002"));
            Assert.Equal(1, await ReadProfile(page, "W003"));
            await page.WaitForFunctionAsync("!!navigator.serviceWorker.controller");
            await context.SetOfflineAsync(true);
            await OpenStyleCreator(page, host);
            await CompleteSlot(page, "creator", "Footwear", "W003", "Cambiar calzado");
            await CompleteSlot(page, "creator", "Tops", "W005", "Cambiar parte de arriba");
            await page.GetByLabel("Nombre del outfit").FillAsync("Estilo manual inicial");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Status).GetByText("Outfit guardado", new() { Exact = false }).WaitForAsync();
            var first = Assert.Single(await ReadOutfits(page));
            await CompleteSlot(page, "creator", "Tops", "W001", "Cambiar parte de arriba");
            await page.GetByLabel("Nombre del outfit").FillAsync("Estilo manual final");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar cambios", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Status).GetByText("Outfit guardado", new() { Exact = false }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Ver mis outfits", Exact = true }).ClickAsync();
            await page.Locator("#outfit-" + first.Id).WaitForAsync(); await page.ReloadAsync();
            await page.Locator("#outfit-" + first.Id).ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog);
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Editar", Exact = true }).ClickAsync();
            await Assertions.Expect(dialog.Locator("[data-style-notice]")).ToBeVisibleAsync();
            var latest = Assert.Single(await ReadOutfits(page));
            Assert.Equal(first.Id, latest.Id); Assert.Equal("Estilo manual final", latest.Name);
            Assert.Equal(new[] { "W001", "W002", "W003" }, latest.ItemIds.Order());
            Assert.Equal(3, await ReadProfile(page, "W002")); Assert.Equal(1, await ReadProfile(page, "W003"));
            await context.SetOfflineAsync(false); await page.ReloadAsync();
            await page.GetByText("Al día", new() { Exact = true }).WaitForAsync();
            using var http = new HttpClient { BaseAddress = new Uri(host.Url) };
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", host.SessionToken);
            var pull = (await http.GetFromJsonAsync<SyncPullResponse>("/api/sync/pull?after=0"))!;
            var final = CatalogSnapshotMapper.Deserialize<OutfitSnapshot>(pull.Changes.Last(change => change.EntityId == first.Id).PayloadJson);
            Assert.Equal(latest.ItemIds.Order(), final.ItemIds.Order()); Assert.Equal(latest.Name, final.Name);
            Assert.Single(await ReadOutfits(page));
        }, new Dictionary<string, GarmentStyleProfile> { ["W002"] = GarmentStyleProfile.SmartCasual, ["W001"] = GarmentStyleProfile.SmartCasual,
            ["W005"] = GarmentStyleProfile.SmartCasual, ["W003"] = GarmentStyleProfile.Training, ["W007"] = GarmentStyleProfile.Dress });
    }

    private static Task<int> ReadProfile(IPage page, string id) => page.EvaluateAsync<int>("async id => JSON.parse(await (await import('/js/wardrobe-indexeddb.js')).read()).state.garments[id].styleProfile", id);
}
