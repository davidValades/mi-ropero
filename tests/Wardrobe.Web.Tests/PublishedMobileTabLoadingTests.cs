using System.Diagnostics;
using System.Text.Json;
using Microsoft.Playwright;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Theory]
    [InlineData("/armario", ".family-grid", "Armario", false)]
    [InlineData("/descubrir", "[data-discover-card][data-arrived=true]", "Descubrir", false)]
    [InlineData("/outfits", "#outfits-saved-panel", "Mis outfits", false)]
    [InlineData("/armario", ".family-grid", "Armario", true)]
    [InlineData("/descubrir", "[data-discover-card][data-arrived=true]", "Descubrir", true)]
    public async Task MobileTabOpensFromLocalCatalogBeforeSyncOnEntryAndReturn(string path, string selector, string label, bool webkit)
    {
        await WithHoyPage(async (page, _, host, _) =>
        {
            var nav = page.GetByRole(AriaRole.Navigation, new() { Name = "Navegación principal" });
            var content = page.Locator(selector);
            var first = await ObserveAsync(() => page.GotoAsync(host.Url + path));
            var documentStart = await page.EvaluateAsync<double>("performance.timeOrigin");
            await nav.Locator("a[href='/ajustes']").ClickAsync();
            await Assertions.Expect(page.Locator(".settings-surface")).ToBeVisibleAsync();
            await Assertions.Expect(content).ToHaveCountAsync(0);

            var returning = await ObserveAsync(() => nav.GetByRole(AriaRole.Link, new() { Name = label, Exact = true }).ClickAsync());
            Assert.Equal(documentStart, await page.EvaluateAsync<double>("performance.timeOrigin"));
            var directory = Path.Combine(RepositoryRoot(), "artifacts", "mobile-tab-loading");
            Directory.CreateDirectory(directory);
            var engine = webkit ? "-webkit" : "";
            await File.WriteAllTextAsync(Path.Combine(directory, path.TrimStart('/') + engine + "-timing.json"),
                JsonSerializer.Serialize(new
                {
                    first = new { first.BeforeSync, first.Milliseconds },
                    returning = new { returning.BeforeSync, returning.Milliseconds }
                }));
            Assert.True(first.BeforeSync, $"Direct entry waited for the sync response ({first.Milliseconds:F0} ms).");
            Assert.True(returning.BeforeSync, $"Returning via the tab bar waited for the sync response ({returning.Milliseconds:F0} ms).");

            async Task<(bool BeforeSync, double Milliseconds)> ObserveAsync(Func<Task> navigate)
            {
                const string pullUrl = "**/api/sync/pull?**";
                var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Func<IRoute, Task> holdPull = async route =>
                {
                    entered.TrySetResult();
                    await release.Task;
                    await route.FulfillAsync(new() { Status = 503, Body = "Unavailable" });
                };
                await page.RouteAsync(pullUrl, holdPull);
                try
                {
                    var timer = Stopwatch.StartNew();
                    await navigate();
                    var paint = MeasureContentAsync();
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
                    var beforeSync = await Task.WhenAny(paint, Task.Delay(TimeSpan.FromSeconds(3))) == paint;
                    if (!beforeSync) release.TrySetResult();
                    return (beforeSync, await paint);

                    async Task<double> MeasureContentAsync()
                    {
                        await content.WaitForAsync(new() { Timeout = 15_000 });
                        return timer.Elapsed.TotalMilliseconds;
                    }
                }
                finally
                {
                    release.TrySetResult();
                    await page.UnrouteAsync(pullUrl, holdPull);
                }
            }
        }, touch: true, webkit: webkit);
    }

    [Theory]
    [InlineData("/descubrir", "[data-discover-card]")]
    [InlineData("/outfits", "#outfits-saved-panel")]
    public async Task MobileTabClosesPrivateContentOnCrossTabSignOutWhileSyncWaits(string path, string selector)
    {
        await WithHoyPage(async (page, context, host, _) =>
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await page.RouteAsync("**/api/sync/pull?**", async route =>
            {
                entered.TrySetResult();
                await release.Task;
                try { await route.ContinueAsync(); }
                catch (PlaywrightException) { }
            });
            try
            {
                await page.GotoAsync(host.Url + path);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
                await Assertions.Expect(page.Locator(selector)).ToBeVisibleAsync();

                var other = await context.NewPageAsync();
                await other.GotoAsync(host.Url + "/icon.svg");
                await other.EvaluateAsync("async () => (await import('/js/wardrobe-indexeddb.js')).clearForSignOut()");

                await Assertions.Expect(page.Locator(selector)).ToHaveCountAsync(0);
                await Assertions.Expect(page.Locator(".empty-state a[href='/signin']")).ToBeVisibleAsync();
                Assert.False(release.Task.IsCompleted);
            }
            finally { release.TrySetResult(); }
        }, touch: true);
    }

    [Fact]
    public async Task DiscoverReturnsQuicklyWithEightyGarmentsAndSlowSync()
    {
        await WithHoyPage(async (page, context, host, _) =>
        {
            await page.Locator("[data-today-dashboard]").WaitForAsync();
            await SeedEightyGarmentsAsync(page);
            var cpu = await context.NewCDPSessionAsync(page);
            await cpu.SendAsync("Emulation.setCPUThrottlingRate", new Dictionary<string, object> { ["rate"] = 4 });

            var card = page.Locator("[data-discover-card][data-arrived=true]");
            var stopwatch = Stopwatch.StartNew();
            await page.GotoAsync(host.Url + "/descubrir");
            await card.WaitForAsync(new() { Timeout = 25_000 });
            var firstMs = stopwatch.Elapsed.TotalMilliseconds;
            var firstCard = await card.GetAttributeAsync("data-discover-card");
            var documentStart = await page.EvaluateAsync<double>("performance.timeOrigin");

            var nav = page.GetByRole(AriaRole.Navigation, new() { Name = "Navegación principal" });
            await nav.Locator("a[href='/armario']").ClickAsync();
            await page.Locator(".family-grid").WaitForAsync();
            await Assertions.Expect(card).ToHaveCountAsync(0);

            stopwatch.Restart();
            await nav.Locator("a[href='/descubrir']").ClickAsync();
            await card.WaitForAsync();
            var returnMs = stopwatch.Elapsed.TotalMilliseconds;
            Assert.Equal(documentStart, await page.EvaluateAsync<double>("performance.timeOrigin"));
            await Assertions.Expect(card).ToHaveAttributeAsync("data-discover-card", firstCard!);

            var directory = Path.Combine(RepositoryRoot(), "artifacts", "mobile-tab-loading");
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(Path.Combine(directory, "descubrir-80-garments.json"),
                JsonSerializer.Serialize(new { garments = 80, cpuThrottling = 4, firstMs, returnMs }));
            Assert.InRange(firstMs, 0, 12000);
            Assert.InRange(returnMs, 0, 1500);
        }, slowSync: true, touch: true);
    }
}
