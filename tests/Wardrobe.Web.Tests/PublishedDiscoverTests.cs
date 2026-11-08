using Microsoft.Playwright;
using System.Text.Json;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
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
