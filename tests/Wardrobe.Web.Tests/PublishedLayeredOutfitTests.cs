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
}
