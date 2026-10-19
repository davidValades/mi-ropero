using Microsoft.Playwright;
using Xunit;
namespace Wardrobe.Web.Tests;
public sealed partial class PublishedPwaOfflineTests
{
    [Theory]
    [InlineData(390, 844)]
    [InlineData(1280, 900)]
    public async Task StartupSkeletonReservesLoadedHomeGeometry(int width, int height)
    {
        await WithHoyPage(async (page, context, host, requests) =>
        {
            await page.SetViewportSizeAsync(width, height);
            await page.GetByRole(AriaRole.Heading, new() { Name = "¿Qué te pones hoy?", Exact = true }).WaitForAsync();
            await page.Locator("[data-today-outfit]").First.WaitForAsync();
            var loaded = await MeasureLoadedHomeGeometry(page);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var startupContext = await context.Browser!.NewContextAsync(new()
            {
                ServiceWorkers = ServiceWorkerPolicy.Block,
                ViewportSize = new() { Width = width, Height = height }
            });
            var startupPage = await startupContext.NewPageAsync();
            await startupPage.RouteAsync("**/_framework/blazor.webassembly.js", async route =>
            {
                await release.Task;
                await route.ContinueAsync();
            });

            try
            {
                await startupPage.GotoAsync(host.Url, new() { WaitUntil = WaitUntilState.Commit });
                await startupPage.Locator(".startup.loading-skeleton").WaitForAsync();
                var startup = await MeasureStartupGeometry(startupPage);
                var diagnostic = System.Text.Json.JsonSerializer.Serialize(new { width, height, startup, loaded });

                Assert.Equal(7, startup.Count);
                Assert.Equal(7, loaded.Count);
                foreach (var name in startup.Keys)
                {
                    Assert.True(startup[name] is not null, $"Startup skeleton is missing {name}. {diagnostic}");
                    Assert.True(loaded[name] is not null, $"Loaded Home is missing {name}. {diagnostic}");
                    AssertClose(startup[name]!, loaded[name]!, 4, diagnostic);
                }
            }
            finally { release.TrySetResult(); }
        });
    }

    [Fact] public async Task StartupSkeletonKeepsLayoutAndRevealsSavedWardrobe()
    {
        await WithHoyPage(async (page, context, host, requests) => {
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await page.RouteAsync("**/_framework/blazor.webassembly.js", async route => {
                await release.Task;
                await route.ContinueAsync();
            });
            try
            {
                await page.ReloadAsync(new() { WaitUntil = WaitUntilState.Commit });
                var skeleton = page.Locator(".startup.loading-skeleton");
                await Assertions.Expect(skeleton).ToBeVisibleAsync();
                await Assertions.Expect(skeleton).ToHaveAttributeAsync("aria-busy", "true");
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
                await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
                Assert.Equal("none", await page.Locator(".skeleton-block").First.EvaluateAsync<string>("e => getComputedStyle(e, '::after').animationName"));
                await CaptureToday(page, "startup-skeleton-390");
            }
            finally { release.TrySetResult(); }
            await page.GetByRole(AriaRole.Heading, new() { Name = "¿Qué te pones hoy?", Exact = true }).WaitForAsync();
            await Assertions.Expect(page.Locator(".loading-skeleton")).ToHaveCountAsync(0);
        });
    }

