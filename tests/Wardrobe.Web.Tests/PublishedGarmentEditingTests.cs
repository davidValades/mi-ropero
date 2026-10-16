using System.Text.Json;
using Microsoft.Playwright;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task InformationPhotoShrinksRestoresAndSurvivesTabSwitch()
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            await page.SetViewportSizeAsync(390, 844);
            await EnsureGarmentCardsAsync(page);
            await page.Locator("#garment-W002").ClickAsync();
            var photo = page.Locator(".garment-information [data-edit-photo]");
            await Assertions.Expect(photo).ToBeVisibleAsync();
            await page.WaitForFunctionAsync("document.querySelector('.garment-information [data-edit-photo]')?.style.getPropertyValue('--edit-photo-width')");
            var image = photo.Locator(".edit-photo-image");
            Assert.True((await image.BoundingBoxAsync())!.Width >= 150);
            await page.Locator("#garment-dialog").EvaluateAsync("e => e.scrollTop = 450");
            await page.WaitForFunctionAsync("Number(document.querySelector('.garment-information [data-edit-photo]').style.getPropertyValue('--edit-photo-progress')) === 1");
            await page.WaitForFunctionAsync("document.querySelector('.garment-information .edit-photo-image').getBoundingClientRect().width <= 49");
            Assert.InRange((await image.BoundingBoxAsync())!.Width, 47, 49);
            Assert.Equal("1", await photo.Locator(".edit-photo-context").EvaluateAsync<string>("e => getComputedStyle(e, '::before').opacity"));
            await page.Locator("#garment-dialog").EvaluateAsync("e => e.scrollTop = 0");
            await page.WaitForFunctionAsync("Number(document.querySelector('.garment-information [data-edit-photo]').style.getPropertyValue('--edit-photo-progress')) === 0");
            Assert.True((await image.BoundingBoxAsync())!.Width >= 150);
            await page.Locator("#garment-tab-outfit").ClickAsync();
            await Assertions.Expect(photo).Not.ToBeVisibleAsync();
            await Assertions.Expect(page.GetByLabel("Nombre del outfit")).ToBeVisibleAsync();
            await page.Locator("#garment-tab-information").ClickAsync();
            await Assertions.Expect(photo).ToBeVisibleAsync();
            await page.Locator("#garment-dialog").EvaluateAsync("e => e.scrollTop = 450");
            await page.WaitForFunctionAsync("document.querySelector('.garment-information .edit-photo-image').getBoundingClientRect().width <= 49");
            Assert.Equal("1", await photo.Locator(".edit-photo-context").EvaluateAsync<string>("e => getComputedStyle(e, '::before').opacity"));
            await CaptureToday(page, "information-photo-compact");
        });
    }

    [Fact]
    public async Task EditPhotoShrinksWithScrollAndReturnsWithoutLosingDraft()
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            await page.SetViewportSizeAsync(390, 844);
            await EnsureGarmentCardsAsync(page);
            await page.Locator("#garment-W002").ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Completar datos", Exact = true }).ClickAsync();
            await page.WaitForFunctionAsync("document.querySelector('[data-edit-photo]')?.style.getPropertyValue('--edit-photo-width')");
            var image = page.Locator(".edit-photo-image");
            var large = await image.BoundingBoxAsync();
            Assert.NotNull(large); Assert.True(large.Width >= 150);
            await CaptureToday(page, "edit-photo-large");
            await page.GetByLabel("Talla", new() { Exact = true }).FillAsync("XL");
            await page.Locator("#garment-dialog").EvaluateAsync("e => e.scrollTop = 500");
            await page.WaitForFunctionAsync("Number(document.querySelector('[data-edit-photo]').style.getPropertyValue('--edit-photo-progress')) === 1");
            var small = await image.BoundingBoxAsync();
            Assert.NotNull(small); Assert.InRange(small.Width, 47, 49);
            var heading = await page.Locator(".garment-modal-head").BoundingBoxAsync();
            Assert.NotNull(heading); Assert.True(small.Y >= heading.Y + heading.Height - 2);
            Assert.Equal("1", await page.Locator(".edit-photo-context").EvaluateAsync<string>("e => getComputedStyle(e, '::before').opacity"));
            Assert.Equal("rgb(255, 253, 249)", await page.Locator(".edit-photo-context").EvaluateAsync<string>("e => getComputedStyle(e, '::before').backgroundColor"));
            await CaptureToday(page, "edit-photo-compact");
            await Assertions.Expect(page.GetByLabel("Talla", new() { Exact = true })).ToHaveValueAsync("XL");
            await page.Locator("#garment-dialog").EvaluateAsync("e => e.scrollTop = 0");
            await page.WaitForFunctionAsync("Number(document.querySelector('[data-edit-photo]').style.getPropertyValue('--edit-photo-progress')) === 0");
            var restored = await image.BoundingBoxAsync();
            Assert.NotNull(restored); Assert.InRange(Math.Abs(restored.Width - large.Width), 0, 1);
            await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
            await page.WaitForFunctionAsync("Number(document.querySelector('[data-edit-photo]').style.getPropertyValue('--edit-photo-progress')) === 1");
            await page.WaitForFunctionAsync("document.querySelector('.edit-photo-image').getBoundingClientRect().width <= 49");
            Assert.InRange((await image.BoundingBoxAsync())!.Width, 47, 49);
            await page.SetViewportSizeAsync(390, 430);
            await page.Locator("#garment-dialog").EvaluateAsync("e => e.scrollTop = 0");
            await Assertions.Expect(page.Locator("[data-edit-photo]")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("edit-photo-static"));
            Assert.Equal("relative", await page.Locator(".edit-photo-context").EvaluateAsync<string>("e => getComputedStyle(e).position"));
            // Resizing can scroll the focused size field asynchronously. Read both
            // rectangles in one layout snapshot instead of comparing different frames.
            var contained = await page.WaitForFunctionAsync("""
                () => {
                    const context = document.querySelector('.edit-photo-context');
                    const image = document.querySelector('.edit-photo-image');
                    if (!context || !image || getComputedStyle(context).visibility !== 'visible'
                        || getComputedStyle(image).visibility !== 'visible') return false;
                    const box = context.getBoundingClientRect();
                    const photo = image.getBoundingClientRect();
                    return box.width > 0 && box.height > 0 && photo.width > 0 && photo.height > 0
                        && photo.top >= box.top && photo.bottom <= box.bottom + 1;
                }
                """, null, new() { Timeout = 5000 });
            Assert.True(await contained.JsonValueAsync<bool>());
        });
    }

    [Fact]
    public async Task OutfitRejectionHasVisibleExplicitResolution()
    {
        await WithStylePage(new(), async (page,context,host)=>
        {
            await page.EvaluateAsync("""
                async deviceId=>{
                    const m=await import('/js/wardrobe-indexeddb.js'); const e=JSON.parse(await m.read());
                    const outfit={id:'LOOK',name:'Remoto',itemIds:['W001','W002','W003'],isDeleted:false,version:2};
                    const operationId='aaaaaaaa-1111-1111-1111-111111111111';
                    e.state.outfits.LOOK=outfit;
                    e.state.changeReviews=[{operationId,detail:'conflict_lost',basePayloadJson:null,remoteAbsenceConfirmed:false,remoteVersion:2,remotePayloadJson:JSON.stringify(outfit),
                        attempted:{operationId,deviceId,entityKind:2,entityId:'LOOK',kind:0,baseVersion:1,clientChangedAtUtc:'2026-10-05T10:00:00+00:00',payloadJson:JSON.stringify({...outfit,name:'Mi intento'})}}];
                    await m.saveSnapshot(JSON.stringify(e.state),JSON.stringify(e.outbox));
                }
                """,host.DeviceId.ToString("D"));
            await page.GotoAsync(host.Url+"/ajustes");
            await page.GetByText("Conjunto · LOOK",new(){Exact=true}).ClickAsync();
            await Assertions.Expect(page.Locator(".other-change-reviews")).ToContainTextAsync("Mi intento");
            await page.GetByRole(AriaRole.Button,new(){Name="Descartar intento rechazado",Exact=true}).ClickAsync();
            await page.GetByRole(AriaRole.Button,new(){Name="Sí, descartar mi intento",Exact=true}).ClickAsync();
            await Assertions.Expect(page.Locator(".other-change-reviews")).ToHaveCountAsync(0);
            var valid=await page.EvaluateAsync<bool>("async()=>{const s=JSON.parse(await(await import('/js/wardrobe-indexeddb.js')).read()).state;return s.changeReviews.length===0&&s.outfits.LOOK.name==='Remoto';}");
            Assert.True(valid);
        });
    }
    [Fact]
    public async Task EditWithinModalPersistsAndSurvivesOfflineReload()
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            await EnsureGarmentCardsAsync(page); await page.Locator("#garment-W002").ClickAsync();
            var before = await page.EvaluateAsync<string>("async () => { const m=await import('/js/wardrobe-indexeddb.js'); return JSON.stringify(JSON.parse(await m.read()).state.garments.W002.photos); }");
            await page.GetByRole(AriaRole.Button, new() { Name = "Completar datos", Exact = true }).ClickAsync();
            await page.GetByLabel("Talla", new() { Exact = true }).FillAsync("XL");
            await page.GetByLabel("Precio (€)", new() { Exact = true }).FillAsync("29,95");
            await page.GetByRole(AriaRole.Button, new() { Name = "Principal: Azul cielo", Exact = true }).ClickAsync();
            await page.Locator(".garment-colors details summary").ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Secundario: Blanco", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar información", Exact = true }).ClickAsync();
            await Assertions.Expect(page.Locator(".garment-information")).ToContainTextAsync("XL");
            await Assertions.Expect(page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(1);
            await page.ReloadAsync();
            var raw = await page.EvaluateAsync<string>("async () => { const m=await import('/js/wardrobe-indexeddb.js'); return await m.read(); }");
            using var json = JsonDocument.Parse(raw);
            var garment = json.RootElement.GetProperty("state").GetProperty("garments").GetProperty("W002");
            Assert.Equal("XL", garment.GetProperty("size").GetString());
            Assert.Equal("Azul cielo, Blanco", garment.GetProperty("colors").GetString());
            Assert.Equal("Blanco", garment.GetProperty("secondaryColors").GetString());
            Assert.Equal(before, garment.GetProperty("photos").GetRawText());
            Assert.Contains(json.RootElement.GetProperty("outbox").EnumerateArray(), o => o.GetProperty("entityId").GetString() == "W002");
        });
    }

    [Fact]
    public async Task CancelAndDiscardDoNotApplyMetadata()
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            await EnsureGarmentCardsAsync(page); await page.Locator("#garment-W002").ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Completar datos", Exact = true }).ClickAsync();
            await page.GetByLabel("Talla", new() { Exact = true }).FillAsync("XXXL");
            await page.GetByRole(AriaRole.Button, new() { Name = "Cancelar", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Seguir editando", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByLabel("Talla", new() { Exact = true })).ToHaveValueAsync("XXXL");
            await page.GetByRole(AriaRole.Button, new() { Name = "Cancelar", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Descartar cambios", Exact = true }).ClickAsync();
            await Assertions.Expect(page.Locator(".garment-information")).Not.ToContainTextAsync("XXXL");
        });
    }

    [Fact]
    public async Task StorageErrorPreservesDirtyForm()
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            await EnsureGarmentCardsAsync(page); await page.Locator("#garment-W002").ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Completar datos", Exact = true }).ClickAsync();
            await page.GetByLabel("Talla", new() { Exact = true }).FillAsync("XL");
            await page.EvaluateAsync("""
                () => {
                    const original=IDBObjectStore.prototype.put;
                    IDBObjectStore.prototype.put=function(value,...args) {
                        if(this.name==='state' && value.id==='snapshot') throw new DOMException('Storage unavailable','QuotaExceededError');
                        return original.call(this,value,...args);
                    };
                }
                """);
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar información", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByLabel("Talla", new() { Exact = true })).ToHaveValueAsync("XL");
            await Assertions.Expect(page.GetByRole(AriaRole.Status).GetByText("No se guardó el cambio.", new() { Exact = false })).ToBeVisibleAsync();
            var size = await page.EvaluateAsync<string>("async () => JSON.parse(await (await import('/js/wardrobe-indexeddb.js')).read()).state.garments.W002.size");
            Assert.Equal("L",size);
        });
    }

    [Fact]
    public async Task EditingMetadataRequiresResolvingOutfitDraft()
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            await EnsureGarmentCardsAsync(page); await page.Locator("#garment-W002").ClickAsync(); await page.Locator("#garment-tab-outfit").ClickAsync();
            await page.GetByLabel("Nombre del outfit").FillAsync("No perder mi conjunto");
            await page.Locator("#garment-tab-information").ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Completar datos", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Seguir editando", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByLabel("Nombre del outfit")).ToHaveValueAsync("No perder mi conjunto");
            await page.Locator("#garment-tab-information").ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Completar datos", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Descartar cambios", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByLabel("Talla", new() { Exact = true })).ToBeVisibleAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Cancelar", Exact = true }).ClickAsync();
            await page.Locator("#garment-tab-outfit").ClickAsync();
            await Assertions.Expect(page.GetByLabel("Nombre del outfit")).Not.ToHaveValueAsync("No perder mi conjunto");
        });
    }

    [Fact]
    public async Task RejectedEditCanBeReviewedAfterReload()
    {
        await WithStylePage(new(), async (page, context, host) =>
        {
            await page.EvaluateAsync("""
                async deviceId => {
                    const m=await import('/js/wardrobe-indexeddb.js'); const e=JSON.parse(await m.read());
                    const source=e.state.garments.W002;
                    const attempted={...source,size:'XL'}; const remote={...source,size:'M',version:2};
                    const operationId='dddddddd-dddd-dddd-dddd-dddddddddddd';
                    e.state.garments.W002=remote;
                    e.state.changeReviews=[{operationId,detail:'conflict_lost',basePayloadJson:JSON.stringify(source),remotePayloadJson:JSON.stringify(remote),remoteVersion:2,remoteAbsenceConfirmed:false,
                        attempted:{operationId,deviceId,entityKind:0,entityId:'W002',kind:0,baseVersion:1,clientChangedAtUtc:'2026-10-05T10:00:00+00:00',payloadJson:JSON.stringify(attempted)}}];
                    await m.saveSnapshot(JSON.stringify(e.state),JSON.stringify(e.outbox));
                }
                """, host.DeviceId.ToString("D"));
            await page.ReloadAsync(); await EnsureGarmentCardsAsync(page); await page.Locator("#garment-W002").ClickAsync();
            await page.GetByRole(AriaRole.Button,new() {Name="Revisar información pendiente",Exact=true}).ClickAsync();
            await Assertions.Expect(page.Locator(".garment-change-review")).ToContainTextAsync("XL");
            await Assertions.Expect(page.Locator(".garment-change-review")).ToContainTextAsync("M");
            await page.GetByRole(AriaRole.Button,new() {Name="Descartar mi intento",Exact=true}).ClickAsync();
            await Assertions.Expect(page.Locator(".garment-change-review")).ToHaveCountAsync(0);
            var count=await page.EvaluateAsync<int>("async()=>JSON.parse(await(await import('/js/wardrobe-indexeddb.js')).read()).state.changeReviews.length");
            Assert.Equal(0,count);
        });
    }
}
