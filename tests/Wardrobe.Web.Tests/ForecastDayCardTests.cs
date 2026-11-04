using Wardrobe.Domain;
using Wardrobe.Today;
using Wardrobe.Web.Today;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class ForecastDayCardTests
{
    [Fact]
    public async Task CompactDayContainsDateWeatherAndGarmentPreviewsWithoutSavingControls()
    {
        var day = new DateOnly(2026, 11, 5);
        var forecast = new ForecastSnapshot(new(new(40.4, -3.7), "Madrid"), day, "Europe/Madrid", DateTimeOffset.UtcNow,
            null, null, 10, 18, null, null, 75) { DailyWeatherCode = 61 };
        var proposal = new TodayOutfitProposal("preview", "W001", ["W001", "W002", "W003"], OutfitOccasion.Daily, "Para el fresco", true, null);
        var html = await WearLookCalendarTests.Render("ForecastDayCard", new()
        {
            ["Suggestion"] = new ForecastOutfitDay(day, forecast, new(ThermalBand.Cool, false, true, false, false), proposal, 1, false),
            ["Garments"] = WebFixtures.OutfitReadyWardrobe().Garments,
            ["Compact"] = true
        });
        Assert.Contains("data-forecast-day=\"2026-11-05\"", html);
        Assert.Contains("10° / 18°", html);
        Assert.Contains("75%", html);
        Assert.Contains("data-forecast-item=\"W001\"", html);
        Assert.DoesNotContain("Guardar", html);
        Assert.DoesNotContain("Me lo pongo hoy", html);
    }

    [Fact]
    public async Task MissingForecastAndOutfitHaveExplicitEmptyStates()
    {
        var html = await WearLookCalendarTests.Render("ForecastDayCard", new()
        {
            ["Suggestion"] = new ForecastOutfitDay(new(2026, 11, 5), null, TodayClimateContext.Empty, null, 0, false),
            ["Garments"] = WebFixtures.OutfitReadyWardrobe().Garments
        });
        Assert.Contains("Sin previsión", html);
        Assert.Contains("Sin combinación disponible", html);
        Assert.DoesNotContain("data-forecast-item", html);
    }
}
