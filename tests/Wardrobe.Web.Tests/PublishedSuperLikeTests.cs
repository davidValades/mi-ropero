using Microsoft.Playwright;
using System.Text.Json;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task DiscoverHorizontalSwipeStillWorksAfterSmallPageMovement()
    {
        await WithHoyPage(async(page,context,host,_)=>{
            await page.GotoAsync(host.Url+"/descubrir");
            var card=page.Locator("[data-discover-card]");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-arrived","true");
            await AllowUnexpectedPageScrollForGestureGuard(page);
            await page.EvaluateAsync("document.querySelector('.discover-page').style.minHeight='1800px'");
            var box=(await card.BoundingBoxAsync())!;var x=box.X+80;var y=box.Y+100;
            var touch=await context.NewCDPSessionAsync(page);
            await Touch(touch,"touchStart",x,y);
            await page.EvaluateAsync("scrollTo(0,3)");
            await Touch(touch,"touchMove",x+60,y);await Touch(touch,"touchMove",x+125,y);await Touch(touch,"touchEnd");
            await Assertions.Expect(page.GetByRole(AriaRole.Button,new(){Name="Deshacer última valoración",Exact=true})).ToBeEnabledAsync();
            using var saved=JsonDocument.Parse(await ReadHoyCatalog(page));Assert.Single(saved.RootElement.GetProperty("outbox").EnumerateArray());
            await touch.DetachAsync();
        },touch:true);
    }

    [Fact]
    public async Task SuperLikeExternalPageScrollCancelsDirectUpDragWithoutVoting()
    {
        await WithHoyPage(async(page,context,host,_)=>{
            await page.GotoAsync(host.Url+"/descubrir");
            var card=page.Locator("[data-discover-card]");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-can-superlike","true");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-arrived","true");
            await AllowUnexpectedPageScrollForGestureGuard(page);
            await page.EvaluateAsync("document.querySelector('.discover-page').style.minHeight='1800px'");
            var box=(await card.BoundingBoxAsync())!;var x=box.X+box.Width/2;var y=box.Y+145;
            var touch=await context.NewCDPSessionAsync(page);
            await Touch(touch,"touchStart",x,y);
            await page.EvaluateAsync("scrollTo(0,45)");
            await Assertions.Expect(card).Not.ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-superlike-ready"));
            await Touch(touch,"touchMove",x,y-110);await Touch(touch,"touchEnd");
            using var saved=JsonDocument.Parse(await ReadHoyCatalog(page));Assert.Empty(saved.RootElement.GetProperty("outbox").EnumerateArray());
            await touch.DetachAsync();
        },touch:true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SuperLikeSmallDeliveredTouchMoveFollowsImmediatelyBeforeChoosingUp(bool webkit)
    {
        await WithHoyPage(async(page,context,host,_)=>{
            await page.GotoAsync(host.Url+"/descubrir");
            if (webkit) await page.GetByRole(AriaRole.Button,new(){Name="Ocasión para descubrir",Exact=true}).WaitForAsync(new(){Timeout=20000});
            var card=page.Locator("[data-discover-card]");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-can-superlike","true");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-arrived","true");
            // Replay the small touchmove which some engines deliver before the
            // native scroll threshold; Chromium CDP can coalesce these moves.
            await page.EvaluateAsync("""()=>{const card=document.querySelector('[data-discover-card]');const r=card.getBoundingClientRect();window.deliverSuperTouch=(type,dy)=>{const point={identifier:89,target:card,clientX:r.x+r.width/2,clientY:r.y+120+dy};const points=type==='touchend'?[]:[point];const event=new Event(type,{bubbles:true,cancelable:true});Object.defineProperties(event,{touches:{value:points},targetTouches:{value:points},changedTouches:{value:[point]}});card.dispatchEvent(event);};deliverSuperTouch('touchstart',0);}""");
            await page.EvaluateAsync("deliverSuperTouch('touchmove',-10)");
            await Assertions.Expect(card).Not.ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-superlike-ready"));
            Assert.InRange(await card.EvaluateAsync<double>("e=>new DOMMatrix(getComputedStyle(e).transform).m42"),-11,-9);
            await page.EvaluateAsync("deliverSuperTouch('touchmove',-110);deliverSuperTouch('touchend',-110)");
            await Assertions.Expect(page.GetByRole(AriaRole.Button,new(){Name="Deshacer última valoración",Exact=true})).ToBeEnabledAsync();
            using var saved=JsonDocument.Parse(await ReadHoyCatalog(page));
            var op=Assert.Single(saved.RootElement.GetProperty("outbox").EnumerateArray());
            using var payload=JsonDocument.Parse(op.GetProperty("payloadJson").GetString()!);
            Assert.True(payload.RootElement.GetProperty("isSuperLike").GetBoolean());
        },touch:true,webkit:webkit);
    }

    [Fact]
    public async Task SuperLikeDirectDragToleratesSmallFingerDriftOverLoadedPhoto()
    {
        await WithHoyPage(async(page,context,host,_)=>{
            await context.RouteAsync("**/api/media/**", route=>route.FulfillAsync(new(){ContentType="image/svg+xml",Body="<svg xmlns='http://www.w3.org/2000/svg' width='160' height='200'><rect width='160' height='200' fill='#eee9df'/><path d='M45 40h70v120H45z' fill='#819181'/></svg>"}));
            await page.GotoAsync(host.Url+"/descubrir");
            var card=page.Locator("[data-discover-card]");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-can-superlike","true");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-arrived","true");
            await Assertions.Expect(card.Locator("img")).ToHaveCountAsync(3);
            await page.WaitForFunctionAsync("()=>document.querySelector('[data-discover-card]').getAnimations().every(a=>a.playState==='finished')");
            var box=(await card.Locator("img").Nth(1).BoundingBoxAsync())!;
            var x=box.X+box.Width/2;var y=box.Y+box.Height/2;
            var touch=await context.NewCDPSessionAsync(page);
            await Touch(touch,"touchStart",x,y);
            await Touch(touch,"touchMove",x+5,y-6);
            await Touch(touch,"touchMove",x+7,y-9);
            await Touch(touch,"touchMove",x+8,y-60);
            await Assertions.Expect(card).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-superlike-ready"));
            await Touch(touch,"touchMove",x+10,y-115);
            await Touch(touch,"touchEnd");
            await Assertions.Expect(page.GetByRole(AriaRole.Button,new(){Name="Deshacer última valoración",Exact=true})).ToBeEnabledAsync();
            using var saved=JsonDocument.Parse(await ReadHoyCatalog(page));
            var op=Assert.Single(saved.RootElement.GetProperty("outbox").EnumerateArray());
            using var payload=JsonDocument.Parse(op.GetProperty("payloadJson").GetString()!);
            Assert.True(payload.RootElement.GetProperty("isSuperLike").GetBoolean());
            await touch.DetachAsync();
        },touch:true);
    }

    [Fact]
    public async Task SuperLikeNativeCasRejectsStaleCapabilityWriter()
    {
        await WithHoyPage(async(page,context,host,_)=>{
            var outcome=await page.EvaluateAsync<bool>("""async()=>{const m=await import('/js/wardrobe-indexeddb.js');const saved=JSON.parse(await m.read());saved.state.superLikeProtocol=1;await m.saveSnapshot(JSON.stringify(saved.state),JSON.stringify(saved.outbox));const before=await m.read();const current=JSON.parse(before);current.state.superLikeProtocol=0;await m.saveSnapshot(JSON.stringify(current.state),JSON.stringify(current.outbox));return await m.trySaveSnapshot(before,JSON.stringify(saved));}""");
            Assert.False(outcome);
            using var saved=JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Equal(0,saved.RootElement.GetProperty("state").GetProperty("superLikeProtocol").GetInt32());
        },touch:true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SuperLikeButtonAndKeyboardSaveIntensityAndUndo(bool keyboard)
    {
        await WithHoyPage(async(page,context,host,_)=>{
            await page.GotoAsync(host.Url+"/descubrir");
            var card=page.Locator("[data-discover-card]");
            await Assertions.Expect(card).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button,new(){Name="Superlike",Exact=true})).ToBeEnabledAsync();
            await context.SetOfflineAsync(true);
            if(keyboard){await card.FocusAsync();await page.Keyboard.PressAsync("ArrowUp");}
            else await page.GetByRole(AriaRole.Button,new(){Name="Superlike",Exact=true}).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button,new(){Name="Deshacer última valoración",Exact=true})).ToBeEnabledAsync();
            using var saved=JsonDocument.Parse(await ReadHoyCatalog(page));
            var operation=Assert.Single(saved.RootElement.GetProperty("outbox").EnumerateArray());
            using var payload=JsonDocument.Parse(operation.GetProperty("payloadJson").GetString()!);
            Assert.True(payload.RootElement.GetProperty("isSuperLike").GetBoolean());
            Assert.Equal(1,payload.RootElement.GetProperty("value").GetInt32());
            Assert.Empty(saved.RootElement.GetProperty("state").GetProperty("wearHistory").EnumerateArray());
            await page.GetByRole(AriaRole.Button,new(){Name="Deshacer última valoración",Exact=true}).ClickAsync();
            await Assertions.Expect(page.GetByText("Valoración anterior recuperada.",new(){Exact=true})).ToBeVisibleAsync();
            using var undone=JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Equal(2,undone.RootElement.GetProperty("outbox").GetArrayLength());
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth<=innerWidth"));
        },touch:true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SuperLikeDirectUpGestureSavesOnceAndRespectsReducedMotion(bool reduce)
    {
        await WithHoyPage(async(page,context,host,_)=>{
            if(reduce)await page.EmulateMediaAsync(new(){ReducedMotion=ReducedMotion.Reduce});
            await page.GotoAsync(host.Url+"/descubrir");
            var card=page.Locator("[data-discover-card]");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-can-superlike","true");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-arrived","true");
            await page.WaitForFunctionAsync("()=>document.querySelector('[data-discover-card]').getAnimations().every(a=>a.playState==='finished')");
            await WatchDiscoverMotion(page);
            var box=(await card.BoundingBoxAsync())!;
            var x=box.X+box.Width/2;var y=box.Y+145;
            var touch=await context.NewCDPSessionAsync(page);
            await Touch(touch,"touchStart",x,y);
            await Touch(touch,"touchMove",x+2,y-50);
            await Assertions.Expect(card).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-superlike-ready"));
            await Touch(touch,"touchMove",x+3,y-110);
            await Assertions.Expect(card).ToHaveAttributeAsync("data-direction","up");
            await Touch(touch,"touchEnd");
            await Assertions.Expect(page.GetByRole(AriaRole.Button,new(){Name="Deshacer última valoración",Exact=true})).ToBeEnabledAsync();
            using var saved=JsonDocument.Parse(await ReadHoyCatalog(page));
            var op=Assert.Single(saved.RootElement.GetProperty("outbox").EnumerateArray());
            using var payload=JsonDocument.Parse(op.GetProperty("payloadJson").GetString()!);
            Assert.True(payload.RootElement.GetProperty("isSuperLike").GetBoolean());
            var samples=await page.EvaluateAsync<double[][]>("window.discoverMotion.samples");
            if(reduce)Assert.All(samples,s=>Assert.InRange(Math.Abs(s[3]),0,1));
            else Assert.Contains(samples,s=>s[3]<-844);
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth<=innerWidth"));
            await touch.DetachAsync();
        },touch:true);
    }

    [Fact]
    public async Task SuperLikeQuickUpDragSavesOnceAndCancelledNextDragDoesNotVote()
    {
        await WithHoyPage(async(page,context,host,_)=>{
            await page.GotoAsync(host.Url+"/descubrir");
            var card=page.Locator("[data-discover-card]");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-can-superlike","true");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-arrived","true");
            var key=await card.GetAttributeAsync("data-discover-card");
            var box=(await card.BoundingBoxAsync())!;var x=box.X+box.Width/2;var y=box.Y+145;
            var touch=await context.NewCDPSessionAsync(page);
            await Touch(touch,"touchStart",x,y);await Touch(touch,"touchMove",x,y-40);await Touch(touch,"touchMove",x,y-115);await Touch(touch,"touchEnd");
            Assert.InRange(await page.EvaluateAsync<double>("scrollY"),0,1);
            await Assertions.Expect(page.GetByRole(AriaRole.Button,new(){Name="Deshacer última valoración",Exact=true})).ToBeEnabledAsync();
            await Assertions.Expect(card).Not.ToHaveAttributeAsync("data-discover-card",key!);
            await page.EvaluateAsync("scrollTo(0,0)");
            box=(await card.BoundingBoxAsync())!;y=box.Y+145;
            await Touch(touch,"touchStart",x,y);
            await Touch(touch,"touchMove",x,y-100);await Touch(touch,"touchCancel");
            await Assertions.Expect(card).Not.ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-grabbed|is-superlike-ready|is-dragging"));
            using var saved=JsonDocument.Parse(await ReadHoyCatalog(page));Assert.Single(saved.RootElement.GetProperty("outbox").EnumerateArray());
            await touch.DetachAsync();
        },touch:true);
    }

    // External restoration/browser movement must still cancel an upward drag,
    // even though the normal Discover screen now prevents page scrolling.
    private static Task AllowUnexpectedPageScrollForGestureGuard(IPage page) => page.EvaluateAsync("document.documentElement.style.overflow='auto';document.body.style.overflow='auto';document.body.style.height='2200px'");
}
