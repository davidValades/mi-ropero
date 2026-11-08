using Microsoft.Playwright;
using System.Text.Json;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task IconHoverAndKeyboardAnimateWithoutMovingNavigationTargets()
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            await page.SetViewportSizeAsync(1280, 900);
            var links = page.Locator(".app-navigation a");
            await Assertions.Expect(links).ToHaveCountAsync(5);
            foreach (var index in Enumerable.Range(0, 5))
            {
                var link = links.Nth(index);
                var icon = link.Locator(".motion-icon");
                await Assertions.Expect(icon).ToHaveCountAsync(1);
                var before = await link.BoundingBoxAsync();
                var labelBefore = await link.Locator(":scope > span").Last.BoundingBoxAsync();
                await link.HoverAsync();
                Assert.NotEqual("none", await icon.EvaluateAsync<string>("e=>getComputedStyle(e).animationName"));
                Assert.Equal("1", await icon.EvaluateAsync<string>("e=>getComputedStyle(e).animationIterationCount"));
                Assert.InRange(await icon.EvaluateAsync<double>("e=>parseFloat(getComputedStyle(e).animationDuration)"), .15, .45);
                Assert.True(await icon.EvaluateAsync<bool>("e=>{ for(const a of e.getAnimations({subtree:true})){a.pause(); a.currentTime=Number(a.effect.getTiming().duration)/2;} return [e,...e.querySelectorAll('*')].some(n=>!new DOMMatrix(getComputedStyle(n).transform).isIdentity); }"));
                Assert.Equal(JsonSerializer.Serialize(before), JsonSerializer.Serialize(await link.BoundingBoxAsync()));
                Assert.Equal(JsonSerializer.Serialize(labelBefore), JsonSerializer.Serialize(await link.Locator(":scope > span").Last.BoundingBoxAsync()));
                await page.Mouse.MoveAsync(0, 0);
            }
            await links.First.FocusAsync();
            await page.Keyboard.PressAsync("Tab");
            await Assertions.Expect(links.Nth(1)).ToBeFocusedAsync();
            Assert.NotEqual("none", await links.Nth(1).Locator(".motion-icon").EvaluateAsync<string>("e=>getComputedStyle(e).animationName"));
            await links.Nth(1).PressAsync("Enter");
            await page.WaitForURLAsync(host.Url + "/armario");
            await Assertions.Expect(page.Locator(".app-navigation [aria-current=page]")).ToHaveCountAsync(1);
        });
    }

    [Fact]
    public async Task IconMotionStopsForReducedMotionAndDisabledActions()
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            await page.SetViewportSizeAsync(1280, 900);
            var action = page.Locator("a.statistics-link");
            var icon = action.Locator(".motion-icon");
            await action.HoverAsync();
            await Assertions.Expect(icon).ToHaveCountAsync(1);
            Assert.NotEqual("none", await icon.EvaluateAsync<string>("e=>getComputedStyle(e).animationName"));
            await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
            Assert.True(await page.Locator(".motion-icon").EvaluateAllAsync<bool>("els=>els.every(e=>getComputedStyle(e).animationName==='none' && e.getAnimations({subtree:true}).length===0)"));
            await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.NoPreference });
            // A controlled disabled control exercises the same real icon/CSS without mutating inventory.
            await action.EvaluateAsync("e=>{ const b=document.createElement('button'); b.disabled=true; b.className='text-button'; b.append(e.querySelector('svg').cloneNode(true)); document.body.append(b); b.id='disabled-icon-fixture'; }");
            var disabled = page.Locator("#disabled-icon-fixture");
            await disabled.HoverAsync(new() { Force = true });
            Assert.Equal("none", await disabled.Locator("svg").EvaluateAsync<string>("e=>getComputedStyle(e).animationName"));
        });
    }

    [Fact]
    public async Task IconTouchPressProvidesFeedbackWithoutActivatingAnAction()
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            var link = page.Locator(".app-navigation a").Nth(2);
            await Assertions.Expect(page.Locator(".app-navigation")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("has-gesture"));
            var icon = link.Locator(".motion-icon");
            await Assertions.Expect(icon).ToHaveCountAsync(1);
            var before = await link.BoundingBoxAsync();
            Assert.True(await page.EvaluateAsync<bool>("matchMedia('(hover: none)').matches"));
            var touch = await context.NewCDPSessionAsync(page);
            await touch.SendAsync("Input.dispatchTouchEvent", new Dictionary<string, object> { ["type"] = "touchStart", ["touchPoints"] = new[] { new { x = before!.X + before.Width / 2, y = before.Y + before.Height / 2 } } });
            try
            {
                await Assertions.Expect(link).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-icon-pressed"));
                Assert.NotEqual("none", await icon.EvaluateAsync<string>("e=>getComputedStyle(e).animationName"));
                Assert.Equal(JsonSerializer.Serialize(before), JsonSerializer.Serialize(await link.BoundingBoxAsync()));
                Assert.Equal(host.Url + "/", page.Url);
            }
            finally
            {
                await touch.SendAsync("Input.dispatchTouchEvent", new Dictionary<string, object> { ["type"] = "touchCancel", ["touchPoints"] = Array.Empty<object>() });
                await touch.DetachAsync();
            }
            await Assertions.Expect(link).Not.ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-icon-pressed"));
            await page.EvaluateAsync("async()=>{const m=await import('/Components/AppNavigation.razor.js');const nav=document.querySelector('.app-navigation');m.dispose(nav);nav.querySelectorAll('a')[2].dispatchEvent(new PointerEvent('pointerdown',{bubbles:true,isPrimary:true,button:0,pointerId:123}));}");
            await Assertions.Expect(link).Not.ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-icon-pressed"));
        }, touch: true);
    }

    [Fact]
    public async Task IconActionsShareTrajectoriesAndSettleWhileHovered()
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            await page.SetViewportSizeAsync(1280, 900);
            await Check(page.Locator(".app-navigation a").Nth(0), new[] { .9510565, .309017, -.309017, .9510565, 0, 0, 1, 1 });
            await Check(page.Locator(".app-navigation a").Nth(1), new[] { 1d, 0, 0, 1, 0, 0, .7, 1 });
            await Check(page.Locator(".app-navigation a[href='/outfits']"), new[] { 1d, 0, 0, 1, 2, 0, 1, 1 });
            await Check(page.Locator(".app-navigation a[href='/ajustes']"), new[] { .9702957, .2419219, -.2419219, .9702957, 0, 0, 1, 1 });
            await Check(page.Locator("a.statistics-link"), new[] { 1d, 0, 0, 1, 0, 0, 1, 1.15 });
            // Renewal is intentionally disabled without two studio covers in one family.
            await page.EvaluateAsync("async()=>{const m=await import('/js/wardrobe-indexeddb.js');const saved=JSON.parse(await m.read());for(const id of ['W001','W004']){const p=saved.state.garments[id].photos[0];p.relativePath=id+'/studio/front.webp';p.contentType='image/webp';p.sourceSha256='0'.repeat(64);}await m.saveSnapshot(JSON.stringify(saved.state),JSON.stringify(saved.outbox));}");
            await page.GotoAsync(host.Url + "/armario");
            var renew = page.GetByRole(AriaRole.Button, new() { Name = "Renovar fotos", Exact = true });
            await Assertions.Expect(renew).ToBeEnabledAsync();
            await Check(renew, new[] { -1d, 0, 0, -1, 0, 0, 1, 1 });

            async Task Check(ILocator parent, double[] expected)
            {
                var paused = await page.AddStyleTagAsync(new() { Content = ".motion-icon,.motion-icon *{animation-play-state:paused!important}" });
                await parent.HoverAsync();
                var icon = parent.Locator(".motion-icon");
                Assert.True(await icon.EvaluateAsync<bool>("e=>{const all=e.getAnimations({subtree:true});return all.length>0&&all.every(a=>{const t=a.effect.getTiming();return t.iterations===1&&t.duration>=200&&t.duration<=400;});}"));
                var actual = await icon.EvaluateAsync<double[]>("e=>{for(const a of e.getAnimations({subtree:true})){a.pause();a.currentTime=Number(a.effect.getTiming().duration)/2;}const m=new DOMMatrix(getComputedStyle(e).transform);const door=e.querySelector('.icon-door-left'),bars=e.querySelector('.icon-chart-bars');return [m.a,m.b,m.c,m.d,m.e,m.f,door?new DOMMatrix(getComputedStyle(door).transform).a:1,bars?new DOMMatrix(getComputedStyle(bars).transform).d:1];}");
                Assert.Equal(expected.Length, actual.Length);
                for (var i = 0; i < expected.Length; i++) Assert.Equal(expected[i], actual[i], 4);
                // Resume while hover remains, so a looping child or held final frame cannot hide behind mouseleave.
                await paused.EvaluateAsync("e=>e.remove()");
                await icon.EvaluateAsync("async e=>{const all=e.getAnimations({subtree:true});for(const a of all)a.play();await Promise.all(all.map(a=>a.finished));}");
                Assert.True(await parent.EvaluateAsync<bool>("e=>e.matches(':hover')"));
                Assert.True(await icon.EvaluateAsync<bool>("e=>e.getAnimations({subtree:true}).length===0&&[e,...e.querySelectorAll('*')].every(n=>new DOMMatrix(getComputedStyle(n).transform).isIdentity)"));
                await page.Mouse.MoveAsync(0, 0);
            }
        });
    }
}
