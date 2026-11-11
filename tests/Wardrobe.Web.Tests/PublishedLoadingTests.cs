using System.Diagnostics;
using System.Text.Json;
using Microsoft.Playwright;
using Wardrobe.Contracts;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Theory]
    [InlineData("/armario", "Elige con calma.", "#garment-W002")]
    [InlineData("/crear-outfit", "Empieza por una prenda.", "#base-W002")]
    public async Task LocalCatalogCanBeUsedBeforeBackgroundSyncCompletes(string path, string heading, string card)
    {
        await WithLoadingPage(async (page, context, host) =>
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await page.RouteAsync("**/health", async route =>
            {
                entered.TrySetResult();
                await release.Task;
                await route.ContinueAsync();
            });
            try
            {
                var timer = Stopwatch.StartNew();
                await page.GotoAsync(host.Url + path);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
                await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = heading, Exact = true })).ToBeVisibleAsync();
                await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
                await Assertions.Expect(page.Locator(card)).ToBeVisibleAsync();
                Assert.False(release.Task.IsCompleted);
                await page.Locator(card).ClickAsync();
                await Assertions.Expect(page.Locator(path == "/armario" ? "#garment-dialog" : "[data-outfit-preview]")).ToBeVisibleAsync();
                Directory.CreateDirectory(Path.Combine(RepositoryRoot(), "artifacts"));
                await File.AppendAllTextAsync(Path.Combine(RepositoryRoot(), "artifacts", "web-loading-timing.txt"),
                    $"{path}: local catalog opened and selected in {timer.ElapsedMilliseconds}ms while health remained held{Environment.NewLine}");
            }
            finally { release.TrySetResult(); }
        });
    }

    [Fact]
    public async Task GarmentSaveSurvivesAnAlreadyRunningBackgroundPull()
    {
        await WithLoadingPage(async (page, context, host) =>
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await page.RouteAsync("**/api/sync/pull?**", async route =>
            {
                entered.TrySetResult();
                await release.Task;
                await route.ContinueAsync();
            });
            try
            {
                await page.ReloadAsync();
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
                await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
                await page.Locator("#garment-W002").ClickAsync();
                await page.GetByRole(AriaRole.Button, new() { Name = "Completar datos", Exact = true }).ClickAsync();
                await page.GetByLabel("Talla", new() { Exact = true }).FillAsync("XL");
                await page.GetByRole(AriaRole.Button, new() { Name = "Guardar información", Exact = true }).ClickAsync();
                await Assertions.Expect(page.Locator(".garment-metadata-editor")).ToHaveCountAsync(0);
                var before = await ReadLocalEnvelope(page);
                var operation = Assert.Single(before.GetProperty("outbox").EnumerateArray()).GetRawText();
                await Assertions.Expect(page.Locator(".sync-pill")).ToHaveAttributeAsync("aria-busy", "true");
                release.TrySetResult();
                await Assertions.Expect(page.Locator(".sync-pill")).ToHaveAttributeAsync("aria-busy", "false");
                await page.GetByText("1 cambio pendiente", new() { Exact = true }).WaitForAsync();
                var after = await ReadLocalEnvelope(page);
                Assert.Equal("XL", after.GetProperty("state").GetProperty("garments").GetProperty("W002").GetProperty("size").GetString());
                Assert.Equal(operation, Assert.Single(after.GetProperty("outbox").EnumerateArray()).GetRawText());
                await Assertions.Expect(page.Locator(".garment-information")).ToContainTextAsync("XL");
                await Assertions.Expect(page.Locator("#blazor-error-ui")).Not.ToBeVisibleAsync();
            }
            finally { release.TrySetResult(); }
        });
    }

    [Fact]
    public async Task OutfitDraftSurvivesBackgroundSyncWithoutReplacingTheSelection()
    {
        await WithLoadingPage(async (page, context, host) =>
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await page.RouteAsync("**/api/sync/pull?**", async route =>
            {
                entered.TrySetResult();
                await release.Task;
                await route.ContinueAsync();
            });
            try
            {
                await page.GotoAsync(host.Url + "/crear-outfit");
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
                await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
                await page.Locator("#base-W002").ClickAsync();
                await page.Locator("[data-outfit-preview]").WaitForAsync();
                await page.GetByLabel("Nombre del outfit").FillAsync("Mi borrador sin esperar a la red");
                var ids = await page.Locator("[data-outfit-preview] [data-garment-id]").EvaluateAllAsync<string[]>("els => els.map(e => e.dataset.garmentId)");
                await Assertions.Expect(page.Locator(".sync-pill")).ToHaveAttributeAsync("aria-busy", "true");
                release.TrySetResult();
                await Assertions.Expect(page.Locator(".sync-pill")).ToHaveAttributeAsync("aria-busy", "false");
                await page.GetByText("Al día", new() { Exact = true }).WaitForAsync();
                await Assertions.Expect(page.GetByLabel("Nombre del outfit")).ToHaveValueAsync("Mi borrador sin esperar a la red");
                Assert.Equal(ids, await page.Locator("[data-outfit-preview] [data-garment-id]").EvaluateAllAsync<string[]>("els => els.map(e => e.dataset.garmentId)"));
                await Assertions.Expect(page.Locator("[data-slot='Bottoms']")).ToHaveAttributeAsync("data-garment-id", "W002");
                var stored = await ReadLocalEnvelope(page);
                Assert.DoesNotContain(stored.GetProperty("state").GetProperty("outfits").EnumerateObject(), o => o.Value.GetProperty("name").GetString() == "Mi borrador sin esperar a la red");
            }
            finally { release.TrySetResult(); }
        });
    }

    [Theory]
    [InlineData("/armario")]
    [InlineData("/crear-outfit")]
    public async Task BackgroundSyncCannotRestoreCatalogAfterSignOut(string path)
    {
        await WithLoadingPage(async (page, context, host) =>
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await page.RouteAsync("**/api/sync/pull?**", async route =>
            {
                entered.TrySetResult();
                await release.Task;
                await route.ContinueAsync();
            });
            try
            {
                await page.GotoAsync(host.Url + path);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
                await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
                await page.Locator(path == "/armario" ? "#garment-W002" : "#base-W002").ClickAsync();
                await page.Locator(path == "/armario" ? "#garment-dialog" : "[data-outfit-preview]").WaitForAsync();
                var other = await context.NewPageAsync();
                await other.GotoAsync(host.Url + "/icon.svg");
                await other.EvaluateAsync("async () => (await import('/js/wardrobe-indexeddb.js')).clearForSignOut()");
                var signIn = page.GetByRole(AriaRole.Link, new() { Name = "Entrar", Exact = true });
                await Assertions.Expect(signIn).ToBeVisibleAsync();
                await Assertions.Expect(signIn).ToHaveAttributeAsync("href", "/signin");
                await Assertions.Expect(page.Locator(".catalog-browser")).ToHaveCountAsync(0);
                await Assertions.Expect(page.Locator("#garment-dialog, [data-outfit-preview]")).ToHaveCountAsync(0);
                Assert.False(release.Task.IsCompleted, "La vista privada debe cerrarse antes de que responda la API.");
                var stored = await ReadLocalEnvelope(page);
                Assert.Equal(JsonValueKind.Null, stored.GetProperty("state").ValueKind);
            }
            finally { release.TrySetResult(); }
        });
    }

    [Fact]
    public async Task HomeQuickActionsAndWeatherRenderBeforeInitialRecommendations()
    {
        await WithLoadingPage(async (page, context, host) =>
        {
            // Observe the first local dashboard DOM, not a later weather/sync recomputation.
            await page.AddInitScriptAsync("""
                new MutationObserver((_, observer) => {
                    if (!document.querySelector('.home-quick-actions') || !document.querySelector('[data-weather-summary]')) return;
                    sessionStorage.setItem('first-home-render', JSON.stringify({
                        weather: !!document.querySelector('[data-weather-summary]'),
                        preparing: [...document.querySelectorAll('[role=status]')].some(e => e.textContent.includes('Preparando combinaciones')),
                        cards: document.querySelectorAll('[data-today-outfit]').length
                    }));
                    observer.disconnect();
                }).observe(document, {childList:true, subtree:true});
                """);
            await page.RouteAsync("**/health", route => route.FulfillAsync(new() { Status = 503, Body = "Unavailable" }));
            await page.GotoAsync(host.Url);
            await page.Locator(".home-quick-actions").WaitForAsync();
            await page.WaitForFunctionAsync("sessionStorage.getItem('first-home-render') !== null");
            using var first = JsonDocument.Parse(await page.EvaluateAsync<string>("sessionStorage.getItem('first-home-render')"));
            await Assertions.Expect(page.Locator("[data-weather-summary]")).ToBeVisibleAsync();
            Assert.True(first.RootElement.GetProperty("preparing").GetBoolean(), first.RootElement.GetRawText());
            Assert.Equal(0, first.RootElement.GetProperty("cards").GetInt32());
            await page.Locator("[data-today-outfit]").First.WaitForAsync();
            Assert.InRange(await page.Locator("[data-today-outfit]").CountAsync(), 1, 3);
            await Assertions.Expect(page.Locator("#blazor-error-ui")).Not.ToBeVisibleAsync();
        });
    }

    [Fact]
    public async Task HomeRejectsRevokedSessionWithoutDeletingPendingLocalChanges()
    {
        await WithLoadingPage(async (page, context, host) =>
        {
            const string outfitId = "pending-before-revocation";
            var operation = WebFixtures.SavedOutfitOperation() with
            {
                DeviceId = host.DeviceId,
                EntityId = outfitId,
                PayloadJson = JsonSerializer.Serialize(new OutfitSnapshot(outfitId, "Pendiente local", ["W001", "W002", "W003"], false, 0), new JsonSerializerOptions(JsonSerializerDefaults.Web))
            };
            await page.EvaluateAsync("async operation => (await import('/js/wardrobe-indexeddb.js')).enqueue(operation)",
                JsonSerializer.Serialize(operation, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
            await page.RouteAsync("**/api/sync/pull?**", route => route.FulfillAsync(new()
            {
                Status = 401, ContentType = "application/json",
                Body = """{"code":"device_session_required","message":"Private server detail"}"""
            }));
            var before = await ReadLocalEnvelope(page);
            var pending = Assert.Single(before.GetProperty("outbox").EnumerateArray()).GetRawText();
            await page.GotoAsync(host.Url);
            await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Tu armario, también fuera de casa.", Exact = true })).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator("[data-today-dashboard], .home-quick-actions, [data-today-outfit]")).ToHaveCountAsync(0);
            var after = await ReadLocalEnvelope(page);
            Assert.Equal(before.GetProperty("state").GetProperty("deviceId").GetString(), after.GetProperty("state").GetProperty("deviceId").GetString());
            Assert.Equal(pending, Assert.Single(after.GetProperty("outbox").EnumerateArray()).GetRawText());
            await Assertions.Expect(page.Locator("body")).Not.ToContainTextAsync("Private server detail");
        });
    }

    [Fact]
    public async Task UnsavedGarmentFieldsSurviveBackgroundSyncCompletion()
    {
        await WithLoadingPage(async (page, context, host) =>
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await page.RouteAsync("**/api/sync/pull?**", async route =>
            {
                entered.TrySetResult();
                await release.Task;
                await route.ContinueAsync();
            });
            try
            {
                await page.ReloadAsync();
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
                await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
                await page.Locator("#garment-W002").ClickAsync();
                await page.GetByRole(AriaRole.Button, new() { Name = "Completar datos", Exact = true }).ClickAsync();
                await page.GetByLabel("Talla", new() { Exact = true }).FillAsync("XL");
                await Assertions.Expect(page.Locator(".sync-pill")).ToHaveAttributeAsync("aria-busy", "true");
                release.TrySetResult();
                await Assertions.Expect(page.Locator(".sync-pill")).ToHaveAttributeAsync("aria-busy", "false");
                await Assertions.Expect(page.GetByLabel("Talla", new() { Exact = true })).ToHaveValueAsync("XL");
                var unchanged = await ReadLocalEnvelope(page);
                Assert.Equal("L", unchanged.GetProperty("state").GetProperty("garments").GetProperty("W002").GetProperty("size").GetString());
                Assert.Empty(unchanged.GetProperty("outbox").EnumerateArray());
                await page.GetByRole(AriaRole.Button, new() { Name = "Guardar información", Exact = true }).ClickAsync();
                await Assertions.Expect(page.Locator(".garment-metadata-editor")).ToHaveCountAsync(0);
                var saved = await ReadLocalEnvelope(page);
                Assert.Equal("XL", saved.GetProperty("state").GetProperty("garments").GetProperty("W002").GetProperty("size").GetString());
                Assert.Single(saved.GetProperty("outbox").EnumerateArray());
            }
            finally { release.TrySetResult(); }
        });
    }

    [Theory]
    [InlineData("/armario", 503)]
    [InlineData("/crear-outfit", 503)]
    [InlineData("/armario", 401)]
    [InlineData("/crear-outfit", 401)]
    public async Task BackgroundFailureDistinguishesUnavailableServerFromRevokedAccess(string path, int status)
    {
        await WithLoadingPage(async (page, context, host) =>
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await page.RouteAsync("**/api/sync/pull?**", async route =>
            {
                entered.TrySetResult();
                await release.Task;
                await route.FulfillAsync(new() { Status = status, ContentType = "application/json",
                    Body = status == 401 ? """{"code":"device_session_required","message":"Private server detail"}""" : """{"code":"unavailable","message":"Private server detail"}""" });
            });
            try
            {
                await page.GotoAsync(host.Url + path);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
                await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).WaitForAsync();
                release.TrySetResult();
                if (status == 401)
                {
                    var signIn = page.GetByRole(AriaRole.Link, new() { Name = "Entrar", Exact = true });
                    await Assertions.Expect(signIn).ToBeVisibleAsync();
                    await Assertions.Expect(signIn).ToHaveAttributeAsync("href", "/signin");
                    await Assertions.Expect(page.Locator(".catalog-browser")).ToHaveCountAsync(0);
                }
                else
                {
                    await Assertions.Expect(page.Locator(".sync-pill")).ToHaveAttributeAsync("aria-busy", "false");
                    await Assertions.Expect(page.Locator(".sync-pill")).ToContainTextAsync("Revisa la sincronización");
                    await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
                    await Assertions.Expect(page.Locator(path == "/armario" ? "#garment-W002" : "#base-W002")).ToBeVisibleAsync();
                }
                await Assertions.Expect(page.Locator("body")).Not.ToContainTextAsync("Private server detail");
                await Assertions.Expect(page.Locator("#blazor-error-ui")).Not.ToBeVisibleAsync();
            }
            finally { release.TrySetResult(); }
        });
    }

    [Theory]
    [InlineData("/armario")]
    [InlineData("/crear-outfit")]
    [InlineData("/ajustes")]
    public async Task LeavingPrivatePageCancelsBackgroundWorkWithoutBreakingTheNextPage(string path)
    {
        await WithLoadingPage(async (page, context, host) =>
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            IRequest? firstPull = null;
            var pulls = 0;
            page.RequestFailed += (_, request) => { if (request == firstPull) canceled.TrySetResult(); };
            await page.RouteAsync("**/api/sync/pull?**", async route =>
            {
                if (Interlocked.Increment(ref pulls) == 1)
                {
                    firstPull = route.Request;
                    entered.TrySetResult();
                    await release.Task;
                }
                await route.ContinueAsync();
            });
            try
            {
                await page.GotoAsync(host.Url + path);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
                var leavingSettings = path == "/ajustes";
                var destination = leavingSettings ? "Armario" : "Ajustes";
                await page.Locator(".app-navigation").GetByRole(AriaRole.Link, new() { Name = destination, Exact = true }).ClickAsync();
                await page.GetByRole(AriaRole.Heading, new()
                {
                    Name = leavingSettings ? "Elige con calma." : "Fotos en este dispositivo",
                    Exact = true
                }).WaitForAsync();
                release.TrySetResult();
                await canceled.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await Assertions.Expect(page).ToHaveURLAsync(host.Url + (leavingSettings ? "/armario" : "/ajustes"));
                if (leavingSettings) await Assertions.Expect(page.Locator(".sync-pill")).ToHaveTextAsync("Al día");
                else await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Sincronizar ahora", Exact = true })).ToBeEnabledAsync();
                await Assertions.Expect(page.Locator("#blazor-error-ui")).Not.ToBeVisibleAsync();
                Assert.Equal(host.DeviceId.ToString(), (await ReadLocalEnvelope(page)).GetProperty("state").GetProperty("deviceId").GetString());
            }
            finally { release.TrySetResult(); }
        });
    }

    [Fact]
    public async Task ClosingGarmentDetailsReleasesTheAdditionalPhotoUrl()
    {
        await WithLoadingPage(async (page, context, host) =>
        {
            var detailHash = new string('d', 64);
            var sourceHash = await page.EvaluateAsync<string>("""
                async hash => {
                    const m = await import('/js/wardrobe-indexeddb.js'); const e = JSON.parse(await m.read());
                    const front = e.state.garments.W002.photos[0];
                    e.state.garments.W002.photos.push({...front, role:2, sha256:hash, sourceSha256:null,
                        relativePath:'W002/label.png', sourceFileName:'label.png', sourceRelativePath:'original/W002/label.png'});
                    await m.saveSnapshot(JSON.stringify(e.state), JSON.stringify(e.outbox));
                    return front.sha256;
                }
                """, detailHash);
            await page.RouteAsync("**/api/media/" + detailHash, async route =>
            {
                var response = await route.FetchAsync(new() { Url = host.Url + "/api/media/" + sourceHash });
                await route.FulfillAsync(new() { Response = response });
            });
            await page.RouteAsync("**/health", route => route.FulfillAsync(new() { Status = 503, Body = "Unavailable" }));
            await page.AddInitScriptAsync("""
                window.releasedPhotoUrls = [];
                const revoke = URL.revokeObjectURL.bind(URL);
                URL.revokeObjectURL = url => { window.releasedPhotoUrls.push(url); revoke(url); };
                """);
            await page.ReloadAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            await page.Locator("#garment-W002").ClickAsync();
            await page.GetByText("Otras fotos", new() { Exact = true }).ClickAsync();
            await page.Locator(".photo-thumbnail").First.ClickAsync();
            var image = page.Locator(".detail-secondary-photo");
            await image.WaitForAsync();
            var url = await image.GetAttributeAsync("src");
            Assert.StartsWith("blob:", url);
            await image.EvaluateAsync("image => image.decode()");
            Assert.True(await image.EvaluateAsync<bool>("image => image.complete && image.naturalWidth > 0"));
            await page.GetByRole(AriaRole.Button, new() { Name = "Cerrar detalle", Exact = true }).ClickAsync();
            await page.WaitForFunctionAsync("url => window.releasedPhotoUrls.includes(url)", url);
            await Assertions.Expect(page.Locator("#garment-dialog")).ToHaveCountAsync(0);
        });
    }

    private static async Task WithLoadingPage(Func<IPage, IBrowserContext, PublishedPwaHost, Task> test)
    {
        await using var host = await PublishedPwaHost.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        await using var context = await browser.NewContextAsync(new()
        {
            ServiceWorkers = ServiceWorkerPolicy.Block,
            ViewportSize = new() { Width = 390, Height = 844 }
        });
        await context.AddCookiesAsync([new Cookie { Name = "mi_ropero_session", Value = host.SessionToken, Url = host.Url }]);
        var page = await context.NewPageAsync();
        var browserErrors = new List<string>();
        page.PageError += (_, error) => browserErrors.Add(error);
        page.Console += (_, message) => { if (message.Type == "error") browserErrors.Add(message.Text); };
        page.SetDefaultTimeout(10_000);
        await page.GotoAsync(host.Url);
        await page.GetByRole(AriaRole.Heading, new() { Name = "Tu armario, también fuera de casa.", Exact = true }).WaitForAsync();
        await SeedTrustedDeviceAsync(page, host.DeviceId);
        await page.GotoAsync(host.Url + "/armario");
        await page.GetByText("Al día", new() { Exact = true }).WaitForAsync();
        try { await test(page, context, host); }
        catch (Exception error)
        {
            throw new Xunit.Sdk.XunitException($"{error}\nUI: {await page.Locator("body").InnerTextAsync()}\nBrowser: {string.Join("\n", browserErrors)}");
        }
    }
}
