using System.Diagnostics;
using System.Text.Json;
using Microsoft.Playwright;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task SettingsShowsLocalControlsBeforeSyncOnDirectEntryAndTabReturn()
    {
        await WithLoadingPage(async (page, _, host) =>
        {
            var heading = page.GetByRole(AriaRole.Heading, new() { Name = "A tu manera.", Exact = true });
            var settings = page.GetByRole(AriaRole.Link, new() { Name = "Ajustes", Exact = true });
            var first = await ObserveAsync(async () => { await page.GotoAsync(host.Url + "/ajustes"); });
            var documentStart = await page.EvaluateAsync<double>("performance.timeOrigin");

            await page.GetByRole(AriaRole.Navigation, new() { Name = "Navegación principal" })
                .GetByRole(AriaRole.Link, new() { Name = "Armario", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Elige con calma.", Exact = true }).WaitForAsync();
            await Assertions.Expect(heading).ToHaveCountAsync(0);
            await Assertions.Expect(page.Locator(".sync-pill")).ToHaveTextAsync("Al día");

            var returning = await ObserveAsync(() => settings.ClickAsync());
            Assert.Equal(documentStart, await page.EvaluateAsync<double>("performance.timeOrigin"));
            var artifacts = Path.Combine(RepositoryRoot(), "artifacts", "settings-loading");
            Directory.CreateDirectory(artifacts);
            await File.WriteAllTextAsync(Path.Combine(artifacts, "browser-timing.json"),
                JsonSerializer.Serialize(new
                {
                    first = new { first.BeforeSync, first.Milliseconds },
                    returning = new { returning.BeforeSync, returning.Milliseconds }
                }));
            Assert.True(first.BeforeSync, $"Direct entry stayed blocked by sync for {first.Milliseconds:F0} ms.");
            Assert.True(returning.BeforeSync, $"Tab return stayed blocked by sync for {returning.Milliseconds:F0} ms.");

            async Task<(bool BeforeSync, double Milliseconds)> ObserveAsync(Func<Task> navigate)
            {
                const string pullUrl = "**/api/sync/pull?**";
                var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var requests = 0;
                Func<IRoute, Task> holdPull = async route =>
                {
                    Interlocked.Increment(ref requests);
                    entered.TrySetResult();
                    await release.Task;
                    await route.ContinueAsync();
                };
                await page.RouteAsync(pullUrl, holdPull);
                try
                {
                    var timer = Stopwatch.StartNew();
                    await navigate();
                    var paint = heading.WaitForAsync();
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
                    var beforeSync = await Task.WhenAny(paint, Task.Delay(TimeSpan.FromSeconds(3))) == paint;
                    if (!beforeSync) release.TrySetResult();
                    await paint;
                    var milliseconds = timer.Elapsed.TotalMilliseconds;
                    if (beforeSync)
                    {
                        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Fotos en este dispositivo", Exact = true })).ToBeVisibleAsync();
                        await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "Seguridad y dispositivos", Exact = true })).ToBeVisibleAsync();
                        await Assertions.Expect(page.Locator(".settings-surface .sync-pill")).ToHaveAttributeAsync("aria-busy", "true");
                        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Sincronizando…", Exact = true })).ToBeDisabledAsync();
                    }
                    release.TrySetResult();
                    await Assertions.Expect(page.Locator(".settings-surface .sync-pill")).ToHaveTextAsync("Al día");
                    await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Sincronizar ahora", Exact = true })).ToBeEnabledAsync();
                    Assert.Equal(1, requests);
                    return (beforeSync, milliseconds);
                }
                finally
                {
                    release.TrySetResult();
                    await page.UnrouteAsync(pullUrl, holdPull);
                }
            }
        });
    }

    [Fact]
    public async Task SettingsDoesNotShowPreviousSuccessWhenLocalSyncReadFails()
    {
        await WithLoadingPage(async (page, _, host) =>
        {
            await page.RouteAsync("**/js/wardrobe-indexeddb.js", async route =>
            {
                var response = await route.FetchAsync();
                var script = await response.TextAsync();
                const string declaration = "export async function read() {";
                Assert.Contains(declaration, script);
                await route.FulfillAsync(new()
                {
                    Response = response,
                    Body = script.Replace(declaration, declaration + """
                        if (sessionStorage.getItem('testFailSettingsSyncRead') === '1') {
                            sessionStorage.removeItem('testFailSettingsSyncRead');
                            throw new DOMException('PRIVATE_SETTINGS_READ_FAILURE', 'InvalidStateError');
                        }
                        """)
                });
            });
            await page.GotoAsync(host.Url + "/ajustes");
            var pill = page.Locator(".settings-surface .sync-pill");
            var retry = page.GetByRole(AriaRole.Button, new() { Name = "Sincronizar ahora", Exact = true });
            await Assertions.Expect(pill).ToHaveTextAsync("Al día");
            await page.EvaluateAsync("sessionStorage.setItem('testFailSettingsSyncRead', '1')");

            await retry.ClickAsync();

            await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("No se pudo sincronizar ahora");
            await Assertions.Expect(pill).ToHaveTextAsync("Revisa la sincronización");
            await Assertions.Expect(page.Locator("body")).Not.ToContainTextAsync("PRIVATE_SETTINGS_READ_FAILURE");
            await retry.ClickAsync();
            await Assertions.Expect(pill).ToHaveTextAsync("Al día");
        });
    }

    [Fact]
    public async Task SettingsClosesPrivateControlsOnCrossTabSignOutWhileSyncWaits()
    {
        await WithLoadingPage(async (page, context, host) =>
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
                await page.GotoAsync(host.Url + "/ajustes");
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
                await Assertions.Expect(page.Locator(".settings-surface")).ToBeVisibleAsync();
                var other = await context.NewPageAsync();
                await other.GotoAsync(host.Url + "/icon.svg");
                await other.EvaluateAsync("async () => (await import('/js/wardrobe-indexeddb.js')).clearForSignOut()");
                await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Inicia sesión para abrir ajustes.", Exact = true })).ToBeVisibleAsync();
                await Assertions.Expect(page.Locator(".settings-surface")).ToHaveCountAsync(0);
                Assert.False(release.Task.IsCompleted);
                Assert.Equal(JsonValueKind.Null, (await ReadLocalEnvelope(page)).GetProperty("state").ValueKind);
            }
            finally { release.TrySetResult(); }
        });
    }
}
