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
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StudioFamilyCoversRenewAndPersistWithoutReorderingCatalog(bool failPreferenceWrite)
    {
        await WithEditorPage(async (page, context, host) =>
        {
            using var http = new HttpClient { BaseAddress = new Uri(host.Url) };
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", host.SessionToken);
            var pull = (await http.GetFromJsonAsync<SyncPullResponse>("api/sync/pull?after=0"))!;
            var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            var source = JsonSerializer.Deserialize<GarmentSnapshot>(pull.Changes.Last(c => c.EntityId == "W005").PayloadJson, options)!;
            foreach (var id in new[] { "C1", "C2" })
            {
                var item = source with { Id = id, Version = 0, Photos = source.Photos.Select(p => p with { RelativePath = id + "/studio/front.png" }).ToArray() };
                (await http.PostAsJsonAsync("api/sync/push", new SyncPushRequest([new SyncOperation(Guid.NewGuid(), host.DeviceId,
                    SyncEntityKind.Garment, id, SyncOperationKind.Upsert, 0, DateTimeOffset.UtcNow, JsonSerializer.Serialize(item, options))]))).EnsureSuccessStatusCode();
            }
            await page.GotoAsync(host.Url + "/armario");
            var tile = page.Locator("[data-family='Tops']");
            await Assertions.Expect(tile).ToHaveAttributeAsync("data-cover-id", "C1");
            if (failPreferenceWrite)
                await page.EvaluateAsync("""
                    () => { const put = IDBObjectStore.prototype.put; IDBObjectStore.prototype.put = function(value, ...args) {
                        if (value?.id === 'catalog-covers') throw new DOMException('fixture quota', 'QuotaExceededError');
                        return put.call(this, value, ...args);
                    }; }
                    """);
            await page.GetByRole(AriaRole.Button, new() { Name = "Renovar fotos", Exact = true }).ClickAsync();
            await Assertions.Expect(tile).ToHaveAttributeAsync("data-cover-id", "C2");
            await tile.ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "← Volver a familias", Exact = true }).ClickAsync();
            await Assertions.Expect(tile).ToHaveAttributeAsync("data-cover-id", "C2");
            await page.GetByRole(AriaRole.Link, new() { Name = "Mis outfits", Exact = true }).ClickAsync();
            await Assertions.Expect(tile).ToHaveCountAsync(0);
            await page.EvaluateAsync("""
                () => {
                    window.returnedCoverIds = [];
                    window.coverObserver = new MutationObserver(() => {
                        const tile = document.querySelector("[data-family='Tops']");
                        if (tile) window.returnedCoverIds.push(tile.getAttribute('data-cover-id'));
                    });
                    window.coverObserver.observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ['data-cover-id'] });
                }
                """);
            await page.GetByRole(AriaRole.Link, new() { Name = "Armario", Exact = true }).ClickAsync();
            await Assertions.Expect(tile).ToHaveAttributeAsync("data-cover-id", "C2");
            var returnedCovers = await page.EvaluateAsync<string[]>("() => { window.coverObserver.disconnect(); return window.returnedCoverIds; }");
            Assert.NotEmpty(returnedCovers);
            Assert.All(returnedCovers, id => Assert.Equal("C2", id));
            if (!failPreferenceWrite)
            {
                await page.ReloadAsync();
                await Assertions.Expect(tile).ToHaveAttributeAsync("data-cover-id", "C2");
            }
        });
    }
}
