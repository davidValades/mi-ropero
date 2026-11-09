using Microsoft.Playwright;
using System.Text.Json;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Theory]
    [InlineData(320,568)]
    [InlineData(844,390)]
    public async Task DiscoverVoteControlsRemainReachableWithLargeText(int width,int height)
    {
        await WithHoyPage(async(page,context,host,_)=>{
            await page.SetViewportSizeAsync(width,height);
            await ServeDiscoverStudioFixture(context);
            await page.GotoAsync(host.Url+"/descubrir");
            await Assertions.Expect(page.Locator("[data-discover-card] img")).ToHaveCountAsync(3);
            await page.EvaluateAsync("document.documentElement.style.fontSize='32px'");
            foreach(var action in await page.Locator(".discover-actions button").AllAsync())
            {
                var box=(await action.BoundingBoxAsync())!;
                Assert.True(box.X>=0 && box.X+box.Width<=width && box.Y>=0 && box.Y+box.Height<=height,"All votes must remain reachable with 200 percent text.");
                Assert.True(box.Width>=44 && box.Height>=44);
            }
            foreach(var image in await page.Locator("[data-discover-card] img").AllAsync())
            { var box=(await image.BoundingBoxAsync())!;Assert.True(box.Width>20 && box.Height>20,"Large text must keep the outfit photos visible."); }
            foreach(var link in await page.GetByRole(AriaRole.Navigation,new(){Name="Navegación principal"}).GetByRole(AriaRole.Link).AllAsync())
            { var box=(await link.BoundingBoxAsync())!;Assert.True(box.X>=0 && box.X+box.Width<=width && box.Y>=0 && box.Y+box.Height<=height,"Navigation must remain reachable with large text."); }
            await Assertions.Expect(page.GetByRole(AriaRole.Navigation,new(){Name="Navegación principal"}).GetByRole(AriaRole.Link,new(){Name="Armario",Exact=true})).ToBeVisibleAsync();
            await page.ScreenshotAsync(new(){Path=Path.Combine(RepositoryRoot(),"artifacts","discover-screen",$"large-text-{width}x{height}.png"),FullPage=true});
            await page.GetByRole(AriaRole.Button,new(){Name="Ayuda y detalles de Descubrir",Exact=true}).ClickAsync();
            var close=page.GetByRole(AriaRole.Button,new(){Name="Cerrar ayuda de Descubrir",Exact=true});
            var closeBox=(await close.BoundingBoxAsync())!;
            Assert.True(closeBox.Y>=0 && closeBox.Y+closeBox.Height<=height,"The help dialog must escape the contained Discover screen.");
            await close.ClickAsync();
            using var saved=JsonDocument.Parse(await ReadHoyCatalog(page));Assert.Empty(saved.RootElement.GetProperty("outbox").EnumerateArray());
        },touch:true);
    }

    [Fact]
    public async Task DiscoverVoteControlsKeepTheirPlaceWhileDeckIsLoading()
    {
        await WithHoyPage(async(page,context,host,_)=>{
            // Extra accessory fixtures exercise the real bounded search's async
            // yields; no production delay or loading-state override is needed.
            await page.EvaluateAsync("""async()=>{const m=await import('/js/wardrobe-indexeddb.js');const c=JSON.parse(await m.read());for(let i=0;i<160;i++){const id='EXTRA'+i;c.state.garments[id]={...c.state.garments.W001,id,category:'Accesorio',photos:[]};}await m.saveSnapshot(JSON.stringify(c.state),JSON.stringify(c.outbox));}""");
            await ServeDiscoverStudioFixture(context);
            await page.GotoAsync(host.Url+"/descubrir");
            await Assertions.Expect(page.Locator("[data-discover-card]")).ToBeVisibleAsync();
            await page.EvaluateAsync("""()=>{window.discoverLoadingFrames=[];window.discoverLoadingObserver=new MutationObserver(()=>{if(!document.querySelector('.discover-loading'))return;const buttons=[...document.querySelectorAll('.discover-actions button')];const r=document.querySelector('.discover-actions')?.getBoundingClientRect();discoverLoadingFrames.push({count:buttons.length,disabled:buttons.every(b=>b.disabled),y:r?.y??0,height:r?.height??0});});discoverLoadingObserver.observe(document.querySelector('.discover-page'),{subtree:true,childList:true,attributes:true});}""");
            await page.GetByRole(AriaRole.Button,new(){Name="Ocasión para descubrir",Exact=true}).ClickAsync();
            await page.GetByRole(AriaRole.Group,new(){Name="Ocasión",Exact=true}).GetByRole(AriaRole.Button,new(){Name="Diario",Exact=true}).ClickAsync();
            await page.WaitForFunctionAsync("()=>discoverLoadingFrames.length>0");
            await Assertions.Expect(page.GetByRole(AriaRole.Button,new(){Name="Me gusta",Exact=true})).ToBeEnabledAsync();
            using var frames=JsonDocument.Parse(await page.EvaluateAsync<string>("discoverLoadingObserver.disconnect();JSON.stringify(discoverLoadingFrames)"));
            var after=(await page.Locator(".discover-actions").BoundingBoxAsync())!;
            Assert.NotEmpty(frames.RootElement.EnumerateArray());
            foreach(var frame in frames.RootElement.EnumerateArray())
            {
                Assert.Equal(3,frame.GetProperty("count").GetInt32());
                Assert.True(frame.GetProperty("disabled").GetBoolean());
                Assert.InRange(Math.Abs(frame.GetProperty("y").GetDouble()-after.Y),0,1);
                Assert.InRange(Math.Abs(frame.GetProperty("height").GetDouble()-after.Height),0,1);
            }
        },touch:true);
    }

    [Theory]
    [InlineData(390, 844, false)]
    [InlineData(375, 667, false)]
    [InlineData(320, 568, false)]
    [InlineData(844, 390, false)]
    [InlineData(1280, 800, false)]
    [InlineData(390, 844, true)]
    public async Task DiscoverEntireLookAndVoteControlsFitTheViewport(int width, int height, bool webkit)
    {
        await WithHoyPage(async (page, context, host, _) => {
            await page.SetViewportSizeAsync(width, height);
            await ServeDiscoverStudioFixture(context);
            await page.GotoAsync(host.Url + "/descubrir");
            await page.GetByRole(AriaRole.Button,new(){Name="Ocasión para descubrir",Exact=true}).WaitForAsync(new(){Timeout=20000});
            var card = page.Locator("[data-discover-card]");
            await Assertions.Expect(card).ToHaveAttributeAsync("data-arrived", "true");
            await Assertions.Expect(card.Locator("img")).ToHaveCountAsync(3);
            await page.WaitForFunctionAsync("()=>document.querySelector('[data-discover-card]').getAnimations().every(a=>a.playState==='finished')");
            var folder = Path.Combine(RepositoryRoot(), "artifacts", "discover-screen");
            Directory.CreateDirectory(folder);
            await page.ScreenshotAsync(new() { Path=Path.Combine(folder, $"{width}x{height}-{(webkit ? "webkit" : "chromium")}.png"), FullPage=true });
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollHeight<=innerHeight+1 && document.documentElement.scrollWidth<=innerWidth+1"), "Discover must fit the viewport without page scrolling.");
            var box = (await card.BoundingBoxAsync())!;
            Assert.True(box.Height >= Math.Min(190, height * .35), "The outfit must retain useful viewing space.");
            foreach (var image in await card.Locator("img").AllAsync())
            {
                var imageBox=(await image.BoundingBoxAsync())!;
                Assert.True(imageBox.Width>20 && imageBox.Height>20);
                Assert.InRange(imageBox.X, box.X, box.X+box.Width);
                Assert.True(imageBox.Y>=box.Y && imageBox.Y+imageBox.Height<=box.Y+box.Height+1);
                Assert.Equal("contain", await image.EvaluateAsync<string>("e=>getComputedStyle(e).objectFit"));
            }
            var navigation=(await page.GetByRole(AriaRole.Navigation,new(){Name="Navegación principal"}).BoundingBoxAsync())!;
            foreach(var action in await page.Locator(".discover-actions button").AllAsync())
            {
                var button=(await action.BoundingBoxAsync())!;
                Assert.True(button.Y>=0 && button.Y+button.Height<=height);
                Assert.True(button.Y>=box.Y+box.Height-1 || button.X>=box.X+box.Width-1, "Vote controls must remain separate from the outfit, below it or beside it in landscape.");
                Assert.True(button.Y+button.Height<=navigation.Y || button.Y>=navigation.Y+navigation.Height);
            }
            if (webkit) await page.Keyboard.PressAsync("PageDown");
            else await page.Mouse.WheelAsync(0,450);
            Assert.InRange(await page.EvaluateAsync<double>("scrollY"),0,1);
            using var saved=JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Empty(saved.RootElement.GetProperty("outbox").EnumerateArray());
        }, touch:width<1000, webkit:webkit);
    }

    [Fact]
    public async Task DiscoverPhotoBatchKeepsFramesAndControlsStillUntilEveryPhotoIsReady()
    {
        await WithHoyPage(async (page, context, host, _) => {
            var photosReady=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await context.RouteAsync("**/api/media/**",async route=>{
                await photosReady.Task;
                await route.FulfillAsync(new(){ContentType="image/svg+xml",Body="<svg xmlns='http://www.w3.org/2000/svg' width='160' height='200'><rect width='160' height='200' fill='#819181'/></svg>"});
            });
            try
            {
                await page.GotoAsync(host.Url+"/descubrir");
                var card=page.Locator("[data-discover-card]");
                await Assertions.Expect(card.Locator(".discover-photo-batch")).ToHaveAttributeAsync("aria-busy","true");
                await page.WaitForFunctionAsync("()=>document.querySelector('[data-discover-card]').getAnimations().every(a=>a.playState==='finished')");
                await Assertions.Expect(card.Locator("img")).ToHaveCountAsync(0);
                var before=await DiscoverGeometry(page);
                photosReady.TrySetResult();
                await Assertions.Expect(card.Locator("img")).ToHaveCountAsync(3);
                var after=await DiscoverGeometry(page);
                Assert.Equal(before.Length,after.Length);
                for(var i=0;i<before.Length;i++)for(var j=0;j<before[i].Length;j++)Assert.InRange(Math.Abs(before[i][j]-after[i][j]),0,1);
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollHeight<=innerHeight+1"));
            }
            finally { photosReady.TrySetResult(); }
        },touch:true);
    }

    private static Task<double[][]> DiscoverGeometry(IPage page) => page.EvaluateAsync<double[][]>("()=>[...document.querySelectorAll('[data-discover-card] .garment-image-frame,.discover-actions button')].map(e=>{const r=e.getBoundingClientRect();return[r.x,r.y,r.width,r.height];})");

    [Fact]
    public async Task DiscoverHelpReturnsFocusAndLeavingRestoresPageScrolling()
    {
        await WithHoyPage(async (page, context, host, _) => {
            await ServeDiscoverStudioFixture(context);
            await page.GotoAsync(host.Url+"/descubrir");
            var help=page.GetByRole(AriaRole.Button,new(){Name="Ayuda y detalles de Descubrir",Exact=true});
            await help.ClickAsync();
            var dialog=page.GetByRole(AriaRole.Dialog,new(){Name="Descubrir tu estilo",Exact=true});
            await Assertions.Expect(dialog).ToBeVisibleAsync();
            await Assertions.Expect(dialog.GetByText("Desliza hacia arriba para dar un superlike, sin mantener pulsado.",new(){Exact=true})).ToBeVisibleAsync();
            await page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(dialog).ToHaveCountAsync(0);
            await Assertions.Expect(help).ToBeFocusedAsync();
            await page.GetByRole(AriaRole.Navigation,new(){Name="Navegación principal"}).GetByRole(AriaRole.Link,new(){Name="Armario",Exact=true}).ClickAsync();
            await page.GetByRole(AriaRole.Heading,new(){Name="Elige con calma.",Exact=true}).WaitForAsync();
            await page.EvaluateAsync("document.querySelector('.wardrobe-surface').style.minHeight='1800px';scrollTo(0,100)");
            await page.WaitForFunctionAsync("()=>scrollY>20");
            using var saved=JsonDocument.Parse(await ReadHoyCatalog(page));
            Assert.Empty(saved.RootElement.GetProperty("outbox").EnumerateArray());
        },touch:true);
    }

    private static Task ServeDiscoverStudioFixture(IBrowserContext context) => context.RouteAsync("**/api/media/**", route=>route.FulfillAsync(new(){ContentType="image/svg+xml",Body="<svg xmlns='http://www.w3.org/2000/svg' width='160' height='200'><rect width='160' height='200' fill='#f4f0e8'/><path d='M48 25h64v150H48z' fill='#819181'/></svg>"}));
}
