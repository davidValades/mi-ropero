using Microsoft.Playwright;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task QuickTouchIconFinishesAfterReleaseAndRestartsOnNextTap()
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            var nav = page.Locator(".app-navigation");
            await Assertions.Expect(nav).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("has-gesture"));
            var icon = nav.Locator("a").First.Locator(".motion-icon");
            var box = (await nav.Locator("a").First.BoundingBoxAsync())!;
            var touch = await context.NewCDPSessionAsync(page);
            for (var attempt = 0; attempt < 2; attempt++)
            {
                await Touch(touch, "touchStart", box.X + box.Width / 2, box.Y + box.Height / 2);
                // Pause the real CSS clock so release is deterministic, not a race against test execution.
                await icon.EvaluateAsync("e=>{for(const a of e.getAnimations({subtree:true})){a.pause();a.currentTime=40;}}");
                await Touch(touch, "touchEnd");
                Assert.True(await icon.EvaluateAsync<bool>("e=>e.getAnimations({subtree:true}).length>0"), "Lifting the finger must not cancel the icon's short animation.");
                Assert.True(await icon.EvaluateAsync<bool>("async e=>{const animations=e.getAnimations({subtree:true});for(const a of animations)a.play();const results=await Promise.allSettled(animations.map(a=>a.finished));return results.length>0&&results.every(r=>r.status==='fulfilled');}"));
                await Assertions.Expect(nav.Locator(".is-icon-pressed")).ToHaveCountAsync(0);
                Assert.True(await icon.EvaluateAsync<bool>("e=>[e,...e.querySelectorAll('*')].every(n=>new DOMMatrix(getComputedStyle(n).transform).isIdentity)"));
            }
            await touch.DetachAsync();
        }, touch: true);
    }
}
