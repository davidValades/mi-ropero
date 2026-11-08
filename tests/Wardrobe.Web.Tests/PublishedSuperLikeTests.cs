using Microsoft.Playwright;
using System.Text.Json;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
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
    public async Task SuperLikeHeldUpGestureSavesOnceAndRespectsReducedMotion(bool reduce)
    {
        await WithHoyPage(async(page,context,host,_)=>{
            if(reduce)await page.EmulateMediaAsync(new(){ReducedMotion=ReducedMotion.Reduce});
            await page.GotoAsync(host.Url+"/descubrir");
            var card=page.Locator("[data-discover-card]");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-can-superlike","true");
            await page.WaitForFunctionAsync("()=>document.querySelector('[data-discover-card]').getAnimations().every(a=>a.playState==='finished')");
            await WatchDiscoverMotion(page);
            var box=(await card.BoundingBoxAsync())!;
            var x=box.X+box.Width/2;var y=box.Y+145;
            var touch=await context.NewCDPSessionAsync(page);
            await Touch(touch,"touchStart",x,y);await Task.Delay(420);
            await Assertions.Expect(card).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-superlike-ready"));
            await Touch(touch,"touchMove",x+2,y-50);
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
    public async Task SuperLikeQuickVerticalScrollAndCancelledHoldNeverVote()
    {
        await WithHoyPage(async(page,context,host,_)=>{
            await page.GotoAsync(host.Url+"/descubrir");
            var card=page.Locator("[data-discover-card]");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-can-superlike","true");
            var key=await card.GetAttributeAsync("data-discover-card");
            await page.EvaluateAsync("document.querySelector('.discover-page').style.minHeight='1800px'");
            var box=(await card.BoundingBoxAsync())!;var x=box.X+box.Width/2;var y=box.Y+145;
            var touch=await context.NewCDPSessionAsync(page);
            await Touch(touch,"touchStart",x,y);await Touch(touch,"touchMove",x,y-40);await Touch(touch,"touchMove",x,y-115);await Touch(touch,"touchEnd");
            await page.WaitForFunctionAsync("()=>scrollY>20");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-discover-card",key!);
            await page.EvaluateAsync("scrollTo(0,0)");
            box=(await card.BoundingBoxAsync())!;y=box.Y+145;
            await Touch(touch,"touchStart",x,y);await Task.Delay(420);
            await Touch(touch,"touchMove",x,y-100);await Touch(touch,"touchCancel");
            await Assertions.Expect(card).Not.ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-superlike-ready|is-dragging"));
            using var saved=JsonDocument.Parse(await ReadHoyCatalog(page));Assert.Empty(saved.RootElement.GetProperty("outbox").EnumerateArray());
            await touch.DetachAsync();
        },touch:true);
    }
}
