using System.Text.Json;
using Microsoft.Playwright;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task LegacyLaundryOmissionCanCompareAndSwapWithoutLosingCatalog()
    {
        await WithEditorPage(async (page, context, host) =>
        {
            await page.GotoAsync(host.Url + "/armario");
            await page.GetByText("Al día", new() { Exact = true }).WaitForAsync();
            await context.SetOfflineAsync(true);
            var result = await page.EvaluateAsync<string>("""
                async () => {
                    const m = await import('/js/wardrobe-indexeddb.js');
                    const old = JSON.parse(await m.read());
                    for (const garment of Object.values(old.state.garments)) delete garment.laundry;
                    await m.saveSnapshot(JSON.stringify(old.state), JSON.stringify(old.outbox));
                    const expected = JSON.parse(await m.read());
                    for (const garment of Object.values(expected.state.garments)) garment.laundry = null;
                    const next = structuredClone(expected);
                    next.state.favoriteItemIds = ['W002'];
                    const accepted = await m.trySaveSnapshot(JSON.stringify(expected), JSON.stringify(next));
                    return JSON.stringify({accepted, count:Object.keys(old.state.garments).length, stored:JSON.parse(await m.read())});
                }
                """);
            using var doc = JsonDocument.Parse(result);
            Assert.True(doc.RootElement.GetProperty("accepted").GetBoolean());
            var saved = doc.RootElement.GetProperty("stored").GetProperty("state");
            Assert.Equal(doc.RootElement.GetProperty("count").GetInt32(), saved.GetProperty("garments").EnumerateObject().Count());
            Assert.Equal("W002", saved.GetProperty("favoriteItemIds")[0].GetString());
        });
    }
    [Fact]
    public async Task LegacyWebSnapshotRefetchesProfilesEvenAfterOldClientAdvancedCursor()
    {
        await WithEditorPage(async (page, context, host) =>
        {
            await page.GotoAsync(host.Url + "/armario");
            await page.GetByText("Al día", new() { Exact = true }).WaitForAsync();
            Assert.Equal(3, await ReadProfile(page, "W002"));
            var retainedPhoto = await page.EvaluateAsync<string>("async () => JSON.stringify(JSON.parse(await (await import('/js/wardrobe-indexeddb.js')).read()).state.garments.W002.photos)");
            await page.EvaluateAsync("""
                async () => {
                    const m = await import('/js/wardrobe-indexeddb.js');
                    const e = JSON.parse(await m.read());
                    for (const garment of Object.values(e.state.garments)) delete garment.styleProfile;
                    e.state.outfits['LOCAL'] = {id:'LOCAL',name:'Conservar mi conjunto',itemIds:['W001','W002'],isDeleted:false,version:0};
                    e.state.favoriteItemIds = ['W002'];
                    await m.saveSnapshot(JSON.stringify(e.state), JSON.stringify(e.outbox));
                }
                """);
            // The legacy cursor already points at the newest server revision: incremental pull alone cannot repair this.
            await page.ReloadAsync();
            await page.GetByText("Al día", new() { Exact = true }).WaitForAsync(new() { Timeout = 15000 });
            Assert.Equal(3, await ReadProfile(page, "W002"));
            var recovered = await page.EvaluateAsync<string>("async () => (await import('/js/wardrobe-indexeddb.js')).read()");
            using var doc = JsonDocument.Parse(recovered);
            var state = doc.RootElement.GetProperty("state");
            Assert.Equal("Conservar mi conjunto", state.GetProperty("outfits").GetProperty("LOCAL").GetProperty("name").GetString());
            Assert.Equal("W002", state.GetProperty("favoriteItemIds")[0].GetString());
            Assert.Equal(retainedPhoto, state.GetProperty("garments").GetProperty("W002").GetProperty("photos").GetRawText());
            Assert.True(state.GetProperty("cursor").GetInt64() > 0);
        }, new() { ["W002"] = GarmentStyleProfile.SmartCasual });
    }

    [Fact]
    public async Task LegacyWebSnapshotCanCompareAndSwapWithoutDroppingPendingEdits()
    {
        await WithEditorPage(async (page, context, host) =>
        {
            await page.GotoAsync(host.Url + "/armario");
            await page.GetByText("Al día", new() { Exact = true }).WaitForAsync();
            await context.SetOfflineAsync(true);
            var result = await page.EvaluateAsync<string>("""
                async deviceId => {
                    const m = await import('/js/wardrobe-indexeddb.js');
                    const e = JSON.parse(await m.read());
                    for (const garment of Object.values(e.state.garments)) delete garment.styleProfile;
                    const operation = {operationId:'eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee',deviceId,entityKind:2,entityId:'LOCAL',kind:0,baseVersion:0,
                        clientChangedAtUtc:'2026-10-03T10:00:00.000Z',payloadJson:'{"id":"LOCAL","name":"Pendiente","itemIds":["W002"],"isDeleted":false,"version":0}'};
                    await m.saveSnapshot(JSON.stringify(e.state), JSON.stringify([operation]));
                    const expected = JSON.parse(await m.read());
                    for (const garment of Object.values(expected.state.garments)) garment.styleProfile ??= 0;
                    const next = structuredClone(expected);
                    next.state.favoriteItemIds = ['W002'];
                    const accepted = await m.trySaveSnapshot(JSON.stringify(expected), JSON.stringify(next));
                    return JSON.stringify({accepted, operation, stored:JSON.parse(await m.read())});
                }
                """, host.DeviceId.ToString("D"));
            using var doc = JsonDocument.Parse(result);
            Assert.True(doc.RootElement.GetProperty("accepted").GetBoolean());
            Assert.Equal(doc.RootElement.GetProperty("operation").GetRawText(), doc.RootElement.GetProperty("stored").GetProperty("outbox")[0].GetRawText());
            Assert.Equal("W002", doc.RootElement.GetProperty("stored").GetProperty("state").GetProperty("favoriteItemIds")[0].GetString());
        });
    }

    [Fact]
    public async Task ExplicitUnknownStyleDoesNotTriggerRepeatedFullCatalogRefresh()
    {
        await WithEditorPage(async (page, context, host) =>
        {
            await page.GotoAsync(host.Url + "/armario");
            await page.GetByText("Al día", new() { Exact = true }).WaitForAsync();
            Assert.Equal(0, await ReadProfile(page, "W002"));
            var cursor = await page.EvaluateAsync<long>("async () => JSON.parse(await (await import('/js/wardrobe-indexeddb.js')).read()).state.cursor");
            Assert.True(cursor > 0);
            await page.ReloadAsync();
            await page.GetByText("Al día", new() { Exact = true }).WaitForAsync();
            Assert.Equal(cursor, await page.EvaluateAsync<long>("async () => JSON.parse(await (await import('/js/wardrobe-indexeddb.js')).read()).state.cursor"));
        }, new() { ["W002"] = GarmentStyleProfile.Unknown });
    }
}
