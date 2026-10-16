using Wardrobe.Web.Today;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class RecommendationWeatherSnapshotTests
{
    private static readonly DateTimeOffset Noon = new(2026, 10, 16, 12, 0, 0, TimeSpan.Zero);
    private static WeatherDisplay Display()
    {
        var area = new WeatherArea(new(40.4, -3.7), "Madrid");
        var forecast = new ForecastSnapshot(area, new(2026, 10, 16), "Europe/Madrid", Noon, 22, 22, 15, 25, 0, 5, 0);
        return new(new(WeatherLocationMode.Manual, area), forecast, new(ThermalBand.Mild, false, false, false, false), "Previsión", null, true);
    }

    [Fact]
    public void BusyIndicatorDoesNotInvalidateAnOtherwiseCurrentSearch()
    {
        var display = Display();
        var first = RecommendationWeatherSnapshot.Capture(display, new(2026, 10, 16), Noon);
        var finished = RecommendationWeatherSnapshot.Capture(display with { IsBusy = false, Status = "Actualizado" }, new(2026, 10, 16), Noon);
        Assert.Equal(ThermalBand.Mild, first.Climate.Band);
        Assert.Equal(first, finished);
    }

    [Fact]
    public void YesterdayForecastCannotGuideANewOrFinishingSearch()
    {
        var display = Display();
        var first = RecommendationWeatherSnapshot.Capture(display, new(2026, 10, 16), Noon);
        var nextDay = RecommendationWeatherSnapshot.Capture(display, new(2026, 10, 17), Noon.AddHours(12));
        Assert.NotEqual(first, nextDay);
        Assert.Equal(TodayClimateContext.Empty, nextDay.Climate);
        Assert.Equal(new DateOnly(2026, 10, 17), nextDay.Day);
    }
}
