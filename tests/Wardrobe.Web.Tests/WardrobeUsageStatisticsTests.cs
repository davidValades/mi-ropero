using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.HtmlRendering.Infrastructure;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Microsoft.Playwright;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Auth;
using Wardrobe.Web.Media;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Wardrobe.Web.Tests.Fakes;
using Wardrobe.Web.Today;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class WardrobeUsageStatisticsTests
{
    [Fact]
    public async Task CompactPaletteStartsWithOnlyChartAndExpandsItsContext()
    {
        var html = await Render("Components.UsageColorPalette", Catalog(), parameters: new() {
            ["Total"] = 4, ["Entries"] = new KeyValuePair<string,int>[] { new("Azul", 3), new("Sin color", 1) } });
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var page = await browser.NewPageAsync(); await page.SetContentAsync(html);
        await page.AddStyleTagAsync(new() { Content = await File.ReadAllTextAsync(Path.Combine(Root(), "src/Wardrobe.Web/wwwroot/css/app.css")) });
        await Assertions.Expect(page.Locator(".usage-palette")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(".usage-palette-legend")).ToBeHiddenAsync();
        await page.GetByText("Ver detalles", new() { Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator(".usage-palette-legend")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(".usage-palette-legend")).ToContainTextAsync("75%");
        await Assertions.Expect(page.Locator(".usage-palette-legend")).ToContainTextAsync("Sin color");
    }

    [Fact]
    public async Task BrandRingKeepsAllCountsAndUsesLocalFallbackBadges()
    {
        var html = await Render("Components.UsageBrandChart", Catalog(), parameters: new() {
            ["Total"] = 21, ["Entries"] = Enumerable.Range(1, 6).Select(n => new KeyValuePair<string,int>($"Marca {n}", n)).ToArray() });
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var page = await browser.NewPageAsync(); await page.SetContentAsync(html);
        await page.AddStyleTagAsync(new() { Content = await File.ReadAllTextAsync(Path.Combine(Root(), "src/Wardrobe.Web/wwwroot/css/app.css")) });
        Assert.Equal(21, await page.Locator("[data-brand-count]").EvaluateAllAsync<int>("es=>es.reduce((n,e)=>n+Number(e.dataset.brandCount),0)"));
        await Assertions.Expect(page.Locator(".usage-brand-ring")).ToBeVisibleAsync();
        var gradient = await page.Locator(".usage-brand-ring").EvaluateAsync<string>("e=>getComputedStyle(e).backgroundImage");
        Assert.Contains("28.5714%", gradient); // Largest brand: 6 of 21 garments.
        Assert.Contains("71.4286%", gradient); // Top three brands: 15 of 21; the rest remain in Other.
        Assert.Equal(0, await page.Locator("img[src^='http']").CountAsync());
        Assert.Equal(6, await page.Locator(".usage-brand-badge").CountAsync());
        await page.GetByText("Ver detalles", new() { Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator("[data-brand-count='1']")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task CategoryChartUsesGarmentIconsAndRetainsCounts()
    {
        var html = await Render("Components.WardrobeUsageStatistics", Catalog());
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var page = await browser.NewPageAsync(); await page.SetContentAsync(html);
        var chart = page.Locator("[data-category-chart]");
        await Assertions.Expect(chart).ToBeVisibleAsync();
        Assert.Equal(3, await chart.Locator(".usage-category-icon svg").EvaluateAllAsync<int>("es=>new Set(es.map(e=>e.innerHTML)).size"));
        Assert.Equal(4, await chart.Locator("meter").EvaluateAllAsync<int>("es=>es.reduce((n,e)=>n+Number(e.value),0)"));
    }

    [Fact]
    public async Task HomeQuickActionsOfferTwoDirectDestinations()
    {
        var html = await Render("Components.HomeQuickActions", Catalog());
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var page = await browser.NewPageAsync(); await page.SetContentAsync(html);
        await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "Tu armario" })).ToHaveAttributeAsync("href", "/armario");
        await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "Crear outfit" })).ToHaveAttributeAsync("href", "/crear-outfit");
        Assert.Equal(2, await page.Locator("a svg").CountAsync());
    }

    [Fact]
    public async Task CompletionSummaryUpdatesOptionalDraftFieldsWithoutSavingThem()
    {
        var source = Catalog().Garments["W001"] with { Brand = null, Size = null, PrimaryColor = ColorFamily.Unknown, Colors = null, SecondaryColors = null, Materials = null, StyleProfile = GarmentStyleProfile.Unknown, Season = null, Uses = null, Condition = Condition.Unknown, Price = null, PurchaseYear = null };
        var session = GarmentEditorSession.Open(source);
        var html = await Render("Components.GarmentCompletionSummary", Catalog(), parameters: new() { ["Session"] = session });
        Assert.Contains("data-completed=\"1\"", html);
        Assert.Contains("Solo el tipo de prenda es obligatorio", html);
        Assert.Contains("Talla", html); Assert.Contains("Color", html); Assert.Contains("Precio", html);
        session.Update(session.Values with { Size = "M", Materials = "Algodón", PriceText = "0" });
        html = await Render("Components.GarmentCompletionSummary", Catalog(), parameters: new() { ["Session"] = session });
        Assert.Contains("data-completed=\"4\"", html);
        Assert.DoesNotContain("<span>Talla</span>", html);
        Assert.DoesNotContain("<span>Precio</span>", html);
        Assert.Equal(source, session.Source);
        session.Update(session.Values with { Category = "" });
        html = await Render("Components.GarmentCompletionSummary", Catalog(), parameters: new() { ["Session"] = session });
        Assert.Contains("Completa el tipo de prenda para guardar.", html);
        Assert.Contains("Tipo de prenda · obligatorio", html);
    }

    [Fact]
    public async Task CatalogSkeletonUsesSamePhotoDimensionsAsRealFamilyTiles()
    {
        var catalog = Catalog();
        var skeleton = await Render("Components.LoadingSkeleton", catalog, parameters: new() { ["Layout"] = "catalog" });
        var content = await Render("Components.CatalogBrowser", catalog, parameters: new() { ["Garments"] = catalog.Garments.Values.ToArray() });
        var css = await File.ReadAllTextAsync(Path.Combine(Root(), "src/Wardrobe.Web/wwwroot/css/app.css"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var page = await browser.NewPageAsync();
        foreach (var width in new[] { 320, 390, 844 })
        {
            await page.SetViewportSizeAsync(width, 844);
            await page.SetContentAsync($"<html><head><style>{css}</style></head><body><main class='app-main'><div id='skeleton'>{skeleton}</div><section id='content' class='page-surface wardrobe-surface'>{content}</section></main></body></html>");
            var pending = await page.Locator("#skeleton .family-tile .garment-image-frame").First.BoundingBoxAsync();
            var final = await page.Locator("#content .family-tile .garment-image-frame").First.BoundingBoxAsync();
            Assert.NotNull(pending); Assert.NotNull(final);
            Assert.InRange(Math.Abs(pending.Width - final.Width), 0, 1);
            Assert.InRange(Math.Abs(pending.Height - final.Height), 0, 1);
        }
    }

    [Theory]
    [InlineData("today", "today-outfit-collage", "family-tile")]
    [InlineData("catalog", "family-tile", "usage-overview")]
    [InlineData("outfits", "outfit-card-photos", "today-outfit-collage")]
    [InlineData("statistics", "usage-overview", "outfit-card-photos")]
    public async Task SkeletonMatchesItsScreenInsteadOfGenericPhotoCards(string layout, string expected, string absent)
    {
        var html = await Render("Components.LoadingSkeleton", LocalWardrobeState.Empty, parameters: new() { ["Layout"] = layout });
        Assert.Contains(expected, html);
        Assert.DoesNotContain(absent, html);
        Assert.DoesNotContain("skeleton-card-grid", html);
        if (layout == "statistics") Assert.Equal(3, Regex.Matches(html, "class=\"usage-distribution(?: [^\"]*)?\"").Count);
        if (layout == "today") Assert.Equal(9, Regex.Matches(html, "class=\"garment-image-frame skeleton-block\"").Count);
    }

    [Fact]
    public async Task NestedTodaySkeletonDoesNotRepeatAlreadyVisibleHeading()
    {
        var html = await Render("Components.LoadingSkeleton", LocalWardrobeState.Empty, parameters: new() { ["ShowHeading"] = false });
        Assert.DoesNotContain("<h1", html);
        Assert.Contains("daily-weather-summary", html);
        Assert.Contains("today-outfits", html);
    }

    [Fact]
    public async Task EmptyCatalogShowsZeroAndHonestUsageSections()
    {
        var html = await Render("Components.WardrobeUsageStatistics", LocalWardrobeState.Empty);
        Assert.Contains("0 prendas", html); Assert.Contains("Prendas sin uso", html);
        Assert.Contains("Coste por uso", html); Assert.Contains("Aún no hay prendas", html);
        Assert.DoesNotContain("data-usage-item=", html);
    }

    [Fact]
    public async Task ActiveOnlyAggregatesAndListsReflectPendingMetadataAndNondeletedWears()
    {
        var catalog = Catalog();
        var html = await Render("Components.WardrobeUsageStatistics", catalog);
        Assert.Contains("4 prendas", html);
        Assert.Contains("75% de prendas con uso registrado", html);
        Assert.Contains("usage-color-dot", html);
        Assert.Contains("Camisa · 2", html); Assert.Contains("Chino · 1", html); Assert.Contains("Zapatillas · 1", html);
        Assert.Contains("Sin color", html); Assert.Contains("Sin marca", html); Assert.Contains("Marca local", html);
        Assert.Contains("data-brand-count=\"1\"", html);
        Assert.DoesNotContain("Marca retirada", html); Assert.DoesNotContain("Marca borrada", html);
        Assert.DoesNotContain("data-usage-item=\"retired\"", html); Assert.DoesNotContain("data-usage-item=\"deleted\"", html);
        Assert.Contains("2 usos registrados", html); Assert.Contains("20,00", html);
        Assert.Contains("2 pendientes", html);
        Assert.Contains("data-quality-garment=\"unused\"", html);
    }

    [Fact]
    public async Task ZeroUsesAndMissingPriceShowUnknownCostInsteadOfZero()
    {
        var html = await Render("Components.WardrobeUsageStatistics", Catalog());
        var unused = Rows(html, "unused"); var missing = Rows(html, "missing-price");
        Assert.Equal(2, unused.Length); Assert.Equal(2, missing.Length);
        Assert.All(unused, row => Assert.Contains("Sin usos registrados", row));
        Assert.Contains(unused, row => row.Contains("Coste por uso desconocido"));
        Assert.Contains(missing, row => row.Contains("Coste por uso desconocido"));
        Assert.DoesNotContain(">0,00 € por uso", html);
    }

    [Theory]
    [InlineData(0, "Sin usos registrados")]
    [InlineData(1, "1 uso registrado")]
    [InlineData(2, "2 usos registrados")]
    public async Task UsageRowUsesSingularOnlyForOneWear(int count, string expected)
    {
        var catalog = Catalog();
        var html = await Render("Components.UsageGarmentRow", catalog, parameters: new() {
            ["Garment"] = catalog.Garments["W001"], ["Stats"] = new WearStats(count, null, null) });
        Assert.Contains($">{expected}</span>", html);
        Assert.DoesNotContain("1 usos registrados", html);
    }

    [Fact]
    public async Task LongUsageListsStartWithThreeAndExpandWithRealOwnedPhotos()
    {
        var catalog = LongCatalog();
        var html = await Render("Components.WardrobeUsageStatistics", catalog, renderPhotos: true);
        Assert.Equal(3, Regex.Matches(html, "class=\"usage-list-more\"").Count);
        Assert.Equal(2, Regex.Matches(html, "Ver 2 más").Count);
        Assert.Contains("Ver 7 más", html);
        Assert.Contains("blob:fake/", html); Assert.DoesNotContain("Silueta", html);
    }

    [Theory]
    [InlineData(false, false, "Necesitas conexión la primera vez.")]
    [InlineData(false, true, "Inicia sesión para ver tus estadísticas.")]
    [InlineData(true, false, "Según tu armario guardado")]
    public async Task StatisticsRouteEnforcesPrivateAccessAndAllowsCachedOffline(bool trusted, bool online, string expected)
    {
        var catalog = Catalog() with { IsOfflineEligible = trusted };
        var html = await Render("Pages.Statistics", catalog, online);
        Assert.Contains(expected, html);
        Assert.Equal(trusted, html.Contains("data-usage-statistics"));
        var type = typeof(Wardrobe.Web.App).Assembly.GetType("Wardrobe.Web.Pages.Statistics")!;
        Assert.Contains(type.GetCustomAttributes(typeof(RouteAttribute), false).Cast<RouteAttribute>(), r => r.Template == "/estadisticas");
        if (!trusted) Assert.DoesNotContain("Marca local", html);
    }

    [Fact]
    public async Task InicioAndArmarioExposeStatisticsWithCenteredDiscovery()
    {
        foreach (var page in new[] { "Pages.Home", "Pages.Armario" })
            Assert.Contains("href=\"/estadisticas\"", await Render(page, Catalog(), online: false));
        var nav = await Render("Components.AppNavigation", Catalog());
        Assert.Equal(5, Regex.Matches(nav, "<a ").Count);
        Assert.Contains("href=\"/descubrir\"", nav);
        Assert.Contains("href=\"/armario\" aria-current=\"page\"", nav);
    }

    [Fact]
    public async Task PendingMetadataAndWearChangesRefreshOpenStatisticsFromLocalState()
    {
        var html = await Render("Pages.Statistics", Catalog(), online: false, afterRender: async state =>
        {
            var edit = GarmentEditorSession.Open(state.Local.Garments["unused"]);
            edit.Update(edit.Values with { Brand = "Pendiente local", PriceText = "60" });
            await state.SaveGarmentAsync(edit, default);
            await state.RecordWearTodayAsync("unused", true, default);
            Assert.Equal(2, state.Local.Outbox.Count);
        });
        Assert.Contains("Pendiente local", html); Assert.Contains("data-brand-count=\"1\"", html); Assert.Contains("60,00 € por uso", html);
        Assert.DoesNotContain("Sin usos registrados</span>", html);
        Assert.Contains("4 prendas", html);
    }

    [Fact]
    public async Task SignOutRemovesPrivateStatisticsFromAlreadyOpenPage()
    {
        var html = await Render("Pages.Statistics", Catalog(), online: false, afterRender: async state =>
        {
            await state.LoadAsync(default);
        }, signOut: true);
        Assert.Contains("Inicia sesión para ver tus estadísticas.", html);
        Assert.DoesNotContain("data-usage-statistics", html); Assert.DoesNotContain("Marca local", html);
    }

    [Theory]
    [InlineData(GapImpactClassification.Essential, "esencial")]
    [InlineData(GapImpactClassification.Versatile, "versátil")]
    [InlineData(GapImpactClassification.Dispensable, "prescindible")]
    public async Task PurchaseCardAndModalShowTypedObservedImpactAndOwnedEvidence(GapImpactClassification classification, string label)
    {
        var catalog = Catalog();
        var idea = new GapIdea("test", OutfitSlot.Bottoms, ColorFamily.Cream, GarmentStyleProfile.Casual, OutfitOccasion.Daily,
            [new("W001", ["W001", "missing-price"], PaletteIntent.Balanced)]) { Impact = new(7, 8, classification) };
        foreach (var component in new[] { "GapIdeaCard", "GapIdeaModal" })
        {
            var html = await Render("Components." + component, catalog, parameters: new() { ["Idea"] = idea, ["Garments"] = catalog.Garments }, renderPhotos: true);
            Assert.Contains(label, html); Assert.Contains("7 combinaciones comprobadas", html); Assert.Contains("8 prendas propias", html);
            Assert.DoesNotContain("combinaciones posibles", html); Assert.DoesNotContain("Silueta", html); Assert.DoesNotContain("Comprar", html);
            Assert.Contains("blob:fake/", html);
        }
    }

    [Fact]
    public async Task LegacyIdeaWithoutImpactStillRendersWithoutInventedClassification()
    {
        var idea = new GapIdea("old", OutfitSlot.Base, ColorFamily.Blue, GarmentStyleProfile.Casual, OutfitOccasion.Daily, []);
        var html = await Render("Components.GapIdeaCard", Catalog(), parameters: new() { ["Idea"] = idea, ["Garments"] = Catalog().Garments });
        Assert.Contains("Idea de compra", html); Assert.DoesNotContain("prescindible", html);
        Assert.DoesNotContain("combinaciones comprobadas", html);
    }

    [Fact]
    public async Task MobileStatisticsAndImpactFit320And390AtNormalAndLargeTextAndExpand()
    {
        var catalog = LongCatalog();
        catalog = catalog with { Garments = catalog.Garments.ToDictionary(p => p.Key, p => p.Value with { Photos = [] }) };
        var html = await Render("Components.WardrobeUsageStatistics", catalog);
        var idea = new GapIdea("mobile", OutfitSlot.Base, ColorFamily.Blue, GarmentStyleProfile.Casual, OutfitOccasion.Daily,
            [new("used0", ["used0", "unused0"], PaletteIntent.Balanced)]) { Impact = new(7, 8, GapImpactClassification.Versatile) };
        var card = await Render("Components.GapIdeaCard", catalog, parameters: new() { ["Idea"] = idea, ["Garments"] = catalog.Garments });
        var nav = await Render("Components.AppNavigation", catalog);
        var root = Root(); var css = await File.ReadAllTextAsync(Path.Combine(root, "src/Wardrobe.Web/wwwroot/css/app.css"));
        var screenshots = Path.Combine(root, ".superpowers/sdd/2026-10-11-wardrobe-usage-insights/mobile"); Directory.CreateDirectory(screenshots);
        using var playwright = await Playwright.CreateAsync(); await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var page = await browser.NewPageAsync();
        foreach (var width in new[] { 320, 390 })
        foreach (var large in new[] { false, true })
        {
            await page.SetViewportSizeAsync(width, 844);
            await page.SetContentAsync($"<html><head><style>{css}</style></head><body><main class='app-main'>{html}{card}</main>{nav}</body></html>");
            Assert.Equal(0, await page.Locator("img").CountAsync());
            Assert.True(await page.Locator(".garment-image-placeholder").CountAsync() > 0);
            if (large) await page.EvaluateAsync("document.documentElement.style.fontSize='200%'");
            await page.EvaluateAsync("window.scrollTo(0,0)");
            await page.ScreenshotAsync(new() { Path = Path.Combine(screenshots, $"statistics-redesign-{width}-{large}.png"), FullPage = true });
            await page.ScreenshotAsync(new() { Path = Path.Combine(screenshots, $"statistics-viewport-{width}-{large}.png") });
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth<=innerWidth"),
                await page.EvaluateAsync<string>("JSON.stringify({width:innerWidth,scroll:document.documentElement.scrollWidth,elements:[...document.querySelectorAll('body *')].filter(e=>e.getBoundingClientRect().right>innerWidth||e.scrollWidth>e.clientWidth+1).map(e=>({tag:e.tagName,cls:e.className,right:e.getBoundingClientRect().right,scroll:e.scrollWidth,width:e.clientWidth})).slice(0,20)})"));
            Assert.Equal(3, await page.Locator("[data-usage-section='unused'] .usage-row:visible").CountAsync());
            var more = page.Locator("[data-usage-section='unused'] summary");
            Assert.True(await more.EvaluateAsync<bool>("e=>e.getBoundingClientRect().height>=44"));
            await more.ClickAsync(); Assert.Equal(5, await page.Locator("[data-usage-section='unused'] .usage-row:visible").CountAsync());
            Assert.True(await page.Locator(".usage-photo .garment-image-frame").First.EvaluateAsync<bool>("e=>e.getBoundingClientRect().width>=65 && Math.abs(e.getBoundingClientRect().height/e.getBoundingClientRect().width-1.25)<.05"));
            Assert.Equal(5, await page.Locator(".app-navigation a").CountAsync());
            await Assertions.Expect(page.Locator(".app-navigation a").Nth(2)).ToHaveAttributeAsync("href", "/descubrir");
            await page.ScreenshotAsync(new() { Path = Path.Combine(screenshots, $"task7-statistics-{width}-{(large ? "large" : "normal")}.png"), FullPage = true });
        }
    }

    [Fact]
    public async Task PaletteAccountsForUnknownColorsAndQualityStartsCollapsed()
    {
        var html = await Render("Components.WardrobeUsageStatistics", Catalog());
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var page = await browser.NewPageAsync();
        await page.SetContentAsync(html);
        var palette = page.Locator(".usage-palette");
        Assert.Equal(1, await palette.CountAsync());
        Assert.Equal(4, await palette.Locator("[data-palette-count]").EvaluateAllAsync<int>("es=>es.reduce((n,e)=>n+Number(e.dataset.paletteCount),0)"));
        Assert.Equal("1", await palette.Locator("[data-palette-label='Sin color']").GetAttributeAsync("data-palette-count"));
        Assert.False(await page.Locator(".usage-quality-details").EvaluateAsync<bool>("e=>e.open"));
        Assert.False(await page.Locator("#quality-next").IsVisibleAsync());
        await page.Locator(".usage-quality-details > summary").ClickAsync();
        Assert.True(await page.Locator("#quality-next").IsVisibleAsync());
    }

    [Fact]
    public async Task DistributionShowsLargestFiveAndExpandsRemainingWithoutLosingCounts()
    {
        var entries = Enumerable.Range(1, 7).Select(n => new KeyValuePair<string, int>($"Marca {n}", n)).ToArray();
        var html = await Render("Components.UsageDistribution", Catalog(), parameters: new() { ["Title"] = "Marcas", ["Total"] = 28, ["Entries"] = entries });
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var page = await browser.NewPageAsync(); await page.SetContentAsync(html);
        Assert.Equal(5, await page.Locator("meter:visible").CountAsync());
        Assert.Equal("7", await page.Locator("meter").First.GetAttributeAsync("value"));
        await page.Locator("details > summary").ClickAsync();
        Assert.Equal(7, await page.Locator("meter:visible").CountAsync());
        Assert.Equal(28, await page.Locator("meter").EvaluateAllAsync<int>("es=>es.reduce((n,e)=>n+Number(e.value),0)"));
    }

    [Fact]
    public async Task CostExplainsMissingPriceSeparatelyFromMissingUsage()
    {
        var html = await Render("Components.WardrobeUsageStatistics", Catalog());
        Assert.Contains(Rows(html, "unused"), row => row.Contains("Registra un uso para calcularlo"));
        Assert.Contains(Rows(html, "missing-price"), row => row.Contains("Añade el precio para calcularlo"));
        Assert.Contains(Rows(html, "W001"), row => row.Contains("20,00 € por uso"));
        Assert.DoesNotContain(">0,00 € por uso", html);
    }

    [Fact]
    public async Task StatisticsSkeletonMatchesSummaryAndCardGeometry()
    {
        var catalog = Catalog();
        var content = await Render("Components.WardrobeUsageStatistics", catalog);
        var skeleton = await Render("Components.LoadingSkeleton", catalog, parameters: new() { ["Layout"] = "statistics", ["ShowHeading"] = false });
        var css = await File.ReadAllTextAsync(Path.Combine(Root(), "src/Wardrobe.Web/wwwroot/css/app.css"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var page = await browser.NewPageAsync();
        foreach (var width in new[] { 320, 390, 1100 })
        {
            await page.SetViewportSizeAsync(width, 844);
            await page.SetContentAsync($"<style>{css}</style><main class='app-main'><div id='pending'>{skeleton}</div><section id='ready' class='page-surface statistics-surface'>{content}</section></main>");
            foreach (var selector in new[] { ".usage-overview", ".usage-metrics", ".usage-photo .garment-image-frame" })
            {
                var pending = await page.Locator("#pending " + selector).First.BoundingBoxAsync();
                var ready = await page.Locator("#ready " + selector).First.BoundingBoxAsync();
                Assert.NotNull(pending); Assert.NotNull(ready);
                Assert.True(Math.Abs(pending.Width - ready.Width) <= 1, $"{width}px {selector} width: {pending.Width} / {ready.Width}");
                Assert.True(Math.Abs(pending.Height - ready.Height) <= 1, $"{width}px {selector} height: {pending.Height} / {ready.Height}");
            }
        }
    }

    [Fact]
    public async Task PaletteSegmentsUseProportionalWidthsAndRevealCountsOnKeyboard()
    {
        var html = await Render("Components.UsageColorPalette", Catalog(), parameters: new() {
            ["Total"] = 4, ["Entries"] = new KeyValuePair<string,int>[] { new("Azul", 3), new("Sin color", 1) },
            ["Swatches"] = new Dictionary<string,string> { ["Azul"] = "#123456" } });
        var css = await File.ReadAllTextAsync(Path.Combine(Root(), "src/Wardrobe.Web/wwwroot/css/app.css"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var page = await browser.NewPageAsync(); await page.SetContentAsync($"<style>{css}</style>{html}");
        var blue = await page.Locator("[data-palette-label='Azul']").BoundingBoxAsync();
        var unknown = await page.Locator("[data-palette-label='Sin color']").BoundingBoxAsync();
        Assert.NotNull(blue); Assert.NotNull(unknown);
        Assert.InRange(blue.Width / unknown.Width, 2.95f, 3.05f);
        await page.Keyboard.PressAsync("Tab"); await page.Keyboard.PressAsync("Enter");
        Assert.True(await page.Locator(".usage-palette-legend").IsVisibleAsync());
        Assert.Contains("75%", await page.Locator(".usage-palette-color").First.InnerTextAsync());
    }

    private static string[] Rows(string html, string id) => Regex.Matches(html, $"<li[^>]*data-usage-item=\"{id}\".*?</li>", RegexOptions.Singleline).Select(m => m.Value).ToArray();
    internal static LocalWardrobeState Catalog()
    {
        var catalog = WebFixtures.OutfitReadyWardrobe(); var garments = catalog.Garments.ToDictionary();
        garments["W001"] = garments["W001"] with { Price = 40, Brand = "Marca local" };
        garments["W002"] = garments["W002"] with { Price = 12 };
        garments["missing-price"] = garments["W003"] with { Id = "missing-price" }; garments.Remove("W003");
        var complete = garments["W001"] with { Materials = "Algodón" };
        garments["W001"] = complete; garments["W002"] = garments["W002"] with { Materials = "Algodón" };
        garments["missing-price"] = garments["missing-price"] with { Price = null, Materials = "Algodón" };
        garments["unused"] = complete with { Id = "unused", Brand = null, PrimaryColor = null, Colors = null, Price = 90 };
        garments["retired"] = complete with { Id = "retired", Brand = "Marca retirada", Availability = Availability.Retired };
        garments["deleted"] = complete with { Id = "deleted", Brand = "Marca borrada", IsDeleted = true };
        var day = new DateOnly(2026, 10, 12);
        return catalog with { Garments = garments, WearHistory = [new("W001", day, false, 0), new("W001", day.AddDays(-1), false, 1),
            new("W001", day.AddDays(-2), true, 1), new("W002", day, false, 1), new("missing-price", day, false, 0), new("retired", day, false, 1), new("deleted", day, false, 1)] };
    }
    private static LocalWardrobeState LongCatalog()
    {
        var catalog = Catalog(); var garment = catalog.Garments["W001"];
        var garments = Enumerable.Range(0, 5).Select(n => garment with { Id = $"unused{n}", Brand = new string('X', 80) })
            .Concat(Enumerable.Range(0, 5).Select(n => garment with { Id = $"used{n}" })).ToDictionary(g => g.Id);
        return catalog with { Garments = garments, WearHistory = Enumerable.Range(0, 5).Select(n => new WearSnapshot($"used{n}", new(2026, 10, 12), false, 0)).ToArray() };
    }
    internal static string Root()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Wardrobe.sln"))) root = root.Parent;
        return root!.FullName;
    }
    private static async Task<string> Render(string component, LocalWardrobeState catalog, bool online = true, Dictionary<string, object?>? parameters = null,
        Func<PwaWardrobeState, Task>? afterRender = null, bool signOut = false, bool renderPhotos = false)
    {
        var type = typeof(Wardrobe.Web.App).Assembly.GetType("Wardrobe.Web." + component); Assert.NotNull(type);
        var local = new FakeLocalWardrobeStore(); await local.SaveSnapshotAsync(catalog, default);
        var api = new FakeWardrobeApiClient(); if (!online) api.Offline();
        var state = new PwaWardrobeState(local, new(api, local));
        var js = new UnusedJavascript();
        await using var services = new ServiceCollection().AddLogging().AddSingleton<ILocalWardrobeStore>(local)
            .AddSingleton(state).AddSingleton<PwaUpdateState>().AddSingleton(new WebAuthenticationState(api, new FakePasskeyBrowser(), local))
            .AddSingleton<IJSRuntime>(js).AddSingleton<NavigationManager>(new TestNavigation())
            .AddSingleton<IMediaCache>(new BrowserMediaCache(local, new FakeMediaCache()))
            .AddSingleton(new CatalogCoverSession()).AddSingleton(new WardrobeGapState(local))
            .AddSingleton(TimeProvider.System).AddSingleton<ITodayWeatherStore, BrowserTodayWeatherStore>()
            .AddSingleton<IWeatherBrowser, BrowserWeatherAdapter>().AddSingleton<IWeatherClient>(new OpenMeteoWeatherClient(new HttpClient(), TimeProvider.System))
            .AddSingleton<TodayWeatherState>().AddSingleton<TodayOutfitService>()
            .AddSingleton<global::Wardrobe.Today.IForecastWindowClient>(sp => (global::Wardrobe.Today.IForecastWindowClient)sp.GetRequiredService<IWeatherClient>())
            .AddSingleton<FourDayOutfitService>().BuildServiceProvider();
        parameters ??= component == "Components.WardrobeUsageStatistics" ? new() { ["Catalog"] = catalog } : new();
        if (renderPhotos)
        {
            await using var interactive = new PhotoHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
            return await interactive.Dispatcher.InvokeAsync(async () =>
            {
                var rendered = interactive.BeginRenderingComponent(type, ParameterView.FromDictionary(parameters));
                await rendered.QuiescenceTask;
                return WebUtility.HtmlDecode(rendered.ToHtmlString());
            });
        }
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var rendered = await renderer.RenderComponentAsync(type, ParameterView.FromDictionary(parameters));
            if (signOut) await local.ClearForSignOutAsync(default);
            if (afterRender is not null) await afterRender(state);
            return WebUtility.HtmlDecode(rendered.ToHtmlString());
        });
    }
    // Static HtmlRenderer deliberately omits OnAfterRender. These image assertions
    // must drive the real component's after-render lifecycle, just like the WASM app.
#pragma warning disable BL0006
    private sealed class PhotoHtmlRenderer(IServiceProvider services, ILoggerFactory logger) : StaticHtmlRenderer(services, logger)
    {
        protected override Task UpdateDisplayAsync(in RenderBatch renderBatch) => Task.CompletedTask;
    }
#pragma warning restore BL0006
    private sealed class TestNavigation : NavigationManager { public TestNavigation() => Initialize("https://wardrobe.test/", "https://wardrobe.test/estadisticas"); }
    private sealed class UnusedJavascript : IJSRuntime, IJSObjectReference
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => ValueTask.FromResult(identifier == "import" ? (T)(object)this : default(T)!);
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<T>(identifier, args);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
