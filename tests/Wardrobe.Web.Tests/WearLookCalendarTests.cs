using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Media;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class WearLookCalendarTests
{
    [Theory]
    [InlineData(2024, 2, 29, 3)]
    [InlineData(2026, 2, 28, 6)]
    [InlineData(2026, 12, 31, 1)]
    [InlineData(2027, 1, 31, 4)]
    public async Task MonthHasMondayFirstGridAndExactDays(int year, int month, int count, int offset)
    {
        var html = await Render("WearLookCalendar", new() { ["Today"] = new DateOnly(year, month, 1) });
        Assert.Equal(count, Regex.Matches(html, "data-calendar-day=").Count);
        Assert.Equal(offset, Regex.Matches(html, "calendar-padding").Count);
        Assert.True(html.IndexOf(">L<", StringComparison.Ordinal) < html.IndexOf(">D<", StringComparison.Ordinal));
        Assert.Contains("Mes anterior", html); Assert.Contains("Mes siguiente", html);
        Assert.Contains("Sin usos registrados este día", html);
    }

    [Fact]
    public async Task CapturedNameAndOrderSurviveMissingSourceAndGarmentWithSeparateLegacyRows()
    {
        var day = new DateOnly(2026, 10, 12);
        var catalog = WebFixtures.OutfitReadyWardrobe();
        var entry = new WearLookQueryEntry(new(Guid.NewGuid(), day, ["W003", "gone", "W001"], "deleted-outfit", "Nombre capturado", 1, false), WearLookPhase.Accepted);
        var html = await Render("WearLookCalendar", new() {
            ["Today"] = day, ["Entries"] = new[] { entry }, ["Garments"] = catalog.Garments,
            ["History"] = new WearSnapshot[] { new("W001", day, false, 1), new("W002", day, false, 1), new("deleted-legacy", day, false, 1) }
        });
        Assert.Contains("Nombre capturado", html);
        Assert.True(html.IndexOf("data-history-item=\"W003\"", StringComparison.Ordinal) < html.IndexOf("data-history-item=\"gone\"", StringComparison.Ordinal));
        Assert.True(html.IndexOf("data-history-item=\"gone\"", StringComparison.Ordinal) < html.IndexOf("data-history-item=\"W001\"", StringComparison.Ordinal));
        Assert.Contains("Prenda no disponible", html);
        Assert.Contains("Sin outfit guardado", html);
        Assert.Contains("data-legacy-item=\"W002\"", html);
        Assert.Contains("data-legacy-item=\"deleted-legacy\"", html);
        Assert.DoesNotContain("data-legacy-item=\"W001\"", html);
    }

    [Theory]
    [InlineData(WearLookPhase.Pending, "Pendiente de sincronización")]
    [InlineData(WearLookPhase.AwaitingRevision, "Esperando confirmación")]
    [InlineData(WearLookPhase.NeedsReview, "Necesita revisión")]
    public async Task HistoryShowsPendingAndRejectedState(WearLookPhase phase, string label)
    {
        var day = new DateOnly(2026, 10, 12);
        var html = await Render("WearLookCalendar", new() { ["Today"] = day,
            ["Entries"] = new[] { new WearLookQueryEntry(new(Guid.NewGuid(), day, ["W001"], null, null, 0, false), phase) } });
        Assert.Contains(label, html);
        Assert.Contains("data-has-usage=\"true\"", html);
    }

    [Fact]
    public async Task QualityShowsOneNextActionAndMissingFieldsWithoutRetiredOrDeleted()
    {
        var catalog = WebFixtures.EditingWardrobe();
        var garments = catalog.Garments.ToDictionary();
        garments["W001"] = garments["W001"] with { StyleProfile = GarmentStyleProfile.Unknown, PrimaryColor = null, Colors = null };
        garments["W002"] = garments["W002"] with { Availability = Availability.Retired };
        garments["W003"] = garments["W003"] with { IsDeleted = true };
        var queue = WardrobeUsageInsights.GetDataQualityQueue(WebCatalogMapper.ToDomain(garments.Values).ToArray());
        var html = await Render("DataQualityQueue", new() { ["Queue"] = queue, ["Garments"] = garments });
        Assert.Contains("Completar ficha", html);
        Assert.Contains("Color", html); Assert.Contains("Estilo", html);
        Assert.Single(Regex.Matches(html, "data-quality-garment=").Cast<Match>());
        Assert.Contains("data-quality-garment=\"W001\"", html);
        Assert.DoesNotContain("data-quality-garment=\"W002\"", html);
    }

    [Fact]
    public async Task EmptyQualityQueueRendersNoAction()
    {
        var html = await Render("DataQualityQueue", new());
        Assert.DoesNotContain("Completar ficha", html);
    }

    [Fact]
    public async Task RenderedMobileUsageComponentsFitNarrowAndLargeTextWithoutHost()
    {
        var day = new DateOnly(2026, 10, 12); var garments = WebFixtures.OutfitReadyWardrobe().Garments.ToDictionary(p => p.Key, p => p.Value with { Photos = [] });
        var calendar = await Render("WearLookCalendar", new() { ["Today"] = day, ["Garments"] = garments,
            ["Entries"] = new[] { new WearLookQueryEntry(new(Guid.NewGuid(), day, ["W003", "W001", "missing"], "deleted", "Nombre capturado", 1, false), WearLookPhase.Accepted) } });
        var quality = await Render("DataQualityQueue", new() { ["Garments"] = garments,
            ["Queue"] = new DataQualityEntry[] { new("W001", [nameof(ClothingItem.Colors), nameof(ClothingItem.StyleProfile)], 0) } });
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Wardrobe.sln"))) root = root.Parent;
        var css = await File.ReadAllTextAsync(Path.Combine(root!.FullName, "src", "Wardrobe.Web", "wwwroot", "css", "app.css"));
        var screenshots = Path.Combine(root.FullName, ".superpowers", "sdd", "2026-10-11-wardrobe-usage-insights", "mobile");
        Directory.CreateDirectory(screenshots);
        using var playwright = await Playwright.CreateAsync(); await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var page = await browser.NewPageAsync();
        foreach (var width in new[] { 320, 390 })
        foreach (var large in new[] { false, true })
        {
            await page.SetViewportSizeAsync(width, 844);
            await page.SetContentAsync($"<html><head><style>{css}</style></head><body><main class='app-main'>{calendar}{quality}</main></body></html>");
            if (large) await page.EvaluateAsync("document.documentElement.style.fontSize='200%'");
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth<=innerWidth"));
            Assert.True(await page.Locator(".quality-copy").EvaluateAsync<bool>("e=>e.getBoundingClientRect().width>=80"), "Next-action copy must not collapse to one-letter lines at large text.");
            Assert.True(await page.Locator(".quality-photo .garment-image-frame").EvaluateAsync<bool>("e=>e.getBoundingClientRect().width<=49 && e.getBoundingClientRect().height<=61"));
            Assert.True(await page.Locator(".history-piece .garment-image-frame").First.EvaluateAsync<bool>("e=>e.getBoundingClientRect().width<=110"));
            await page.ScreenshotAsync(new() { Path = Path.Combine(screenshots, $"final-components-{width}-{(large ? "large" : "normal")}.png"), FullPage = true });
        }
    }

    internal static async Task<string> Render(string component, Dictionary<string, object?> parameters)
    {
        var type = typeof(Wardrobe.Web.Components.TodayOutfitCard).Assembly.GetType("Wardrobe.Web.Components." + component);
        Assert.NotNull(type);
        var local = new FakeLocalWardrobeStore();
        await using var services = new ServiceCollection().AddLogging().AddSingleton<IMediaCache>(new BrowserMediaCache(local, new FakeMediaCache())).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () => WebUtility.HtmlDecode((await renderer.RenderComponentAsync(type, ParameterView.FromDictionary(parameters))).ToHtmlString()));
    }
}