    [Fact] public async Task HoyMobileShellUsesFloatingFourDestinationNavigation()
    {
        await WithHoyPage(async (page, context, host, requests) => {
            await page.SetViewportSizeAsync(390, 844);
            var navigation = page.Locator(".app-navigation");
            await navigation.WaitForAsync();
            Assert.Equal(4, await navigation.GetByRole(AriaRole.Link).CountAsync());
            Assert.Equal(1, await navigation.Locator("[aria-current=page]").CountAsync());
            Assert.True(await navigation.GetByRole(AriaRole.Link).EvaluateAllAsync<bool>("els=>els.every(e=>e.getBoundingClientRect().height>=44)"));
            Assert.True(await navigation.EvaluateAsync<bool>("e=>{const r=e.getBoundingClientRect(),s=getComputedStyle(e);return r.bottom<innerHeight-6&&parseFloat(s.borderTopLeftRadius)>=16;}"));
            var css = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "src", "Wardrobe.Web", "wwwroot", "css", "app.css"));
            Assert.Contains("@supports not ((backdrop-filter: blur(1px)) or (-webkit-backdrop-filter: blur(1px)))", css);
            Assert.Contains(".app-navigation { background: #fffdf9; }", css);
            await CaptureToday(page, "mobile-shell-390");
            await page.EvaluateAsync("window.scrollTo(0, 150)");
            await Assertions.Expect(navigation).Not.ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-scroll-hidden"));
            await page.EvaluateAsync("window.scrollTo(0, 300)");
            await Assertions.Expect(navigation).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-scroll-hidden"));
            await page.EvaluateAsync("window.scrollTo(0, 160)");
            await Assertions.Expect(navigation).Not.ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-scroll-hidden"));
            await page.EvaluateAsync("window.scrollTo(0, 0)");
            await Assertions.Expect(navigation).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("has-gesture"));
            var home = await navigation.Locator("a").Nth(0).BoundingBoxAsync();
            var wardrobe = await navigation.Locator("a").Nth(1).BoundingBoxAsync();
            Assert.NotNull(home);
            Assert.NotNull(wardrobe);
            var x = home.X + home.Width / 2;
            var y = home.Y + home.Height / 2;
            await page.Mouse.MoveAsync(x, y);
            await page.Mouse.DownAsync();
            await page.Mouse.MoveAsync(wardrobe.X + wardrobe.Width / 2, y, new() { Steps = 10 });
            Assert.Contains("is-dragging", await navigation.GetAttributeAsync("class"));
            Assert.EndsWith("/", page.Url);
            await page.Mouse.UpAsync();
            await page.WaitForURLAsync("**/armario");
            await Assertions.Expect(navigation.Locator("a[aria-current=page]")).ToHaveAttributeAsync("href", "/armario");
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).WaitForAsync();
            var actions = page.Locator(".catalog-actions button");
            Assert.True(await actions.EvaluateAllAsync<bool>("els => els.length < 2 || els[1].getBoundingClientRect().left >= els[0].getBoundingClientRect().right + 5 || els[1].getBoundingClientRect().top >= els[0].getBoundingClientRect().bottom + 5"));
            await page.SetViewportSizeAsync(844, 390);
            await CaptureToday(page, "mobile-shell-landscape");
        });
    }

    [Fact] public async Task HoyGapNavigationAndReadonlyModalRemainUsable()
    {
        await WithGapPage(async (page, context, host, requests) => {
            var errors = new List<string>(); page.PageError += (_, error) => errors.Add(error);
            foreach (var size in new[] { (360,800), (390,844), (768,1024), (844,390) })
            {
                await page.SetViewportSizeAsync(size.Item1,size.Item2);
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= document.documentElement.clientWidth"));
                await page.GetByRole(AriaRole.Button,new() { Name="Ver por qué",Exact=true }).First.ClickAsync();
                var dialog = page.Locator("#gap-idea-dialog"); await dialog.WaitForAsync();
                Assert.True(await dialog.Locator("button").EvaluateAllAsync<bool>("els=>els.every(e=>e.getBoundingClientRect().height>=44)"));
                await CaptureToday(page,$"hoy-gap-{size.Item1}-{size.Item2}");
                await page.Keyboard.PressAsync("Escape");
            }
            await page.SetViewportSizeAsync(390,400);
            await page.EvaluateAsync("document.documentElement.style.fontSize='200%'");
            await page.GetByRole(AriaRole.Button,new() { Name="Ver por qué",Exact=true }).First.ClickAsync();
            await page.Locator("#gap-idea-dialog [data-real-garment-id]").Last.ScrollIntoViewIfNeededAsync();
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= document.documentElement.clientWidth"));
            await CaptureToday(page,"hoy-gap-large-text");
            await page.Keyboard.PressAsync("Escape"); Assert.Empty(errors);
        });
    }
    [Fact] public async Task HoyMobileNavigationAndModalRemainUsable()
    {
        await WithHoyPage(async (page, context, host, requests) => {
            await page.Locator("[data-today-outfit]").First.WaitForAsync();
            Assert.Equal(4, await page.Locator(".app-navigation a").CountAsync());
            Assert.Equal("Inicio", await page.Locator(".app-navigation [aria-current=page]").InnerTextAsync());
            foreach (var size in new[] { (360,800), (390,844), (768,1024), (844,390) })
            {
                await page.SetViewportSizeAsync(size.Item1,size.Item2);
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= document.documentElement.clientWidth"));
                Assert.True(await page.Locator(".app-navigation a").EvaluateAllAsync<bool>("els=>els.every(e=>e.getBoundingClientRect().height>=44)"));
                await CaptureToday(page,$"hoy-{size.Item1}-{size.Item2}");
            }
            await page.SetViewportSizeAsync(390,844);
            await page.EvaluateAsync("document.documentElement.style.fontSize='200%'");
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= document.documentElement.clientWidth"));
            await CaptureToday(page,"hoy-large-text");
            await page.Locator("[data-today-outfit]").First.ClickAsync();
            var dialog = page.Locator("#today-outfit-dialog"); await dialog.WaitForAsync();
            await page.Keyboard.PressAsync("Tab");
            Assert.True(await page.EvaluateAsync<bool>("document.querySelector('#today-outfit-dialog').contains(document.activeElement)"));
            await dialog.GetByLabel("Nombre del outfit").FillAsync("Teclado");
            await page.SetViewportSizeAsync(390,400);
            var save = dialog.GetByRole(AriaRole.Button,new() { Name="Guardar outfit", Exact=true });
            await save.ScrollIntoViewIfNeededAsync();
            await CaptureToday(page,"hoy-modal-keyboard");
            var geometry = await save.EvaluateAsync<string>("e=>JSON.stringify({save:e.getBoundingClientRect(),bar:document.querySelector('.editor-combination-bar').getBoundingClientRect(),dialog:document.querySelector('#today-outfit-dialog').getBoundingClientRect()})");
            Assert.True(await save.EvaluateAsync<bool>("e=>{const r=e.getBoundingClientRect(); const bar=document.querySelector('.editor-combination-bar').getBoundingClientRect(); return r.top>=0 && r.bottom<=bar.top+1;}"), geometry);
            await page.Keyboard.PressAsync("Escape");
            await dialog.GetByRole(AriaRole.Button,new() { Name="Descartar cambios", Exact=true }).ClickAsync();
            await Assertions.Expect(page.Locator("#today-outfit-dialog")).ToHaveCountAsync(0);
            var capture = Path.Combine(RepositoryRoot(),"artifacts","today-tests","hoy-mobile.png");
            Directory.CreateDirectory(Path.GetDirectoryName(capture)!);
            await page.SetViewportSizeAsync(390,844); await page.EvaluateAsync("document.documentElement.style.fontSize='100%'");
            await page.ScreenshotAsync(new() { Path=capture, FullPage=true });
        });
    }
    private static async Task CaptureToday(IPage page,string name)
    {
        var path=Path.Combine(RepositoryRoot(),"artifacts","today-tests",name+".png");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await page.ScreenshotAsync(new() { Path=path,FullPage=true });
    }

    private static async Task<Dictionary<string, double[]?>> MeasureStartupGeometry(IPage page) =>
        await MeasureGeometry(page, new Dictionary<string, string>
        {
            ["header"] = ".startup-shell-header",
            ["heading"] = ".startup .today-heading",
            ["quickActions"] = ".startup .today-shortcuts",
            ["weather"] = ".startup .today-weather",
            ["sectionHeading"] = ".startup .today-section-heading",
            ["filters"] = ".startup .today-occasions",
            ["outfits"] = ".startup .today-outfits"
        });

    private static async Task<Dictionary<string, double[]?>> MeasureLoadedHomeGeometry(IPage page) =>
        await MeasureGeometry(page, new Dictionary<string, string>
        {
            ["header"] = ".app-header",
            ["heading"] = ".today-heading",
            ["quickActions"] = ".home-quick-actions",
            ["weather"] = ".today-weather",
            ["sectionHeading"] = ".today-section-heading",
            ["filters"] = ".today-occasions",
            ["outfits"] = ".today-outfits"
        });

    private static async Task<Dictionary<string, double[]?>> MeasureGeometry(IPage page, Dictionary<string, string> selectors)
    {
        var serialized = System.Text.Json.JsonSerializer.Serialize(selectors);
        var measurement = await page.EvaluateAsync<string>($$"""
            () => {
                const selectors = {{serialized}};
                return JSON.stringify(Object.fromEntries(Object.entries(selectors).map(([name, selector]) => {
                const element = document.querySelector(selector);
                if (!element) return [name, null];
                const box = element.getBoundingClientRect();
                return [name, [box.x, box.y, box.width, box.height]];
                })));
            }
            """);
        return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, double[]?>>(measurement) ?? [];
    }

    private static void AssertClose(double[] startup, double[] loaded, double tolerance, string diagnostic)
    {
        Assert.Equal(4, startup.Length); Assert.Equal(4, loaded.Length);
        Assert.True(Math.Abs(startup[0] - loaded[0]) <= tolerance, diagnostic);
        Assert.True(Math.Abs(startup[1] - loaded[1]) <= tolerance, diagnostic);
        Assert.True(Math.Abs(startup[2] - loaded[2]) <= tolerance, diagnostic);
        Assert.True(Math.Abs(startup[3] - loaded[3]) <= tolerance, diagnostic);
    }
}
