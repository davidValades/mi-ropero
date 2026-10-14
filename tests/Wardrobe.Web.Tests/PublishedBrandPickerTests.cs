using System.Text.Json;
using Microsoft.Playwright;
using Xunit;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Wardrobe.Contracts;
using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Offline;
using Wardrobe.Web.Tests.Fakes;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task TwoOfflineDevicesSelectingLegacyBrandConvergeWithoutUnresolvableReview()
    {
        await using var host = await PublishedPwaHost.StartAsync();
        using var firstHttp = new HttpClient { BaseAddress = new(host.Url) };
        using var secondHttp = new HttpClient { BaseAddress = new(host.Url) };
        firstHttp.DefaultRequestHeaders.Add("Cookie", "mi_ropero_session=" + host.SessionToken);
        secondHttp.DefaultRequestHeaders.Add("Cookie", "mi_ropero_session=" + host.SecondSessionToken);
        var firstApi = new HttpWardrobeApiClient(firstHttp); var secondApi = new HttpWardrobeApiClient(secondHttp);
        await firstApi.GetCapabilitiesAsync(default); await secondApi.GetCapabilitiesAsync(default);
        var initial = LocalWardrobeState.ApplyRemote(LocalWardrobeState.Empty, [], await firstApi.PullAsync(0, default));
        var legacy = new[] { "W001", "W002" }.Select((id, index) =>
        {
            var g = initial.Garments[id] with { Brand = "New Balance", BrandId = null, BrandSelectionProtocol = 0 };
            return new SyncOperation(Guid.NewGuid(), host.DeviceId, SyncEntityKind.Garment, id, SyncOperationKind.Upsert,
                g.Version, DateTimeOffset.UtcNow.AddMinutes(-1).AddMilliseconds(index), JsonSerializer.Serialize(g, JsonSerializerOptions.Web));
        }).ToArray();
        Assert.All(await firstApi.PushAsync(new(legacy) { BrandCatalogProtocol = 1 }, default), r => Assert.Equal(SyncApplyStatus.Applied, r.Status));
        var catalog = LocalWardrobeState.ApplyRemote(LocalWardrobeState.Empty, [], await firstApi.PullAsync(0, default));
        var firstStore = new FakeLocalWardrobeStore(); var secondStore = new FakeLocalWardrobeStore();
        await firstStore.SaveSnapshotAsync(catalog with { DeviceId = host.DeviceId }, default);
        await secondStore.SaveSnapshotAsync(catalog with { DeviceId = host.SecondDeviceId }, default);
        var first = new PwaWardrobeState(firstStore, new(firstApi, firstStore));
        var second = new PwaWardrobeState(secondStore, new(secondApi, secondStore));
        foreach (var (state, id) in new[] { (first, "W001"), (second, "W002") })
        {
            await state.LoadAsync(default);
            var draft = GarmentEditorSession.Open(state.Local.Garments[id]); draft.EnableBrandSelection(state.BrandCatalog);
            draft.Brands!.Search("new"); draft.Brands.Select(Assert.Single(draft.Brands.Find(state.BrandUsage)));
            await state.SaveGarmentAsync(draft, default);
        }
        Assert.Equal(SyncStatus.Synchronized, await first.SynchronizeAsync(default));
        Assert.Equal(SyncStatus.Synchronized, await second.SynchronizeAsync(default));
        await first.SynchronizeAsync(default);
        Assert.Empty(first.Local.ChangeReviews); Assert.Empty(second.Local.ChangeReviews);
        Assert.Empty(first.Local.Outbox); Assert.Empty(second.Local.Outbox);
        Assert.Equal(first.Local.Garments["W001"].BrandId, second.Local.Garments["W002"].BrandId);
        Assert.NotNull(second.Local.Garments["W002"].BrandId);
        Assert.Single(second.Local.Brands.Values, b => b.DisplayName == "New Balance" && b.MergedIntoId is null);
        Assert.Equal(catalog.Garments["W001"].Photos, first.Local.Garments["W001"].Photos);
        Assert.Equal(catalog.Garments["W002"].Photos, second.Local.Garments["W002"].Photos);
    }

    private static async Task OpenBrandEditor(IPage page)
    {
        await EnsureGarmentCardsAsync(page);
        await page.Locator("#garment-W002").ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Completar datos", Exact = true }).ClickAsync();
    }

    [Fact]
    public async Task BrandTypoStaysUnresolvedUntilUserSelectsSuggestion()
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            await OpenBrandEditor(page);
            var search = page.GetByRole(AriaRole.Combobox, new() { Name = "Marca", Exact = true });
            await search.FillAsync("Scaplers");
            await Assertions.Expect(page.Locator(".brand-suggestion")).ToContainTextAsync("Scalpers");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar información", Exact = true }).ClickAsync();
            await Assertions.Expect(page.Locator(".field-error[role=alert]")).ToContainTextAsync("Selecciona una marca");
            await Assertions.Expect(search).ToHaveValueAsync("Scaplers");
            await search.FocusAsync();
            await search.PressAsync("Escape");
            await Assertions.Expect(search).ToHaveAttributeAsync("aria-expanded", "false");
            await Assertions.Expect(page.Locator(".garment-metadata-editor")).ToBeVisibleAsync();
            await search.FocusAsync();
            await search.FillAsync("Scaplers");
            var suggestion = page.Locator(".brand-suggestion");
            Assert.True((await suggestion.BoundingBoxAsync())!.Height >= 44);
            await suggestion.ClickAsync();
            await Assertions.Expect(search).ToHaveValueAsync("Scalpers");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar información", Exact = true }).ClickAsync();
            await Assertions.Expect(page.Locator(".garment-information")).ToContainTextAsync("Scalpers");
        });
    }

    [Fact]
    public async Task BrandCreationRequiresConfirmationAndDiscardCreatesNoOrphan()
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            await OpenBrandEditor(page);
            var search = page.GetByRole(AriaRole.Combobox, new() { Name = "Marca", Exact = true });
            await search.FillAsync("Marca Nueva");
            await page.GetByRole(AriaRole.Button, new() { Name = "+ Añadir nueva marca", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar nueva marca", Exact = true }).ClickAsync();
            await Assertions.Expect(page.Locator(".brand-selection-hint")).ToContainTextAsync("Se añadirá al guardar");
            await page.GetByRole(AriaRole.Button, new() { Name = "Cancelar", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Descartar cambios", Exact = true }).ClickAsync();
            var unchanged = await page.EvaluateAsync<bool>("async()=>{const e=JSON.parse(await(await import('/js/wardrobe-indexeddb.js')).read());return !Object.values(e.state.brands??{}).some(b=>b.displayName==='Marca Nueva')&&!e.outbox.some(o=>o.entityKind===5);}");
            Assert.True(unchanged);
            await page.GetByRole(AriaRole.Button, new() { Name = "Completar datos", Exact = true }).ClickAsync();
            await search.FillAsync("Marca Nueva");
            await page.GetByRole(AriaRole.Button, new() { Name = "+ Añadir nueva marca", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar nueva marca", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar información", Exact = true }).ClickAsync();
            await Assertions.Expect(page.Locator(".garment-information")).ToContainTextAsync("Marca Nueva");
            await page.ReloadAsync();
            var raw = await page.EvaluateAsync<string>("async()=>await(await import('/js/wardrobe-indexeddb.js')).read()");
            using var stored = JsonDocument.Parse(raw);
            var garment = stored.RootElement.GetProperty("state").GetProperty("garments").GetProperty("W002");
            Assert.Equal("Marca Nueva", garment.GetProperty("brand").GetString());
            Assert.Equal(1, garment.GetProperty("brandSelectionProtocol").GetInt32());
            var brand = stored.RootElement.GetProperty("state").GetProperty("brands").GetProperty(garment.GetProperty("brandId").GetString()!);
            Assert.Equal("Marca Nueva", brand.GetProperty("displayName").GetString());
            // IndexedDB getAll() returns primary-key order, not causal delivery order.
            var operations = JsonSerializer.Deserialize<SyncOperation[]>(stored.RootElement.GetProperty("outbox").GetRawText(), JsonSerializerOptions.Web)!
                .Where(o => o.EntityKind == SyncEntityKind.Brand || o.EntityId == "W002").ToArray();
            Assert.Equal(2, operations.Length);
            var create = Assert.Single(operations, o => o.EntityKind == SyncEntityKind.Brand);
            var save = Assert.Single(operations, o => o.EntityKind == SyncEntityKind.Garment);
            Assert.True(create.ClientChangedAtUtc < save.ClientChangedAtUtc);
        });
    }

    [Fact]
    public async Task IndexedDbBrandOnlyChangeRejectsStaleSnapshotWithoutLosingCatalog()
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            var result = await page.EvaluateAsync<string>("""
                async()=>{
                    const m=await import('/js/wardrobe-indexeddb.js');
                    const before=JSON.parse(await m.read());
                    const actual=structuredClone(before);
                    const id='ed901001-a714-4000-8000-000000000003';
                    actual.state.brands={...(actual.state.brands??{}),[id]:{id,displayName:'Scalpers Original',normalizedKey:'scalpersoriginal',aliases:['Scalpers'],version:2,mergedIntoId:null}};
                    actual.state.brandCatalogRevision=42; actual.state.brandCatalogInitialized=true;
                    await m.saveSnapshot(JSON.stringify(actual.state),JSON.stringify(actual.outbox));
                    const next=structuredClone(before); next.state.garments.W002.size='XL';
                    const accepted=await m.trySaveSnapshot(JSON.stringify(before),JSON.stringify(next));
                    const persisted=JSON.parse(await m.read());
                    return JSON.stringify({accepted,brand:persisted.state.brands?.[id]?.displayName,revision:persisted.state.brandCatalogRevision,size:persisted.state.garments.W002.size,originalSize:before.state.garments.W002.size});
                }
                """);
            using var doc = JsonDocument.Parse(result); var value = doc.RootElement;
            Assert.False(value.GetProperty("accepted").GetBoolean());
            Assert.Equal("Scalpers Original", value.GetProperty("brand").GetString());
            Assert.Equal(42, value.GetProperty("revision").GetInt64());
            Assert.Equal(value.GetProperty("originalSize").GetString(), value.GetProperty("size").GetString());
        });
    }

    [Fact]
    public async Task ClearBrandPersistsExplicitEmptySelection()
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            await OpenBrandEditor(page);
            await page.GetByRole(AriaRole.Combobox, new() { Name = "Marca", Exact = true }).FillAsync("sca");
            await page.GetByRole(AriaRole.Option, new() { Name = "Scalpers", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar información", Exact = true }).ClickAsync();
            await Assertions.Expect(page.Locator(".garment-information")).ToContainTextAsync("Scalpers");
            await page.GetByRole(AriaRole.Button, new() { Name = "Completar datos", Exact = true }).ClickAsync();
            await page.Locator(".brand-clear").ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar información", Exact = true }).ClickAsync();
            await Assertions.Expect(page.Locator(".garment-information")).ToBeVisibleAsync();
            await page.ReloadAsync();
            Assert.True(await page.EvaluateAsync<bool>("async()=>{const g=JSON.parse(await(await import('/js/wardrobe-indexeddb.js')).read()).state.garments.W002;return g.brandId===null&&g.brand===null&&g.brandSelectionProtocol===1;}"));
        });
    }

    [Fact]
    public async Task BrandPickerSelectsCanonicalAliasWithKeyboardAndPersistsOffline()
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            await EnsureGarmentCardsAsync(page);
            await page.Locator("#garment-W002").ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Completar datos", Exact = true }).ClickAsync();
            var search = page.GetByRole(AriaRole.Combobox, new() { Name = "Marca", Exact = true });
            await search.FillAsync("sca");
            await Assertions.Expect(page.GetByRole(AriaRole.Option, new() { Name = "Scalpers", Exact = true })).ToBeVisibleAsync();
            await page.WaitForFunctionAsync("()=>{const r=document.querySelector('.brand-results')?.getBoundingClientRect();const a=document.querySelector('.metadata-actions')?.getBoundingClientRect();return r&&a&&r.bottom<=a.top+1;}");
            var results = await page.Locator(".brand-results").BoundingBoxAsync();
            var actions = await page.Locator(".metadata-actions").BoundingBoxAsync();
            Assert.NotNull(results); Assert.NotNull(actions); Assert.True(results.Y + results.Height <= actions.Y + 1);
            await page.ScreenshotAsync(new() { Path = Path.Combine(RepositoryRoot(), "artifacts", "today-tests", "brand-picker-prefix.png"), FullPage = false });
            await search.FillAsync("SCALPERS Co.");
            await search.PressAsync("ArrowDown");
            await search.PressAsync("Enter");
            await Assertions.Expect(search).ToHaveValueAsync("Scalpers");
            await Assertions.Expect(page.Locator(".garment-metadata-editor")).ToBeVisibleAsync();
            await page.GetByLabel("Talla", new() { Exact = true }).FillAsync("XL");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar información", Exact = true }).ClickAsync();
            await Assertions.Expect(page.Locator(".garment-information")).ToContainTextAsync("Scalpers");
            await page.ReloadAsync();
            var raw = await page.EvaluateAsync<string>("async()=>await(await import('/js/wardrobe-indexeddb.js')).read()");
            using var json = JsonDocument.Parse(raw);
            var garment = json.RootElement.GetProperty("state").GetProperty("garments").GetProperty("W002");
            Assert.Equal("ed901001-a714-4000-8000-000000000003", garment.GetProperty("brandId").GetString());
            Assert.Equal("Scalpers", garment.GetProperty("brand").GetString());
            Assert.Equal("XL", garment.GetProperty("size").GetString());
            Assert.Equal(1, garment.GetProperty("brandSelectionProtocol").GetInt32());
        });
    }
}
