using Microsoft.Playwright;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task LegacyCacheCanRecordWearWithoutLosingPendingChanges()
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            var pendingId = Guid.NewGuid().ToString();
            await page.EvaluateAsync("""
                async pendingId => {
                    const m = await import('/js/wardrobe-indexeddb.js');
                    const saved = JSON.parse(await m.read());
                    for (const garment of Object.values(saved.state.garments)) delete garment.styleAttributes;
                    saved.outbox.push({operationId:pendingId, deviceId:saved.state.deviceId, entityKind:1,
                        entityId:'W001', kind:0, baseVersion:0, clientChangedAtUtc:'2026-10-08T10:00:00Z',
                        payloadJson:JSON.stringify({itemId:'W001', isFavorite:true, version:0})});
                    await m.saveSnapshot(JSON.stringify(saved.state), JSON.stringify(saved.outbox));
                }
                """, pendingId);
            await page.ReloadAsync();
            await page.Locator("[data-today-outfit]").First.ClickAsync();
            var dialog = page.Locator("#today-outfit-dialog");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Me lo pongo hoy", Exact = true }).ClickAsync();
            await Assertions.Expect(dialog.GetByRole(AriaRole.Button, new() { Name = "Deshacer uso del outfit", Exact = true })).ToBeVisibleAsync();
            var saved = await page.EvaluateAsync<string>("async()=>{const m=await import('/js/wardrobe-indexeddb.js');return await m.read();}");
            using var json = System.Text.Json.JsonDocument.Parse(saved);
            Assert.Contains(json.RootElement.GetProperty("outbox").EnumerateArray(), op => op.GetProperty("operationId").GetString() == pendingId);
            Assert.NotEmpty(json.RootElement.GetProperty("state").GetProperty("wearHistory").EnumerateArray());
        });
    }

    [Fact]
    public async Task PreferenceBootstrapUsesRealIndexedDbCompareAndSwap()
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            var result = await page.EvaluateAsync<bool[]>("""
                async key => {
                    const m = await import('/js/wardrobe-indexeddb.js');
                    const before = JSON.parse(await m.read());
                    const first = structuredClone(before);
                    const preference = {key, itemIds:['W001'], value:1, isDeleted:false, version:2};
                    first.state.outfitPreferences = {[key]:preference};
                    first.state.canonicalOutfitPreferences = {[key]:preference};
                    first.state.outfitPreferencesInitialized = true;
                    first.state.outfitPreferenceRevision = 10;
                    const accepted = await m.trySaveSnapshot(JSON.stringify(before), JSON.stringify(first));
                    const stale = structuredClone(before);
                    stale.state.outfitPreferences = {};
                    stale.state.canonicalOutfitPreferences = {};
                    stale.state.outfitPreferencesInitialized = false;
                    stale.state.outfitPreferenceRevision = 0;
                    const staleAccepted = await m.trySaveSnapshot(JSON.stringify(before), JSON.stringify(stale));
                    const saved = JSON.parse(await m.read());
                    return [accepted, staleAccepted, saved.state.outfitPreferencesInitialized === true,
                        saved.state.outfitPreferences[key]?.value === 1];
                }
                """, OutfitPreferenceKey.Create(["W001"]));
            Assert.Equal(new[] { true, false, true, true }, result);
        });
    }
}
