using Microsoft.Playwright;
using System.Text.Json;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task DiscoverSidewaysTouchCanTurnUpAndSaveOnlySuperLike()
    {
        await WithHoyPage(async(page,context,host,_)=>{
            await page.GotoAsync(host.Url+"/descubrir");
            var card=page.Locator("[data-discover-card]");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-arrived","true");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-can-superlike","true");
            var box=(await card.BoundingBoxAsync())!;var x=box.X+box.Width/2;var y=box.Y+160;
            var touch=await context.NewCDPSessionAsync(page);
            await Touch(touch,"touchStart",x,y);
            await Touch(touch,"touchMove",x+105,y);
            await Assertions.Expect(card).ToHaveAttributeAsync("data-direction","right");
            await Touch(touch,"touchMove",x+105,y-40);
            await Touch(touch,"touchMove",x+70,y-140);
            await Assertions.Expect(card).ToHaveAttributeAsync("data-direction","up");
            await Assertions.Expect(card).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-superlike-ready"));
            Assert.InRange(await card.EvaluateAsync<double>("e=>new DOMMatrix(getComputedStyle(e).transform).m41"),69,71);
            Assert.InRange(await card.EvaluateAsync<double>("e=>new DOMMatrix(getComputedStyle(e).transform).m42"),-141,-139);
            using(var pending=JsonDocument.Parse(await ReadHoyCatalog(page)))Assert.Empty(pending.RootElement.GetProperty("outbox").EnumerateArray());
            await Touch(touch,"touchEnd");
            await Assertions.Expect(page.GetByRole(AriaRole.Button,new(){Name="Deshacer última valoración",Exact=true})).ToBeEnabledAsync();
            using var saved=JsonDocument.Parse(await ReadHoyCatalog(page));
            var op=Assert.Single(saved.RootElement.GetProperty("outbox").EnumerateArray());
            using var payload=JsonDocument.Parse(op.GetProperty("payloadJson").GetString()!);
            Assert.True(payload.RootElement.GetProperty("isSuperLike").GetBoolean());
            Assert.Empty(saved.RootElement.GetProperty("state").GetProperty("wearHistory").EnumerateArray());
            await touch.DetachAsync();
        },touch:true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscoverDragUsesCurrentDirectionAndOnlyVotesOnRelease(bool webkit)
    {
        await WithHoyPage(async(page,context,host,_)=>{
            await page.GotoAsync(host.Url+"/descubrir");
            await page.GetByRole(AriaRole.Button,new(){Name="Ocasión para descubrir",Exact=true}).WaitForAsync(new(){Timeout=20000});
            await Assertions.Expect(page.Locator("[data-discover-card]")).ToHaveAttributeAsync("data-arrived","true");
            using var results=JsonDocument.Parse(await page.EvaluateAsync<string>("""
                async()=>{
                    const module=await import('/Pages/Descubrir.razor.js');
                    const root=document.querySelector('.discover-page');
                    const card=root.querySelector('[data-discover-card]');
                    const calls=[];
                    module.initialize(root,{invokeMethodAsync:async(method,key,liked)=>{
                        if(method==='SwipeDiscover'||method==='SuperLikeDiscover')calls.push({method,liked:liked??null,
                            ready:card.classList.contains('is-superlike-ready'),direction:card.dataset.direction??null});
                    }});
                    const r=card.getBoundingClientRect();
                    const send=(type,dx,dy)=>{
                        const point={identifier:98,target:card,clientX:r.x+r.width/2+dx,clientY:r.y+160+dy};
                        const event=new Event(type,{bubbles:true,cancelable:true});
                        const points=type==='touchend'?[]:[point];
                        Object.defineProperties(event,{touches:{value:points},targetTouches:{value:points},changedTouches:{value:[point]}});
                        card.dispatchEvent(event);
                    };
                    const cases=[
                        {name:'left-up',moves:[[-110,0],[-110,-55],[-110,-160]],direction:'up',method:'SuperLikeDiscover'},
                        {name:'right-up',moves:[[110,0],[110,-55],[110,-160]],direction:'up',method:'SuperLikeDiscover'},
                        {name:'up-right',moves:[[0,-100],[110,-30]],direction:'right',method:'SwipeDiscover',liked:true},
                        {name:'up-left',moves:[[0,-100],[-110,-30]],direction:'left',method:'SwipeDiscover',liked:false},
                        {name:'right-left',moves:[[110,0],[-110,0]],direction:'left',method:'SwipeDiscover',liked:false},
                        {name:'up-center',moves:[[0,-100],[5,-5]],direction:null,method:null},
                        {name:'right-ambiguous',moves:[[110,0],[80,-85]],direction:null,method:null},
                        {name:'release-up',moves:[[110,0],[110,-55]],release:[110,-160],direction:'right',method:'SuperLikeDiscover'},
                        {name:'release-right',moves:[[0,-100]],release:[110,-30],direction:'up',method:'SwipeDiscover',liked:true},
                        {name:'release-left',moves:[[0,-100]],release:[-110,-30],direction:'up',method:'SwipeDiscover',liked:false}
                    ];
                    const results=[];
                    for(const test of cases){
                        const before=calls.length;
                        send('touchstart',0,0);
                        for(const [dx,dy]of test.moves)send('touchmove',dx,dy);
                        const direction=card.dataset.direction??null;
                        const ready=card.classList.contains('is-superlike-ready');
                        const beforeRelease=calls.length-before;
                        send('touchend',...(test.release??test.moves.at(-1)));
                        await Promise.resolve();
                        results.push({name:test.name,direction,expectedDirection:test.direction,ready,beforeRelease,
                            calls:calls.slice(before),method:test.method,liked:test.liked??null,
                            active:card.matches('.is-grabbed,.is-dragging,.is-superlike-ready'),transform:card.style.transform});
                    }
                    return JSON.stringify({results,scroll:scrollY});
                }
                """));
            foreach(var result in results.RootElement.GetProperty("results").EnumerateArray())
            {
                var name=result.GetProperty("name").GetString();
                Assert.True(result.GetProperty("expectedDirection").GetString()==result.GetProperty("direction").GetString(),name);
                Assert.Equal(result.GetProperty("direction").GetString()=="up",result.GetProperty("ready").GetBoolean());
                Assert.Equal(0,result.GetProperty("beforeRelease").GetInt32());
                var calls=result.GetProperty("calls").EnumerateArray().ToArray();
                if(result.GetProperty("method").ValueKind==JsonValueKind.Null)Assert.Empty(calls);
                else
                {
                    var call=Assert.Single(calls);
                    Assert.Equal(result.GetProperty("method").GetString(),call.GetProperty("method").GetString());
                    Assert.Equal(result.GetProperty("liked").GetRawText(),call.GetProperty("liked").GetRawText());
                    var superLike=call.GetProperty("method").GetString()=="SuperLikeDiscover";
                    Assert.Equal(superLike,call.GetProperty("ready").GetBoolean());
                    Assert.Equal(superLike?"up":call.GetProperty("liked").GetBoolean()?"right":"left",call.GetProperty("direction").GetString());
                }
                Assert.False(result.GetProperty("active").GetBoolean(),name);
                Assert.Equal("",result.GetProperty("transform").GetString());
            }
            Assert.InRange(results.RootElement.GetProperty("scroll").GetDouble(),0,1);
        },touch:true,webkit:webkit);
    }
}
