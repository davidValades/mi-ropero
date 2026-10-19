using System.Text.Json;
using Microsoft.Playwright;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task LegacyReviewCacheCanSaveMetadataWithoutDroppingTheReview()
    {
        await WithEditorPage(async (page, context, host) =>
        {
            await page.GotoAsync(host.Url + "/armario");
            await page.GetByText("Al día", new() { Exact = true }).WaitForAsync();
            await context.SetOfflineAsync(true);
            var reviewId = "11111111-1111-4111-8111-111111111111";
            await page.EvaluateAsync("""
                async reviewId => {
                    const m = await import('/js/wardrobe-indexeddb.js');
                    const e = JSON.parse(await m.read());
                    e.state.changeReviews = [{operationId:reviewId,
                        attempted:{operationId:reviewId,deviceId:e.state.deviceId,entityKind:1,
                            entityId:'W001',kind:0,baseVersion:0,clientChangedAtUtc:'2026-10-01T10:00:00+00:00',
                            payloadJson:'{"itemId":"W001","isFavorite":true,"version":0}'},
                        detail:'conflict_lost',basePayloadJson:null,
                        remotePayloadJson:'{"itemId":"W001","isFavorite":false,"version":1}',remoteVersion:1}];
                    await m.saveSnapshot(JSON.stringify(e.state), JSON.stringify(e.outbox));
                }
                """, reviewId);
            var before = await ReadLocalEnvelope(page);
            await page.ReloadAsync();
            await OpenBrandEditor(page);
            await page.GetByLabel("Talla", new() { Exact = true }).FillAsync("XL");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar información", Exact = true }).ClickAsync();
            await Assertions.Expect(page.Locator(".garment-metadata-editor")).ToHaveCountAsync(0);
            var saved = await ReadLocalEnvelope(page);
            Assert.Equal("XL", saved.GetProperty("state").GetProperty("garments").GetProperty("W002").GetProperty("size").GetString());
            var review = Assert.Single(saved.GetProperty("state").GetProperty("changeReviews").EnumerateArray());
            Assert.Equal(reviewId, review.GetProperty("operationId").GetString());
            Assert.Equal(before.GetProperty("state").GetProperty("changeReviews")[0].GetProperty("attempted").GetProperty("payloadJson").GetString(),
                review.GetProperty("attempted").GetProperty("payloadJson").GetString());
            Assert.False(review.GetProperty("remoteAbsenceConfirmed").GetBoolean());
            Assert.Single(saved.GetProperty("outbox").EnumerateArray());
            await context.SetOfflineAsync(false);
            await page.GotoAsync(host.Url + "/ajustes");
            await page.GetByRole(AriaRole.Button, new() { Name = "Sincronizar ahora", Exact = true }).ClickAsync();
            await page.WaitForFunctionAsync("async () => JSON.parse(await (await import('/js/wardrobe-indexeddb.js')).read()).outbox.length === 0");
            var synced = await ReadLocalEnvelope(page);
            Assert.Equal("XL", synced.GetProperty("state").GetProperty("garments").GetProperty("W002").GetProperty("size").GetString());
            Assert.Equal(reviewId, Assert.Single(synced.GetProperty("state").GetProperty("changeReviews").EnumerateArray()).GetProperty("operationId").GetString());
        });
    }

    [Fact]
    public async Task LegacyReviewDefaultDoesNotHideAConcurrentAbsenceConfirmation()
    {
        await WithEditorPage(async (page, context, host) =>
        {
            await page.GotoAsync(host.Url + "/armario");
            await page.GetByText("Al día", new() { Exact = true }).WaitForAsync();
            await context.SetOfflineAsync(true);
            var result = await page.EvaluateAsync<bool[]>("""
                async () => {
                    const m = await import('/js/wardrobe-indexeddb.js');
                    const before = JSON.parse(await m.read());
                    before.state.changeReviews = [{operationId:'11111111-1111-4111-8111-111111111111',
                        attempted:{operationId:'11111111-1111-4111-8111-111111111111',deviceId:before.state.deviceId,
                            entityKind:1,entityId:'W001',kind:0,baseVersion:0,clientChangedAtUtc:'2026-10-01T10:00:00+00:00',
                            payloadJson:'{"itemId":"W001","isFavorite":true,"version":0}'},
                        detail:'conflict_lost',basePayloadJson:null,remotePayloadJson:null,remoteVersion:0}];
                    await m.saveSnapshot(JSON.stringify(before.state),JSON.stringify(before.outbox));
                    const other = structuredClone(before); other.state.changeReviews[0].remoteAbsenceConfirmed = true;
                    await m.saveSnapshot(JSON.stringify(other.state),JSON.stringify(other.outbox));
                    const next = structuredClone(before); next.state.garments.W002.size = 'XL';
                    const accepted = await m.trySaveSnapshot(JSON.stringify(before),JSON.stringify(next));
                    const actual = JSON.parse(await m.read());
                    return [accepted,actual.state.changeReviews[0].remoteAbsenceConfirmed,
                        actual.state.garments.W002.size === before.state.garments.W002.size];
                }
                """);
            Assert.Equal(new[] { false, true, true }, result);
        });
    }

    [Theory]
    [InlineData("brand")]
    [InlineData("photo")]
    public async Task LegacyOptionalFieldsAllowMetadataSaveWithoutDroppingPendingChanges(string legacyFields)
    {
        await WithEditorPage(async (page, context, host) =>
        {
            await page.GotoAsync(host.Url + "/armario");
            await page.GetByText("Al día", new() { Exact = true }).WaitForAsync();
            await context.SetOfflineAsync(true);
            var pendingId = Guid.NewGuid().ToString("D");
            await page.EvaluateAsync("""
                async ({legacyFields, pendingId}) => {
                    const m = await import('/js/wardrobe-indexeddb.js');
                    const e = JSON.parse(await m.read());
                    for (const garment of Object.values(e.state.garments)) {
                        if (legacyFields === 'brand') {
                            delete garment.brandId; delete garment.brandSelectionProtocol;
                        } else for (const photo of garment.photos) {
                            delete photo.sourceSha256; delete photo.sourceBytes; delete photo.sourceContentType;
                        }
                    }
                    e.outbox.push({operationId:pendingId, deviceId:e.state.deviceId, entityKind:1,
                        entityId:'W001', kind:0, baseVersion:0, clientChangedAtUtc:'2026-10-16T10:00:00Z',
                        payloadJson:'{"itemId":"W001","isFavorite":true,"version":0}'});
                    await m.saveSnapshot(JSON.stringify(e.state), JSON.stringify(e.outbox));
                }
                """, new { legacyFields, pendingId });
            var before = await ReadLocalEnvelope(page);
            await page.ReloadAsync();
            await OpenBrandEditor(page);
            await page.GetByLabel("Talla", new() { Exact = true }).FillAsync("XL");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar información", Exact = true }).ClickAsync();
            await Assertions.Expect(page.Locator(".garment-metadata-editor")).ToHaveCountAsync(0);
            var saved = await ReadLocalEnvelope(page);
            Assert.Equal("XL", saved.GetProperty("state").GetProperty("garments").GetProperty("W002").GetProperty("size").GetString());
            Assert.Equal(before.GetProperty("state").GetProperty("garments").EnumerateObject().Count(),
                saved.GetProperty("state").GetProperty("garments").EnumerateObject().Count());
            var retained = Assert.Single(saved.GetProperty("outbox").EnumerateArray(), o => o.GetProperty("operationId").GetString() == pendingId);
            Assert.Equal("{\"itemId\":\"W001\",\"isFavorite\":true,\"version\":0}", retained.GetProperty("payloadJson").GetString());
            Assert.Equal(2, saved.GetProperty("outbox").GetArrayLength());
            var photo = saved.GetProperty("state").GetProperty("garments").GetProperty("W002").GetProperty("photos")[0];
            Assert.Equal(before.GetProperty("state").GetProperty("garments").GetProperty("W002").GetProperty("photos")[0].GetProperty("relativePath").GetString(), photo.GetProperty("relativePath").GetString());
            await page.ReloadAsync();
            Assert.Equal("XL", (await ReadLocalEnvelope(page)).GetProperty("state").GetProperty("garments").GetProperty("W002").GetProperty("size").GetString());
            await context.SetOfflineAsync(false);
            await page.GotoAsync(host.Url + "/ajustes");
            await page.GetByRole(AriaRole.Button, new() { Name = "Sincronizar ahora", Exact = true }).ClickAsync();
            await page.GetByText("Al día", new() { Exact = true }).WaitForAsync();
            var synced = await ReadLocalEnvelope(page);
            Assert.Empty(synced.GetProperty("outbox").EnumerateArray());
            Assert.Equal("XL", synced.GetProperty("state").GetProperty("garments").GetProperty("W002").GetProperty("size").GetString());
        });
    }

    [Fact]
    public async Task LegacyBrandCacheCanCreateOutfitOffline()
    {
        await WithEditorPage(async (page, context, host) =>
        {
            await page.GotoAsync(host.Url + "/armario");
            await page.GetByText("Al día", new() { Exact = true }).WaitForAsync();
            await context.SetOfflineAsync(true);
            await page.EvaluateAsync("""
                async () => {
                    const m = await import('/js/wardrobe-indexeddb.js');
                    const e = JSON.parse(await m.read());
                    for (const garment of Object.values(e.state.garments)) {
                        delete garment.brandId; delete garment.brandSelectionProtocol;
                    }
                    await m.saveSnapshot(JSON.stringify(e.state), JSON.stringify(e.outbox));
                }
                """);
            await page.ReloadAsync();
            await EnsureGarmentCardsAsync(page);
            await page.Locator("#garment-W002").ClickAsync();
            await page.GetByRole(AriaRole.Tab, new() { Name = "Conjunto", Exact = true }).ClickAsync();
            await CompleteSlot(page, "modal", "Tops", "W005", "Cambiar parte de arriba");
            await CompleteSlot(page, "modal", "Footwear", "W003", "Cambiar calzado");
            await page.GetByLabel("Nombre del outfit").FillAsync("Guardado desde caché antigua");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Status).GetByText("Outfit guardado", new() { Exact = false }).WaitForAsync();
            var outfit = Assert.Single((await ReadLocalEnvelope(page)).GetProperty("state").GetProperty("outfits").EnumerateObject(),
                p => p.Value.GetProperty("name").GetString() == "Guardado desde caché antigua");
            Assert.Equal(new[] { "W005", "W002", "W003" }, outfit.Value.GetProperty("itemIds").EnumerateArray().Select(v => v.GetString()).ToArray());
        });
    }

    [Theory]
    [InlineData("brandId")]
    [InlineData("brandSelectionProtocol")]
    [InlineData("sourceSha256")]
    [InlineData("sourceBytes")]
    [InlineData("sourceContentType")]
    public async Task OptionalDefaultsDoNotHideRealConcurrentChanges(string field)
    {
        await WithEditorPage(async (page, context, host) =>
        {
            await page.GotoAsync(host.Url + "/armario");
            await page.GetByText("Al día", new() { Exact = true }).WaitForAsync();
            await context.SetOfflineAsync(true);
            var result = await page.EvaluateAsync<bool[]>("""
                async field => {
                    const m = await import('/js/wardrobe-indexeddb.js');
                    const expected = JSON.parse(await m.read());
                    const other = structuredClone(expected);
                    const target = field.startsWith('source') ? other.state.garments.W002.photos[0] : other.state.garments.W002;
                    const value = {brandId:'11111111-1111-4111-8111-111111111111', brandSelectionProtocol:1,
                        sourceSha256:'a'.repeat(64), sourceBytes:12345, sourceContentType:'image/webp'}[field];
                    target[field] = value;
                    await m.saveSnapshot(JSON.stringify(other.state), JSON.stringify(other.outbox));
                    const next = structuredClone(expected); next.state.garments.W002.size = 'XL';
                    const accepted = await m.trySaveSnapshot(JSON.stringify(expected), JSON.stringify(next));
                    const saved = JSON.parse(await m.read());
                    const actual = field.startsWith('source') ? saved.state.garments.W002.photos[0] : saved.state.garments.W002;
                    return [accepted, actual[field] === value, saved.state.garments.W002.size === expected.state.garments.W002.size];
                }
                """, field);
            Assert.Equal(new[] { false, true, true }, result);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MobileEditingFieldsStayReadableWithoutDisablingUserZoom(bool largeText)
    {
        await using var host = await PublishedPwaHost.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Webkit.LaunchAsync(new() { Headless = true });
        await using var context = await browser.NewContextAsync(new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, IsMobile = true, HasTouch = true,
            ServiceWorkers = ServiceWorkerPolicy.Block
        });
        await context.AddCookiesAsync([new Cookie { Name = "mi_ropero_session", Value = host.SessionToken, Url = host.Url }]);
        var page = await context.NewPageAsync();
        await page.GotoAsync(host.Url);
        await SeedTrustedDeviceAsync(page, host.DeviceId);
        await page.GotoAsync(host.Url + "/armario");
        await page.GetByText("Al día", new() { Exact = true }).WaitForAsync();
        if (largeText) await page.AddStyleTagAsync(new() { Content = "html { font-size: 200%; }" });
        await OpenBrandEditor(page);
        var fields = page.Locator(".garment-metadata-editor input, .garment-metadata-editor textarea");
        Assert.True(await fields.CountAsync() >= 10);
        foreach (var field in await fields.AllAsync())
        {
            Assert.True(await field.EvaluateAsync<bool>("e => parseFloat(getComputedStyle(e).fontSize) >= 16"), await field.EvaluateAsync<string>("e => e.outerHTML"));
        }
        await page.GetByLabel("Talla", new() { Exact = true }).FillAsync("XL");
        await Assertions.Expect(page.GetByLabel("Talla", new() { Exact = true })).ToHaveValueAsync("XL");
        var viewport = await page.Locator("meta[name=viewport]").GetAttributeAsync("content");
        Assert.DoesNotContain("user-scalable=no", viewport);
        Assert.DoesNotContain("maximum-scale=1", viewport);
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
        await page.GetByRole(AriaRole.Button, new() { Name = "Guardar información", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator(".garment-metadata-editor")).ToHaveCountAsync(0);
        Assert.Equal("XL", (await ReadLocalEnvelope(page)).GetProperty("state").GetProperty("garments").GetProperty("W002").GetProperty("size").GetString());
    }

    private static async Task<JsonElement> ReadLocalEnvelope(IPage page)
    {
        using var json = JsonDocument.Parse(await page.EvaluateAsync<string>("async () => (await import('/js/wardrobe-indexeddb.js')).read()"));
        return json.RootElement.Clone();
    }
}
