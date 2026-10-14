using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Playwright;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task LayeredEditorAddsRemovesAndPersistsSweaterWithoutReplacingBase()
    {
        await WithEditorPage(async (page, context, host) =>
        {
            using var http = new HttpClient { BaseAddress = new Uri(host.Url) };
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", host.SessionToken);
            var pull = (await http.GetFromJsonAsync<SyncPullResponse>("api/sync/pull?after=0"))!;
            var source = JsonSerializer.Deserialize<GarmentSnapshot>(pull.Changes.Last(c => c.EntityId == "W005").PayloadJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            var sweater = source with { Id = "J1", Category = "Jersey", Model = "Jersey prueba", Version = 0 };
            (await http.PostAsJsonAsync("api/sync/push", new SyncPushRequest([new SyncOperation(Guid.NewGuid(), host.DeviceId,
                SyncEntityKind.Garment, "J1", SyncOperationKind.Upsert, 0, DateTimeOffset.UtcNow,
                JsonSerializer.Serialize(sweater, new JsonSerializerOptions(JsonSerializerDefaults.Web)))]))).EnsureSuccessStatusCode();
            await OpenStyleCreator(page, host);
            await CompleteSlot(page, "creator", "Tops", "W005", "Cambiar parte de arriba");
            await CompleteSlot(page, "creator", "Footwear", "W003", "Cambiar calzado");
            await Assertions.Expect(page.Locator("[data-slot='MidLayer'] .piece-photo-button")).ToHaveCountAsync(0);
            await CompleteSlot(page, "creator", "MidLayer", "J1", "+ Añadir jersey o sudadera");
            await Assertions.Expect(page.Locator("[data-slot='Tops']")).ToHaveAttributeAsync("data-garment-id", "W005");
            await Assertions.Expect(page.Locator("[data-slot='MidLayer']")).ToHaveAttributeAsync("data-garment-id", "J1");
            await page.GetByRole(AriaRole.Button, new() { Name = "Quitar jersey o sudadera", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "+ Añadir jersey o sudadera", Exact = true })).ToBeVisibleAsync();
            await CompleteSlot(page, "creator", "MidLayer", "J1", "+ Añadir jersey o sudadera");
            await page.GetByLabel("Nombre del outfit").FillAsync("Con jersey");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Status).GetByText("Outfit guardado", new() { Exact = false }).WaitForAsync();
            var outfit = Assert.Single(await ReadOutfits(page));
            Assert.Contains("W005", outfit.ItemIds); Assert.Contains("J1", outfit.ItemIds);
            await page.GetByRole(AriaRole.Link, new() { Name = "Ver mis outfits", Exact = true }).ClickAsync();
            await page.Locator("#outfit-" + outfit.Id).ClickAsync();
            await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Editar", Exact = true }).ClickAsync();
            await Assertions.Expect(page.Locator("[data-slot='MidLayer']")).ToHaveAttributeAsync("data-garment-id", "J1");
        });
    }

    [Fact]
    public async Task UnavailableOptionalSweaterCanBeRemovedFromSavedOutfit()
    {
        await WithEditorPage(async (page, context, host) =>
        {
            await page.GotoAsync(host.Url + "/armario");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            await page.Locator("#garment-W005").WaitForAsync();
            await page.EvaluateAsync("""
                async () => {
                    const module = await import('/js/wardrobe-indexeddb.js');
                    const envelope = JSON.parse(await module.read());
                    envelope.state.garments.J1 = {...envelope.state.garments.W005, id:'J1', category:'Jersey', availability:1};
                    envelope.state.outfits.layers = {id:'layers', name:'Jersey no disponible', itemIds:['W002','W005','W003','J1'], version:0, isDeleted:false};
                    await module.saveSnapshot(JSON.stringify(envelope.state), JSON.stringify(envelope.outbox));
                }
                """);
            await context.SetOfflineAsync(true);
            await page.GotoAsync(host.Url + "/outfits");
            await page.Locator("#outfit-layers").ClickAsync();
            await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Editar", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Quitar jersey o sudadera", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "+ Añadir jersey o sudadera", Exact = true })).ToBeVisibleAsync();
        });
    }
}
