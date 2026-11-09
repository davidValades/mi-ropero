using Microsoft.Playwright;
using System.Text.Json;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscoverDirectDragRejectsNonVotesAndReleasesTheCard(bool webkit)
    {
        await WithHoyPage(async(page,context,host,_)=>{
            await page.GotoAsync(host.Url+"/descubrir");
            await page.GetByRole(AriaRole.Button,new(){Name="Ocasión para descubrir",Exact=true}).WaitForAsync(new(){Timeout=20000});
            var card=page.Locator("[data-discover-card]");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-arrived","true");
            using var outcomes=JsonDocument.Parse(await page.EvaluateAsync<string>("""async()=>{const m=await import('/Pages/Descubrir.razor.js');const root=document.querySelector('.discover-page');const card=root.querySelector('[data-discover-card]');const calls=[];m.initialize(root,{invokeMethodAsync:async(method)=>calls.push(method)});const r=card.getBoundingClientRect();const send=(type,dx,dy,count=1)=>{const p={identifier:95,target:card,clientX:r.x+r.width/2+dx,clientY:r.y+130+dy};const points=type==='touchend'||type==='touchcancel'?[]:count===2?[p,{...p,identifier:96}]:[p];const e=new Event(type,{bubbles:true,cancelable:true});Object.defineProperties(e,{touches:{value:points},targetTouches:{value:points},changedTouches:{value:[p]}});card.dispatchEvent(e);};const results=[];for(const kind of ['tap','short','down','diagonal','cancel','multitouch','blur','unsupported']){if(kind==='unsupported')card.dataset.canSuperlike='false';send('touchstart',0,0);if(kind==='short')send('touchmove',0,-35);else if(kind==='down')send('touchmove',0,110);else if(kind==='diagonal')send('touchmove',80,-85);else if(kind!=='tap')send('touchmove',0,-110);if(kind==='cancel')send('touchcancel',0,-110);else if(kind==='multitouch')send('touchmove',0,-110,2);else if(kind==='blur')window.dispatchEvent(new Event('blur'));send('touchend',kind==='diagonal'?80:0,kind==='tap'?0:kind==='short'?-35:kind==='down'?110:kind==='diagonal'?-85:-110);results.push({kind,active:card.matches('.is-grabbed,.is-dragging,.is-superlike-ready'),transform:card.style.transform});card.dataset.canSuperlike='true';}return JSON.stringify({calls:calls.filter(m=>m==='SwipeDiscover'||m==='SuperLikeDiscover'),results,scroll:scrollY});}"""));
            Assert.Empty(outcomes.RootElement.GetProperty("calls").EnumerateArray());
            foreach(var result in outcomes.RootElement.GetProperty("results").EnumerateArray())
            { Assert.False(result.GetProperty("active").GetBoolean(),result.GetProperty("kind").GetString());Assert.Equal("",result.GetProperty("transform").GetString()); }
            Assert.InRange(outcomes.RootElement.GetProperty("scroll").GetDouble(),0,1);
        },touch:true,webkit:webkit);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscoverDirectUpDragFollowsTheFirstMoveAndVotesWithoutWaiting(bool webkit)
    {
        await WithHoyPage(async(page,context,host,_)=>{
            await page.GotoAsync(host.Url+"/descubrir");
            await page.GetByRole(AriaRole.Button,new(){Name="Ocasión para descubrir",Exact=true}).WaitForAsync(new(){Timeout=20000});
            var card=page.Locator("[data-discover-card]");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-arrived","true");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-can-superlike","true");
            // Deliver a complete gesture in one JS turn: a timer cannot arm it
            // between press and release, regardless of the test machine's speed.
            using var result=JsonDocument.Parse(await page.EvaluateAsync<string>("""()=>{const card=document.querySelector('[data-discover-card]');const r=card.getBoundingClientRect();const send=(type,dy)=>{const point={identifier:97,target:card,clientX:r.x+r.width/2,clientY:r.y+130+dy};const points=type==='touchend'?[]:[point];const e=new Event(type,{bubbles:true,cancelable:true});Object.defineProperties(e,{touches:{value:points},targetTouches:{value:points},changedTouches:{value:[point]}});card.dispatchEvent(e);return e.defaultPrevented;};send('touchstart',0);const prevented=send('touchmove',-6);const firstY=new DOMMatrix(getComputedStyle(card).transform).m42;send('touchmove',-45);const direction=card.dataset.direction;send('touchmove',-110);const released=send('touchend',-110);return JSON.stringify({prevented,firstY,direction,released,scroll:scrollY});}"""));
            Assert.True(result.RootElement.GetProperty("prevented").GetBoolean());
            Assert.InRange(result.RootElement.GetProperty("firstY").GetDouble(),-7,-5);
            Assert.Equal("up",result.RootElement.GetProperty("direction").GetString());
            Assert.True(result.RootElement.GetProperty("released").GetBoolean());
            Assert.InRange(result.RootElement.GetProperty("scroll").GetDouble(),0,1);
            await Assertions.Expect(page.GetByRole(AriaRole.Button,new(){Name="Deshacer última valoración",Exact=true})).ToBeEnabledAsync();
            using var saved=JsonDocument.Parse(await ReadHoyCatalog(page));
            var op=Assert.Single(saved.RootElement.GetProperty("outbox").EnumerateArray());
            using var payload=JsonDocument.Parse(op.GetProperty("payloadJson").GetString()!);
            Assert.True(payload.RootElement.GetProperty("isSuperLike").GetBoolean());
            Assert.Empty(saved.RootElement.GetProperty("state").GetProperty("wearHistory").EnumerateArray());
        },touch:true,webkit:webkit);
    }

    [Fact]
    public async Task DiscoverMouseDragCapturesOnPressAndSavesAnUpwardVote()
    {
        await WithHoyPage(async(page,context,host,_)=>{
            await page.GotoAsync(host.Url+"/descubrir");
            var card=page.Locator("[data-discover-card]");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-arrived","true");
            await page.EvaluateAsync("document.addEventListener('pointerdown',e=>window.discoverPressedPointer=e.pointerId,{capture:true,once:true})");
            var box=(await card.BoundingBoxAsync())!;var x=box.X+box.Width/2;var y=box.Y+145;
            await page.Mouse.MoveAsync(x,y);await page.Mouse.DownAsync();
            Assert.True(await card.EvaluateAsync<bool>("e=>e.hasPointerCapture(window.discoverPressedPointer)"),"Pressing the card must capture the drag immediately.");
            await page.Mouse.MoveAsync(x+2,y-110,new(){Steps=4});await page.Mouse.UpAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button,new(){Name="Deshacer última valoración",Exact=true})).ToBeEnabledAsync();
            Assert.False(await card.EvaluateAsync<bool>("e=>e.hasPointerCapture(window.discoverPressedPointer)"));
            using var saved=JsonDocument.Parse(await ReadHoyCatalog(page));
            var op=Assert.Single(saved.RootElement.GetProperty("outbox").EnumerateArray());
            using var payload=JsonDocument.Parse(op.GetProperty("payloadJson").GetString()!);
            Assert.True(payload.RootElement.GetProperty("isSuperLike").GetBoolean());
        });
    }
}
