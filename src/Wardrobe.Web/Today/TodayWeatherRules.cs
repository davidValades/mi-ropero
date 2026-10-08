namespace Wardrobe.Web.Today;

public static class TodayWeatherRules
{
    public static ThermalBand Classify(double? apparentC, double? temperatureC) => Wardrobe.Today.TodayWeatherRules.Classify(apparentC, temperatureC);
    public static bool CanReuseOnline(ForecastSnapshot forecast, WeatherArea area, DateOnly? localDay, DateTimeOffset now)
        => Wardrobe.Today.TodayWeatherRules.CanReuseOnline(forecast, area, localDay, now);
    public static bool CanGuideOutfits(ForecastSnapshot forecast, WeatherArea area, DateOnly? localDay, DateTimeOffset now, bool locationConfirmed)
        => Wardrobe.Today.TodayWeatherRules.CanGuideOutfits(forecast, area, localDay, now, locationConfirmed);
    public static TodayClimateContext BuildContext(ForecastSnapshot forecast, bool isSaved)
        => Wardrobe.Today.TodayWeatherRules.BuildContext(forecast, isSaved);
    public static TodayClimateContext BuildContext(ForecastSnapshot forecast, bool isSaved, DateTimeOffset now)
        => Wardrobe.Today.TodayWeatherRules.BuildContext(forecast,isSaved,now);
}
