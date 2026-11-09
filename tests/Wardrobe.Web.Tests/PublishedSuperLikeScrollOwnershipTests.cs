using Microsoft.Playwright;
using System.Text.Json;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task SuperLikeHoldSurvivesPhotoReplacingTheOriginalTouchTarget()
    {
        await WithHoyPage(async (page, context, host, _) => {
            var photosReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await context.RouteAsync("**/api/media/**", async route => {
                await photosReady.Task;
                await route.FulfillAsync(new() { ContentType="image/svg+xml", Body="<svg xmlns='http://www.w3.org/2000/svg' width='160' height='200'><rect width='160' height='200' fill='#eee9df'/></svg>" });
            });
            try
            {
                await page.GotoAsync(host.Url + "/descubrir");
                var card = page.Locator("[data-discover-card]");
                await Assertions.Expect(card).ToHaveAttributeAsync("data-can-superlike", "true");
                await Assertions.Expect(card.Locator(".discover-photo-batch")).ToHaveAttributeAsync("aria-busy", "true");
                await page.WaitForFunctionAsync("()=>document.querySelector('[data-discover-card]').getAnimations().every(a=>a.playState==='finished')");
                await page.EvaluateAsync("document.addEventListener('touchstart',e=>window.originalSuperlikeTarget=e.target,{once:true,passive:true})");
                var box = (await card.Locator(".photo-skeleton").Nth(1).BoundingBoxAsync())!;
                var x = box.X + box.Width / 2; var y = box.Y + box.Height / 2;
                Assert.InRange(y,0,page.ViewportSize!.Height);
                var touch = await context.NewCDPSessionAsync(page);
                await Touch(touch, "touchStart", x, y); await Task.Delay(420);
                await Assertions.Expect(card).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-superlike-ready"));
                photosReady.TrySetResult();
                await Assertions.Expect(card.Locator("img")).ToHaveCountAsync(3);
                Assert.False(await page.EvaluateAsync<bool>("window.originalSuperlikeTarget.isConnected"));
                await Touch(touch, "touchMove", x, y - 50);
                await Touch(touch, "touchMove", x, y - 110);
                await Assertions.Expect(card).ToHaveAttributeAsync("data-direction", "up");
                Assert.InRange(await page.EvaluateAsync<double>("scrollY"), 0, 1);
                await Touch(touch, "touchEnd");
                await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name="Deshacer última valoración", Exact=true })).ToBeEnabledAsync();
                using var saved = JsonDocument.Parse(await ReadHoyCatalog(page));
                var operation = Assert.Single(saved.RootElement.GetProperty("outbox").EnumerateArray());
                using var payload = JsonDocument.Parse(operation.GetProperty("payloadJson").GetString()!);
                Assert.True(payload.RootElement.GetProperty("isSuperLike").GetBoolean());
                await touch.DetachAsync();
            }
            finally { photosReady.TrySetResult(); }
        }, touch:true);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SuperLikeOwnsFirstSmallMoveAfterArmingAndSuppressesReleaseClick(bool webkit, bool commit)
    {
        await WithHoyPage(async (page, context, host, _) => {
            await page.GotoAsync(host.Url + "/descubrir");
            if (webkit) await page.GetByRole(AriaRole.Button,new(){Name="Ocasión para descubrir",Exact=true}).WaitForAsync(new(){Timeout=20000});
            var card = page.Locator("[data-discover-card]");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-arrived", "true");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-can-superlike", "true");
            await page.EvaluateAsync("""()=>{const card=document.querySelector('[data-discover-card]');const r=card.getBoundingClientRect();window.deliverOwnedTouch=(type,dy)=>{const point={identifier:96,target:card,clientX:r.x+r.width/2,clientY:r.y+130+dy};const points=type==='touchend'?[]:[point];const event=new Event(type,{bubbles:true,cancelable:true});Object.defineProperties(event,{touches:{value:points},targetTouches:{value:points},changedTouches:{value:[point]}});card.dispatchEvent(event);return event.defaultPrevented;};deliverOwnedTouch('touchstart',0);}""");
            await Task.Delay(420);
            await Assertions.Expect(card).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-superlike-ready"));
            Assert.True(await page.EvaluateAsync<bool>("deliverOwnedTouch('touchmove',-6)"), "The first small move after arming must prevent native scrolling.");
            Assert.True(await page.EvaluateAsync<bool>("deliverOwnedTouch('touchmove',-12)"));
            if (commit) await page.EvaluateAsync("deliverOwnedTouch('touchmove',-110)");
            Assert.True(await page.EvaluateAsync<bool>(commit ? "deliverOwnedTouch('touchend',-110)" : "deliverOwnedTouch('touchend',-12)"), "Releasing an armed gesture must suppress a synthetic focus/click.");
            if (commit)
                await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name="Deshacer última valoración", Exact=true })).ToBeEnabledAsync();
            else
                await Assertions.Expect(card).Not.ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-superlike-ready|is-dragging"));
            using var saved = JsonDocument.Parse(await ReadHoyCatalog(page));
            var operations = saved.RootElement.GetProperty("outbox").EnumerateArray().ToArray();
            Assert.Equal(commit ? 1 : 0, operations.Length);
            if (commit)
            {
                using var payload = JsonDocument.Parse(operations[0].GetProperty("payloadJson").GetString()!);
                Assert.True(payload.RootElement.GetProperty("isSuperLike").GetBoolean());
            }
        }, touch:true, webkit:webkit);
    }

    [Fact]
    public async Task SuperLikeNativeUpwardDragKeepsScreenStillAndLeavingRestoresScrolling()
    {
        await WithHoyPage(async (page, context, host, _) => {
            await page.GotoAsync(host.Url + "/descubrir");
            var card=page.Locator("[data-discover-card]");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-arrived", "true");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-can-superlike", "true");
            var scroll=await page.EvaluateAsync<double>("scrollY");
            var heading=(await page.Locator(".discover-page .page-heading").BoundingBoxAsync())!;
            var box=(await card.BoundingBoxAsync())!;var x=box.X+box.Width/2;var y=box.Y+150;
            var touch=await context.NewCDPSessionAsync(page);
            await Touch(touch,"touchStart",x,y);await Task.Delay(420);
            await Assertions.Expect(card).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-superlike-ready"));
            foreach(var dy in new[]{6,12,30,75,110})
            {
                await Touch(touch,"touchMove",x,y-dy);
                Assert.InRange(Math.Abs(await page.EvaluateAsync<double>("scrollY")-scroll),0,1);
                Assert.InRange(Math.Abs((await page.Locator(".discover-page .page-heading").BoundingBoxAsync())!.Y-heading.Y),0,1);
            }
            await Touch(touch,"touchEnd");
            await Assertions.Expect(page.GetByRole(AriaRole.Button,new(){Name="Deshacer última valoración",Exact=true})).ToBeEnabledAsync();
            Assert.InRange(Math.Abs(await page.EvaluateAsync<double>("scrollY")-scroll),0,1);
            await page.GetByRole(AriaRole.Navigation,new(){Name="Navegación principal"}).GetByRole(AriaRole.Link,new(){Name="Armario",Exact=true}).ClickAsync();
            await page.GetByRole(AriaRole.Heading,new(){Name="Elige con calma.",Exact=true}).WaitForAsync();
            await page.EvaluateAsync("document.querySelector('.wardrobe-surface').style.minHeight='2200px'");
            await Touch(touch,"touchStart",320,550);await Touch(touch,"touchMove",320,480);await Touch(touch,"touchMove",320,350);await Touch(touch,"touchEnd");
            await page.WaitForFunctionAsync("before=>scrollY>before+30",scroll);
            using var saved=JsonDocument.Parse(await ReadHoyCatalog(page));Assert.Single(saved.RootElement.GetProperty("outbox").EnumerateArray());
            await touch.DetachAsync();
        },touch:true);
    }
}
