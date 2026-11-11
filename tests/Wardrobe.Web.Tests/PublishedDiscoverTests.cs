using Microsoft.Playwright;
using System.Text.Json;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DiscoverVoteButtonsFlyOutInChosenDirectionBeforeAdvancing(bool liked)
    {
        await WithHoyPage(async (page, context, host, _) => {
            await page.GotoAsync(host.Url + "/descubrir");
            var card = page.Locator("[data-discover-card]");
            await Assertions.Expect(card).ToBeVisibleAsync();
            await WatchDiscoverMotion(page);
            await page.GetByRole(AriaRole.Button, new() { Name=liked ? "Me gusta" : "No me gusta", Exact=true }).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name="Deshacer última valoración", Exact=true })).ToBeEnabledAsync();
            var samples = await page.EvaluateAsync<double[][]>("window.discoverMotion.samples");
            var sign = liked ? 1 : -1;
            Assert.True(samples.Count(s => s[0] * sign > 12) >= 3, "The card must visibly travel through several frames in the chosen direction.");
            Assert.True(samples.Any(s => s[0] * sign > 390), "The card must leave the viewport before it is replaced.");
            Assert.True(samples.Any(s => s[1] * sign > .08), "The outgoing card must tilt in the chosen direction.");
            using var saved = JsonDocument.Parse(await ReadHoyCatalog(page));
            var operation = Assert.Single(saved.RootElement.GetProperty("outbox").EnumerateArray());
            using var payload = JsonDocument.Parse(operation.GetProperty("payloadJson").GetString()!);
            Assert.Equal(liked ? 1 : 2, payload.RootElement.GetProperty("value").GetInt32());
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
        }, touch:true);
    }

    [Fact]
    public async Task DiscoverHeldTouchShowsGradualFeedbackAndSpringsBackWithoutVoting()
    {
        await WithHoyPage(async (page, context, host, _) => {
            await page.GotoAsync(host.Url + "/descubrir");
            var card = page.Locator("[data-discover-card]");
            await Assertions.Expect(card).ToBeVisibleAsync();
            await page.WaitForFunctionAsync("()=>document.querySelector('[data-discover-card]').getAnimations().every(a=>a.playState==='finished')");
            var box = (await card.BoundingBoxAsync())!;
            var touch = await context.NewCDPSessionAsync(page);
            var x = box.X + 100; var y = box.Y + 90;
            await Touch(touch, "touchStart", x, y);
            await Touch(touch, "touchMove", x + 32, y + 2);
            await page.WaitForFunctionAsync("()=>Math.abs(new DOMMatrix(getComputedStyle(document.querySelector('[data-discover-card]')).transform).m41-32)<1");
            var early = await card.Locator(".discover-like").EvaluateAsync<double>("e=>Number(getComputedStyle(e).opacity)");
            await Touch(touch, "touchMove", x + 65, y + 4);
            await page.WaitForFunctionAsync("()=>Math.abs(new DOMMatrix(getComputedStyle(document.querySelector('[data-discover-card]')).transform).m41-65)<1");
            var later = await card.Locator(".discover-like").EvaluateAsync<double>("e=>Number(getComputedStyle(e).opacity)");
            Assert.InRange(early, .1, .7);
            Assert.True(later > early + .15, $"Vote feedback must grow with the drag distance: early={early}, later={later}.");
            Assert.InRange(await card.EvaluateAsync<double>("e=>new DOMMatrix(getComputedStyle(e).transform).m41"), 62, 68);
            await Touch(touch, "touchEnd");
            await page.WaitForFunctionAsync("()=>Math.abs(new DOMMatrix(getComputedStyle(document.querySelector('[data-discover-card]')).transform).m41)<.5");
            await touch.DetachAsync();
            using var saved = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Empty(saved.RootElement.GetProperty("outbox").EnumerateArray());
            Assert.Equal("0", await card.Locator(".discover-like").EvaluateAsync<string>("e=>getComputedStyle(e).opacity"));
        }, touch:true);
    }

    [Fact]
    public async Task DiscoverReducedMotionVotesByKeyboardWithoutFlyingTheCard()
    {
        await WithHoyPage(async (page, context, host, _) => {
            await page.EmulateMediaAsync(new() { ReducedMotion=ReducedMotion.Reduce });
            await page.GotoAsync(host.Url + "/descubrir");
            var card = page.Locator("[data-discover-card]");
            await Assertions.Expect(card).ToBeVisibleAsync();
            await WatchDiscoverMotion(page);
            await card.FocusAsync();
            await page.Keyboard.PressAsync("ArrowLeft");
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name="Deshacer última valoración", Exact=true })).ToBeEnabledAsync();
            var samples = await page.EvaluateAsync<double[][]>("window.discoverMotion.samples");
            Assert.All(samples, s => { Assert.InRange(Math.Abs(s[0]), 0, 1); Assert.InRange(Math.Abs(s[1]), 0, .001); });
            using var saved = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Single(saved.RootElement.GetProperty("outbox").EnumerateArray());
        }, touch:true);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DiscoverTouchSwipeFliesFromTheFingerAndSavesOnce(bool liked)
    {
        await WithHoyPage(async (page, context, host, _) => {
            await page.GotoAsync(host.Url + "/descubrir");
            var card = page.Locator("[data-discover-card]");
            await Assertions.Expect(card).ToBeVisibleAsync();
            await Assertions.Expect(card).ToHaveAttributeAsync("data-arrived", "true");
            await WatchDiscoverMotion(page);
            var box = (await card.BoundingBoxAsync())!;
            var touch = await context.NewCDPSessionAsync(page);
            var x = box.X + (liked ? 80 : box.Width - 80); var y = box.Y + 90;
            var distance = liked ? 125 : -125;
            await Touch(touch, "touchStart", x, y);
            await Touch(touch, "touchMove", x + distance / 2, y + 2);
            await Touch(touch, "touchMove", x + distance, y + 4);
            await page.WaitForFunctionAsync("dx=>Math.abs(new DOMMatrix(getComputedStyle(document.querySelector('[data-discover-card]')).transform).m41-dx)<1", distance);
            using var before = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Empty(before.RootElement.GetProperty("outbox").EnumerateArray());
            await Touch(touch, "touchEnd");
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name="Deshacer última valoración", Exact=true })).ToBeEnabledAsync();
            var samples = await page.EvaluateAsync<double[][]>("window.discoverMotion.samples");
            Assert.Contains(samples, s => s[0] * (liked ? 1 : -1) > 390);
            Assert.All(samples, s => Assert.InRange(s[2], 0, 390));
            using var saved = JsonDocument.Parse(await ReadHoyCatalog(page));
            var operation = Assert.Single(saved.RootElement.GetProperty("outbox").EnumerateArray());
            using var payload = JsonDocument.Parse(operation.GetProperty("payloadJson").GetString()!);
            Assert.Equal(liked ? 1 : 2, payload.RootElement.GetProperty("value").GetInt32());
            await touch.DetachAsync();
        }, touch:true);
    }

    [Fact]
    public async Task DiscoverFailedWriteRestoresTheCardAndAllowsRetry()
    {
        await WithHoyPage(async (page, context, host, _) => {
            await page.GotoAsync(host.Url + "/descubrir");
            var card = page.Locator("[data-discover-card]");
            await Assertions.Expect(card).ToBeVisibleAsync();
            var key = await card.GetAttributeAsync("data-discover-card");
            await page.EvaluateAsync("""()=>{const put=IDBObjectStore.prototype.put;window.rejectDiscoverWrites=true;IDBObjectStore.prototype.put=function(...args){if(window.rejectDiscoverWrites)throw new DOMException('Test storage failure','QuotaExceededError');return put.apply(this,args);};}""");
            await page.GetByRole(AriaRole.Button, new() { Name="Me gusta", Exact=true }).ClickAsync();
            await Assertions.Expect(page.GetByText("No se guardó la valoración. Vuelve a intentarlo.", new() { Exact=true })).ToBeVisibleAsync();
            await Assertions.Expect(card).ToHaveAttributeAsync("data-discover-card", key!);
            await page.WaitForFunctionAsync("()=>{const c=document.querySelector('[data-discover-card]');return new DOMMatrix(getComputedStyle(c).transform).m41===0&&getComputedStyle(c).opacity==='1';}");
            using var failed = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Empty(failed.RootElement.GetProperty("outbox").EnumerateArray());
            await page.EvaluateAsync("window.rejectDiscoverWrites=false");
            await page.GetByRole(AriaRole.Button, new() { Name="Me gusta", Exact=true }).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name="Deshacer última valoración", Exact=true })).ToBeEnabledAsync();
            using var saved = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Single(saved.RootElement.GetProperty("outbox").EnumerateArray());
        }, touch:true);
    }

    [Fact]
    public async Task DiscoverLateContentDoesNotRestartArrivalDuringExit()
    {
        await WithHoyPage(async (page, context, host, _) => {
            await page.GotoAsync(host.Url + "/descubrir");
            await Assertions.Expect(page.Locator("[data-discover-card]")).ToBeVisibleAsync();
            await WatchDiscoverMotion(page);
            await page.EvaluateAsync("""async()=>{const module=await import('/Pages/Descubrir.razor.js');const card=document.querySelector('[data-discover-card]');delete card.dataset.arrived;module.initialize(document.querySelector('.discover-page'),{invokeMethodAsync:async()=>{}});const exit=module.dismiss(card.dataset.discoverCard,true);card.appendChild(document.createElement('span'));await exit;window.discoverMotion.stopped=true;module.restore(card.dataset.discoverCard);}""");
            var samples = await page.EvaluateAsync<double[][]>("window.discoverMotion.samples");
            Assert.Contains(samples, s => s[0] > 390);
            for (var i=1; i<samples.Length; i++)
                Assert.True(samples[i][0] >= samples[i-1][0] - 1, "Late content must not pull an outgoing card back to the center.");
            using var saved = JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Empty(saved.RootElement.GetProperty("outbox").EnumerateArray());
        }, touch:true);
    }

    private static Task WatchDiscoverMotion(IPage page) => page.EvaluateAsync("""()=>{const card=document.querySelector('[data-discover-card]');const record=window.discoverMotion={samples:[]};const frame=()=>{if(record.stopped||!card.isConnected)return;const m=new DOMMatrix(getComputedStyle(card).transform);record.samples.push([m.m41,Math.atan2(m.b,m.a),document.documentElement.scrollWidth,m.m42]);requestAnimationFrame(frame);};requestAnimationFrame(frame);}""");

    [Fact]
    public async Task DiscoverHorizontalSwipeHandlesLegacyPreferencesAndIdentityInvalidation()
    {
        await WithHoyPage(async (page, context, host, _) => {
            var photosReady=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await context.RouteAsync("**/api/media/**", async route => { await photosReady.Task; await route.FulfillAsync(new() { ContentType="image/svg+xml", Body="<svg xmlns='http://www.w3.org/2000/svg' width='160' height='200'><rect width='160' height='200' fill='#eee9df'/><path d='M45 40h70v120H45z' fill='#819181'/></svg>" }); });
            await page.EvaluateAsync("""async()=>{const m=await import('/js/wardrobe-indexeddb.js');const e=JSON.parse(await m.read());const ids=['W001'];const k=Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256',new Uint8Array([4,0,0,0,87,48,48,49])))).map(b=>b.toString(16).padStart(2,'0')).join('');const p={key:k,itemIds:ids,value:1,isDeleted:false,version:1};e.state.outfitPreferences={[k]:p};e.state.canonicalOutfitPreferences={[k]:p};e.state.outfitPreferencesInitialized=true;await m.saveSnapshot(JSON.stringify(e.state),JSON.stringify(e.outbox));}""");
            var started = System.Diagnostics.Stopwatch.StartNew();
            await page.GotoAsync(host.Url + "/descubrir");
            var card=page.Locator("[data-discover-card]");
            await Assertions.Expect(card).ToBeVisibleAsync();
            await Assertions.Expect(card.Locator(".discover-photo-batch")).ToHaveAttributeAsync("aria-busy","true");
            await Assertions.Expect(page.Locator("[data-outfit-feedback]")).ToHaveCountAsync(0);
            await page.WaitForFunctionAsync("()=>document.querySelector('[data-discover-card]').getAnimations().every(a=>a.playState==='finished')");
            var initial = await card.BoundingBoxAsync();
            photosReady.TrySetResult();
            await Assertions.Expect(card.Locator(".discover-photo-batch")).ToHaveAttributeAsync("aria-busy","false");
            var settled = await card.BoundingBoxAsync();
            Assert.InRange(Math.Abs(initial!.Height - settled!.Height),0,2);
            await Assertions.Expect(card.Locator("img")).ToHaveCountAsync(3);
            await Assertions.Expect(page.GetByRole(AriaRole.Button,new(){Name="Me gusta",Exact=true})).ToBeEnabledAsync();
            var box=await card.BoundingBoxAsync(); var x=box!.X+box.Width*.4f; var y=box.Y+80;
            await page.Mouse.MoveAsync(x,y); await page.Mouse.DownAsync(); await page.Mouse.MoveAsync(x+125,y+3,new(){Steps=8}); await page.Mouse.UpAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button,new(){Name="Deshacer última valoración",Exact=true})).ToBeEnabledAsync();
            using var saved=JsonDocument.Parse(await ReadHoyCatalog(page)); Assert.Single(saved.RootElement.GetProperty("outbox").EnumerateArray());
            System.IO.Directory.CreateDirectory(System.IO.Path.Combine(RepositoryRoot(),"artifacts","discover"));
            await Assertions.Expect(page.Locator("[data-discover-card] .discover-photo-batch")).ToHaveAttributeAsync("aria-busy","false");
            await page.ScreenshotAsync(new(){Path=System.IO.Path.Combine(RepositoryRoot(),"artifacts","discover","mobile-loaded.png"),FullPage=true});
            await System.IO.File.WriteAllTextAsync(System.IO.Path.Combine(RepositoryRoot(),"artifacts","discover","measurements.json"),JsonSerializer.Serialize(new{loadedMilliseconds=started.ElapsedMilliseconds,initialHeight=initial.Height,settledHeight=settled.Height,viewport="390x844",photos="synthetic fixture"}));
            var other=await context.NewPageAsync(); await other.GotoAsync(host.Url+"/icon.svg");
            await other.EvaluateAsync("async()=> (await import('/js/wardrobe-indexeddb.js')).clearForSignOut()");
            await Assertions.Expect(page.Locator("[data-discover-card]")).ToHaveCountAsync(0);
            await Assertions.Expect(page.GetByText("Inicia sesión para descubrir conjuntos con tu ropa.",new(){Exact=true})).ToBeVisibleAsync();
        },touch:true);
    }
    [Fact]
    public async Task DiscoverReviewCanWithdrawAPreviousRatingAndUndoTheWithdrawal()
    {
        await WithHoyPage(async(page,context,host,_)=>{
            var catalog=WebFixtures.EditingWardrobe() with {DeviceId=host.DeviceId};
            var ids=new[]{"W001","W002","W003"};var key=Wardrobe.Domain.OutfitPreferenceKey.Create(ids);
            var vote=new Wardrobe.Contracts.OutfitPreferenceSnapshot(key,ids,Wardrobe.Domain.OutfitPreferenceValue.Like,false,1);
            catalog=catalog with {OutfitPreferencesInitialized=true,OutfitPreferences=new Dictionary<string,Wardrobe.Contracts.OutfitPreferenceSnapshot>{{key,vote}},CanonicalOutfitPreferences=new Dictionary<string,Wardrobe.Contracts.OutfitPreferenceSnapshot>{{key,vote}}};
            await page.EvaluateAsync("async s=> (await import('/js/wardrobe-indexeddb.js')).saveSnapshot(s,'[]')",JsonSerializer.Serialize(catalog,JsonSerializerOptions.Web));
            await page.GotoAsync(host.Url+"/descubrir");
            await page.GetByRole(AriaRole.Button,new(){Name="Revisar valoraciones",Exact=true}).ClickAsync();
            await page.GetByRole(AriaRole.Button,new(){Name="Retirar valoración",Exact=true}).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button,new(){Name="Deshacer última valoración",Exact=true})).ToBeEnabledAsync();
            using var removed=JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.True(removed.RootElement.GetProperty("state").GetProperty("outfitPreferences").GetProperty(key).GetProperty("isDeleted").GetBoolean());
            await page.GetByRole(AriaRole.Button,new(){Name="Deshacer última valoración",Exact=true}).ClickAsync();
            await Assertions.Expect(page.GetByText("Valoración anterior recuperada.",new(){Exact=true})).ToBeVisibleAsync();
            using var restored=JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.False(restored.RootElement.GetProperty("state").GetProperty("outfitPreferences").GetProperty(key).GetProperty("isDeleted").GetBoolean());
            Assert.Equal(2,restored.RootElement.GetProperty("outbox").GetArrayLength());
        },touch:true);
    }
    [Fact]
    public async Task DiscoverUndoRestoresTheVoteWithoutRestoringANowIncompatibleOutfit()
    {
        await WithHoyPage(async (page, context, host, _) =>
        {
            string[] ids = ["W001", "W002", "W003", "W007"];
            var catalog = WebFixtures.EditingWardrobe(ids) with { DeviceId = host.DeviceId };
            var garments = catalog.Garments.ToDictionary();
            garments["W007"] = garments["W007"] with { Category = "Jersey", Model = "Cuello redondo" };
            var key = Wardrobe.Domain.OutfitPreferenceKey.Create(ids);
            var vote = new Wardrobe.Contracts.OutfitPreferenceSnapshot(key, ids, Wardrobe.Domain.OutfitPreferenceValue.Like, false, 1);
            var preferences = new Dictionary<string, Wardrobe.Contracts.OutfitPreferenceSnapshot> { [key] = vote };
            catalog = catalog with { Garments = garments, OutfitPreferencesInitialized = true,
                OutfitPreferences = preferences, CanonicalOutfitPreferences = preferences };
            await page.EvaluateAsync("async s=> (await import('/js/wardrobe-indexeddb.js')).saveSnapshot(s,'[]')",
                JsonSerializer.Serialize(catalog, JsonSerializerOptions.Web));
            await page.GotoAsync(host.Url + "/descubrir");
            await page.GetByRole(AriaRole.Button, new() { Name = "Revisar valoraciones", Exact = true }).ClickAsync();
            var card = page.Locator("[data-discover-card]");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-discover-card", key);
            await context.SetOfflineAsync(true);
            await page.GetByRole(AriaRole.Button, new() { Name = "Retirar valoración", Exact = true }).ClickAsync();
            await Assertions.Expect(card).ToHaveCountAsync(0);
            await page.EvaluateAsync("""
                async () => {
                    const store = await import('/js/wardrobe-indexeddb.js');
                    const current = JSON.parse(await store.read());
                    current.state.garments.W007.model = 'Cuello alto';
                    await store.saveSnapshot(JSON.stringify(current.state), JSON.stringify(current.outbox));
                }
                """);

            await page.GetByRole(AriaRole.Button, new() { Name = "Deshacer última valoración", Exact = true }).ClickAsync();

            await Assertions.Expect(page.GetByText("Valoración anterior recuperada.", new() { Exact = true })).ToBeVisibleAsync();
            await Assertions.Expect(card).ToHaveCountAsync(0);
            using var restored = JsonDocument.Parse(await ReadHoyCatalog(page));
            var state = restored.RootElement.GetProperty("state");
            Assert.False(state.GetProperty("outfitPreferences").GetProperty(key).GetProperty("isDeleted").GetBoolean());
            Assert.Equal("Cuello alto", state.GetProperty("garments").GetProperty("W007").GetProperty("model").GetString());
        }, touch: true);
    }

    [Fact]
    public async Task DiscoverVotesOfflineWithoutSavingOrWearingAndUndoIsConditional()
    {
        await WithHoyPage(async (page, context, host, _) => {
            await page.GotoAsync(host.Url + "/descubrir");
            await Assertions.Expect(page.Locator("[data-discover-card]")).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name="Me gusta", Exact=true })).ToBeEnabledAsync();
            await context.SetOfflineAsync(true);
            await page.GetByRole(AriaRole.Button, new() { Name="Me gusta", Exact=true }).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name="Deshacer última valoración", Exact=true })).ToBeEnabledAsync();
            using var voted = JsonDocument.Parse(await ReadHoyCatalog(page));
            var operations = voted.RootElement.GetProperty("outbox").EnumerateArray().ToArray();
            Assert.Single(operations); Assert.Equal(6, operations[0].GetProperty("entityKind").GetInt32());
            Assert.Empty(voted.RootElement.GetProperty("state").GetProperty("wearHistory").EnumerateArray());
            Assert.Single(voted.RootElement.GetProperty("state").GetProperty("outfits").EnumerateObject());
            await page.GetByRole(AriaRole.Button, new() { Name="Deshacer última valoración", Exact=true }).ClickAsync();
            await Assertions.Expect(page.GetByText("Valoración anterior recuperada.", new() { Exact=true })).ToBeVisibleAsync();
            using var undone = JsonDocument.Parse(await ReadHoyCatalog(page));
            var ops = undone.RootElement.GetProperty("outbox").EnumerateArray().OrderBy(o => o.GetProperty("clientChangedAtUtc").GetDateTimeOffset()).ToArray();
            Assert.Equal(2, ops.Length);
            using var payload = JsonDocument.Parse(ops[1].GetProperty("payloadJson").GetString()!);
            Assert.Equal(ops[0].GetProperty("operationId").GetString(), payload.RootElement.GetProperty("previousPreferenceOperationId").GetString());
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
        }, touch:true);
    }

    [Fact]
    public async Task DiscoverVerticalAndCancelledGesturesDoNotVoteAndSkipHasNoWrite()
    {
        await WithHoyPage(async (page, context, host, _) => {
            await page.GotoAsync(host.Url + "/descubrir");
            var card = page.Locator("[data-discover-card]");
            await Assertions.Expect(card).ToBeVisibleAsync();
            await page.EvaluateAsync("""() => { const c=document.querySelector('[data-discover-card]');for(const [type,x,y] of [['pointerdown',140,300],['pointermove',145,460],['pointerup',145,460]])c.dispatchEvent(new PointerEvent(type,{pointerId:81,clientX:x,clientY:y,bubbles:true,button:0})); }""");
            await page.EvaluateAsync("""() => { const c=document.querySelector('[data-discover-card]');for(const [type,x,y] of [['pointerdown',140,300],['pointermove',260,300],['pointercancel',260,300]])c.dispatchEvent(new PointerEvent(type,{pointerId:82,clientX:x,clientY:y,bubbles:true,button:0})); }""");
            using var before = JsonDocument.Parse(await ReadHoyCatalog(page)); Assert.Empty(before.RootElement.GetProperty("outbox").EnumerateArray());
            await page.GetByRole(AriaRole.Button,new(){Name="Saltar este conjunto",Exact=true}).ClickAsync();
            using var skipped = JsonDocument.Parse(await ReadHoyCatalog(page)); Assert.Empty(skipped.RootElement.GetProperty("outbox").EnumerateArray());
            System.IO.Directory.CreateDirectory(System.IO.Path.Combine(RepositoryRoot(),"artifacts","discover"));
            await page.ScreenshotAsync(new(){Path=System.IO.Path.Combine(RepositoryRoot(),"artifacts","discover","mobile.png"),FullPage=true});
        }, touch:true);
    }
}
