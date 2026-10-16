namespace Wardrobe.Web.Today;

/// <summary>Only weather inputs that affect recommendations, revalidated at the time of use.</summary>
public sealed record RecommendationWeatherSnapshot(TodayClimateContext Climate, DateOnly Day, WeatherSelection Selection)
{
    public static RecommendationWeatherSnapshot Capture(WeatherDisplay display, DateOnly fallbackDay, DateTimeOffset now)
    {
        var climate = display.Climate.Band != ThermalBand.None && display.Forecast is { } forecast
            ? TodayWeatherRules.BuildContext(forecast, display.Climate.IsSaved, now) : TodayClimateContext.Empty;
        return new(climate, climate.Band != ThermalBand.None ? display.Forecast!.Day : fallbackDay, display.Selection);
    }
}
