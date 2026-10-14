using Microsoft.Playwright;
using Xunit;

namespace Wardrobe.Web.Tests;
public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task OfflineEditThenRemoteConflictKeepsBothForReview()
    {
        await WithEditorPage(async (page, first, host) =>
        {
            await using var second = await first.Browser!.NewContextAsync();
            await second.AddCookiesAsync([new Cookie { Name="mi_ropero_session", Value=host.SecondSessionToken, Url=host.Url }]);
            var other=await second.NewPageAsync(); await other.GotoAsync(host.Url); await SeedTrustedDeviceAsync(other,host.SecondDeviceId);
            foreach(var current in new[]{page,other}) { await current.GotoAsync(host.Url+"/armario"); await current.GetByText("Al día",new(){Exact=true}).WaitForAsync(); await current.GetByRole(AriaRole.Button,new(){Name="Ver todo",Exact=true}).ClickAsync(); await current.WaitForFunctionAsync("!!navigator.serviceWorker.controller"); }
            await first.SetOfflineAsync(true);
            foreach(var pair in new[]{(page,"XL"),(other,"M")})
            {
                await pair.Item1.Locator("#garment-W002").ClickAsync();
                await pair.Item1.GetByRole(AriaRole.Button,new(){Name="Completar datos",Exact=true}).ClickAsync();
                await pair.Item1.GetByLabel("Talla",new(){Exact=true}).FillAsync(pair.Item2);
                await pair.Item1.GetByRole(AriaRole.Button,new(){Name="Guardar información",Exact=true}).ClickAsync();
            }
            await other.ReloadAsync(); await other.GetByText("Al día",new(){Exact=true}).WaitForAsync();
            await first.SetOfflineAsync(false); await page.ReloadAsync();
            await page.GetByText("1 cambio pendiente",new(){Exact=true}).WaitForAsync();
            await page.ReloadAsync(); await page.GetByText("1 cambio pendiente",new(){Exact=true}).WaitForAsync();
            var retained=await page.EvaluateAsync<bool>("async()=>{const e=JSON.parse(await(await import('/js/wardrobe-indexeddb.js')).read()); const r=e.state.changeReviews[0]; return e.outbox.length===0 && e.state.garments.W002.size==='M' && JSON.parse(r.attempted.payloadJson).size==='XL' && JSON.parse(r.remotePayloadJson).size==='M';}");
            Assert.True(retained);
        });
    }
    [Fact]
    public async Task TwoDevicesShareMetadataAndSingleDailyUse()
    {
        await WithEditorPage(async (page, first, host) =>
        {
            await using var second = await first.Browser!.NewContextAsync(new() { ViewportSize = new() { Width = 390, Height = 844 }, TimezoneId = "Europe/Madrid" });
            await second.AddCookiesAsync([new Cookie { Name = "mi_ropero_session", Value = host.SecondSessionToken, Url = host.Url }]);
            var other = await second.NewPageAsync(); await other.GotoAsync(host.Url); await SeedTrustedDeviceAsync(other, host.SecondDeviceId);
            await page.GotoAsync(host.Url + "/armario"); await page.GetByText("Al día", new() { Exact = true }).WaitForAsync();
            await other.GotoAsync(host.Url + "/armario"); await other.GetByText("Al día", new() { Exact = true }).WaitForAsync();
            foreach (var current in new[] { page, other }) { await current.WaitForFunctionAsync("!!navigator.serviceWorker.controller"); await current.GetByRole(AriaRole.Button,new() { Name="Ver todo",Exact=true }).ClickAsync(); }
            await first.SetOfflineAsync(true); await second.SetOfflineAsync(true);
            await EnsureGarmentCardsAsync(page); await page.Locator("#garment-W002").ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name="Completar datos",Exact=true }).ClickAsync();
            await page.GetByLabel("Talla",new() {Exact=true}).FillAsync("XL");
            await page.GetByRole(AriaRole.Button,new() {Name="Principal: Azul cielo",Exact=true}).ClickAsync();
            await page.GetByRole(AriaRole.Button,new() {Name="Guardar información",Exact=true}).ClickAsync();
            await page.GetByRole(AriaRole.Button,new() {Name="La he usado hoy",Exact=true}).ClickAsync();
            await page.GetByRole(AriaRole.Button,new() {Name="Confirmar uso",Exact=true}).ClickAsync();
            await other.Locator("#garment-W002").ClickAsync(); await other.GetByRole(AriaRole.Button,new() {Name="La he usado hoy",Exact=true}).ClickAsync();
            await other.GetByRole(AriaRole.Button,new() {Name="Confirmar uso",Exact=true}).ClickAsync();
            await first.SetOfflineAsync(false); await page.ReloadAsync(); await page.GetByText("Al día",new() {Exact=true}).WaitForAsync();
            // The first device changed metadata before recording the same use.
            // The stale protected group must be retained for review, not silently acknowledged.
            await second.SetOfflineAsync(false); await other.ReloadAsync(); await other.GetByText("1 cambio pendiente",new() {Exact=true}).WaitForAsync();
            var rejected = await ReadWearFlowCatalog(other);
            Assert.Empty(rejected.Outbox);
            Assert.Equal("laundry_target_changed", Assert.Single(rejected.ChangeReviews).Detail);
            await page.ReloadAsync(); await page.GetByText("Al día",new() {Exact=true}).WaitForAsync();
            foreach (var current in new[] {page,other})
            {
                var valid=await current.EvaluateAsync<bool>("async()=>{const m=await import('/js/wardrobe-indexeddb.js'); const s=JSON.parse(await m.read()).state; return s.garments.W002.size==='XL' && s.garments.W002.colors==='Azul cielo' && s.wearHistory.filter(w=>w.itemId==='W002'&&!w.isDeleted).length===1;}");
                Assert.True(valid);
            }
        });
    }
    [Fact]
    public async Task LegacyEnvelopeDefaultsAndCasCoverReviewFields()
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            var result = await page.EvaluateAsync<bool>("""
                async () => {
                    const m=await import('/js/wardrobe-indexeddb.js'); const original=JSON.parse(await m.read());
                    delete original.state.pendingBasePayloads; delete original.state.wearVersions; delete original.state.changeReviews;
                    await m.saveSnapshot(JSON.stringify(original.state),JSON.stringify(original.outbox));
                    const normalized=structuredClone(original);
                    normalized.state.pendingBasePayloads={}; normalized.state.wearVersions={}; normalized.state.changeReviews=[];
                    const next=structuredClone(normalized); next.state.cursor++;
                    if (!await m.trySaveSnapshot(JSON.stringify(normalized),JSON.stringify(next))) return false;
                    const other=structuredClone(next);
                    other.state.changeReviews=[{operationId:'11111111-1111-1111-1111-111111111111',detail:'conflict_lost'}];
                    await m.saveSnapshot(JSON.stringify(other.state),JSON.stringify(other.outbox));
                    if(await m.trySaveSnapshot(JSON.stringify(next),JSON.stringify(next))) return false;
                    return JSON.parse(await m.read()).state.changeReviews.length===1;
                }
                """);
            Assert.True(result);
        });
    }

    [Theory]
    [InlineData(360, 780)]
    [InlineData(390, 844)]
    [InlineData(768, 1024)]
    [InlineData(390, 380)]
    public async Task MobileTabsDoNotOverlapCombinationActions(int width, int height)
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            await page.SetViewportSizeAsync(width,height);
            await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
            await EnsureGarmentCardsAsync(page); await page.Locator("#garment-W002").ClickAsync();
            await page.Locator("#garment-tab-outfit").ClickAsync();
            await page.AddStyleTagAsync(new() { Content = "html{font-size:200% !important}" });
            await page.Locator(".editor-combination-bar").ScrollIntoViewIfNeededAsync();
            var layout = await page.EvaluateAsync<bool>("""
                () => {
                    const dialog=document.querySelector('#garment-dialog'); const head=dialog.querySelector('.garment-modal-head');
                    const bar=dialog.querySelector('.editor-combination-bar'); const a=head.getBoundingClientRect(),b=bar.getBoundingClientRect();
                    const tabs=[...dialog.querySelectorAll('[role=tab]')];
                    return dialog.scrollWidth<=dialog.clientWidth && document.documentElement.scrollWidth<=innerWidth &&
                        (getComputedStyle(head).position!=='sticky' || a.bottom<=b.top || b.bottom<=a.top) &&
                        tabs.every(t=>t.getBoundingClientRect().height>=44);
                }
                """);
            await Capture(page,$"garment-details-{width}-{height}");
            var diagnostic = layout ? "" : await page.EvaluateAsync<string>("""
                () => JSON.stringify({viewport:innerWidth,documentWidth:document.documentElement.scrollWidth,
                    layout:[...document.querySelectorAll('.app-header,.page-heading,#garment-dialog,.garment-modal-head,.editor-combination-bar,[role=tab]')]
                        .map(e=>({cls:e.className,box:e.getBoundingClientRect().toJSON(),position:getComputedStyle(e).position,
                            scrollWidth:e.scrollWidth,clientWidth:e.clientWidth,scrollTop:e.scrollTop}))})
                """);
            Assert.True(layout, diagnostic);
        });
    }
}
