using Microsoft.Playwright;
using System.Text.RegularExpressions;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task MobileGlassFollowsHeldFingerAcrossMultipleMovesAndNavigatesOnlyOnRelease()
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            var nav = page.Locator(".app-navigation");
            await Assertions.Expect(nav).ToHaveClassAsync(new Regex("has-gesture"));
            var links = nav.Locator("a");
            await Assertions.Expect(links).ToHaveCountAsync(5);
            await Assertions.Expect(links.Nth(2)).ToHaveAttributeAsync("href", "/descubrir");
            var navigations = new List<string>();
            page.FrameNavigated += (_, frame) => { if (frame == page.MainFrame) navigations.Add(frame.Url); };
            var start = (await links.Nth(0).BoundingBoxAsync())!;
            var finish = (await links.Nth(2).BoundingBoxAsync())!;
            var x = start.X + start.Width / 2; var y = start.Y + start.Height / 2;
            var touch = await context.NewCDPSessionAsync(page);
            await Touch(touch, "touchStart", x, y);
            // A real hold, followed by multiple moves, exercises implicit touch capture.
            await Task.Delay(650);
            Assert.False(await links.First.EvaluateAsync<bool>("e=>e.dispatchEvent(new MouseEvent('contextmenu',{bubbles:true,cancelable:true}))"));
            await Touch(touch, "touchMove", x + 18, y);
            await Touch(touch, "touchMove", x + 38, y);
            await Assertions.Expect(nav).ToHaveClassAsync(new Regex("is-dragging"));
            await page.WaitForFunctionAsync("x=>{const r=document.querySelector('.navigation-bubble').getBoundingClientRect();return Math.abs(r.x+r.width/2-x)<=2;}", (double)x + 38);
            var first = (await nav.Locator(".navigation-bubble").BoundingBoxAsync())!;
            await Touch(touch, "touchMove", x + 53, y);
            await page.WaitForFunctionAsync("x=>{const r=document.querySelector('.navigation-bubble').getBoundingClientRect();return Math.abs(r.x+r.width/2-x)<=2;}", (double)x + 53);
            var second = (await nav.Locator(".navigation-bubble").BoundingBoxAsync())!;
            Assert.InRange(second.X - first.X, 14, 16);
            Assert.Equal(host.Url + "/", page.Url);
            await Touch(touch, "touchMove", finish.X + finish.Width / 2, y);
            await page.WaitForFunctionAsync("x=>{const r=document.querySelector('.navigation-bubble').getBoundingClientRect();return Math.abs(r.x+r.width/2-x)<=2;}", (double)finish.X + finish.Width / 2);
            Assert.Equal(host.Url + "/", page.Url);
            await Touch(touch, "touchEnd");
            await ExpectGlassUrl(page, host.Url + "/descubrir");
            await Assertions.Expect(nav.Locator("a[aria-current=page]")).ToHaveAttributeAsync("href", "/descubrir");
            await Assertions.Expect(nav).Not.ToHaveClassAsync(new Regex("is-dragging"));
            Assert.Equal(new[] { host.Url + "/descubrir" }, navigations);
            await touch.DetachAsync();
        }, touch: true);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MobileGlassCancellationRestoresCurrentSectionWithoutNavigation(bool cancel)
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            var nav = page.Locator(".app-navigation");
            await Assertions.Expect(nav).ToHaveClassAsync(new Regex("has-gesture"));
            var start = (await nav.Locator("a").First.BoundingBoxAsync())!;
            var touch = await context.NewCDPSessionAsync(page);
            await Touch(touch, "touchStart", start.X + start.Width / 2, start.Y + start.Height / 2);
            await Touch(touch, "touchMove", start.X + start.Width + 35, start.Y + start.Height / 2);
            await Touch(touch, "touchMove", start.X + start.Width + 50, start.Y + start.Height / 2);
            await Assertions.Expect(nav).ToHaveClassAsync(new Regex("is-dragging"));
            if (cancel) await Touch(touch, "touchCancel");
            else { await Touch(touch, "touchMove", start.X + start.Width + 50, start.Y - 100); await Touch(touch, "touchEnd"); }
            await Assertions.Expect(nav).Not.ToHaveClassAsync(new Regex("is-dragging"));
            Assert.Equal(host.Url + "/", page.Url);
            await Assertions.Expect(nav.Locator("a[aria-current=page]")).ToHaveAttributeAsync("href", "/");
            await Assertions.Expect(nav.Locator(".is-icon-pressed")).ToHaveCountAsync(0);
            await page.WaitForFunctionAsync("()=>{const nav=document.querySelector('.app-navigation'),a=nav.querySelector('a[aria-current=page]').getBoundingClientRect(),b=nav.querySelector('.navigation-bubble').getBoundingClientRect();return Math.abs(a.x-b.x)<=2;}");
            var wardrobe = (await nav.Locator("a").Nth(1).BoundingBoxAsync())!;
            await Touch(touch, "touchStart", wardrobe.X + wardrobe.Width / 2, wardrobe.Y + wardrobe.Height / 2);
            await Touch(touch, "touchEnd");
            await ExpectGlassUrl(page, host.Url + "/armario");
            // Switching from touch to a desktop-sized pointer must not swallow
            // the first real mouse click as a delayed touch compatibility click.
            await page.SetViewportSizeAsync(1280, 900);
            await nav.Locator("a[href='/outfits']").ClickAsync();
            await ExpectGlassUrl(page, host.Url + "/outfits");
            await touch.DetachAsync();
        }, touch: true);
    }

    [Fact]
    public async Task MobileIconFocusAloneDoesNotAnimateBeforeTouchPress()
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            var nav = page.Locator(".app-navigation");
            await Assertions.Expect(nav).ToHaveClassAsync(new Regex("has-gesture"));
            var link = nav.Locator("a").Nth(3);
            await link.FocusAsync();
            Assert.Equal("none", await link.Locator(".motion-icon").EvaluateAsync<string>("e=>getComputedStyle(e).animationName"));
            var box = (await link.BoundingBoxAsync())!;
            var touch = await context.NewCDPSessionAsync(page);
            await Touch(touch, "touchStart", box.X + box.Width / 2, box.Y + box.Height / 2);
            Assert.NotEqual("none", await link.Locator(".motion-icon").EvaluateAsync<string>("e=>getComputedStyle(e).animationName"));
            await Touch(touch, "touchCancel");
            Assert.Equal(host.Url + "/", page.Url);
            await touch.DetachAsync();
        }, touch: true);
    }

    private static Task Touch(ICDPSession touch, string kind, double x = 0, double y = 0) => touch.SendAsync("Input.dispatchTouchEvent",
        new Dictionary<string, object> { ["type"] = kind, ["touchPoints"] = kind is "touchEnd" or "touchCancel" ? Array.Empty<object>() : new object[] { new { x, y } } });
    private static async Task ExpectGlassUrl(IPage page, string url)
    {
        // SPA route changes must not wait for unrelated pending resource loads.
        await Assertions.Expect(page).ToHaveURLAsync(url);
    }
}
