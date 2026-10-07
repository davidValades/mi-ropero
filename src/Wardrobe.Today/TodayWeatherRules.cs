using Wardrobe.Today.Models;

namespace Wardrobe.Today;

public static class TodayWeatherRules
{
    public static ThermalBand Classify(double? apparentC, double? temperatureC)
    {
        var value = Finite(apparentC) ?? Finite(temperatureC);
        return value switch { null => ThermalBand.None, < 12 => ThermalBand.Cold, < 20 => ThermalBand.Cool, < 27 => ThermalBand.Mild, _ => ThermalBand.Hot };
    }
    public static bool CanReuseOnline(ForecastSnapshot forecast, WeatherArea area, DateOnly? localDay, DateTimeOffset now) =>
        SameDayAndArea(forecast, area, localDay) && now >= forecast.DownloadedAtUtc && now - forecast.DownloadedAtUtc <= TimeSpan.FromMinutes(30);
    public static bool CanGuideOutfits(ForecastSnapshot forecast, WeatherArea area, DateOnly? localDay, DateTimeOffset now, bool locationConfirmed) =>
        locationConfirmed && SameDayAndArea(forecast, area, localDay) && now >= forecast.DownloadedAtUtc && now - forecast.DownloadedAtUtc < TimeSpan.FromHours(24);
    public static TodayClimateContext BuildContext(ForecastSnapshot forecast, bool isSaved)
    {
        var band = Classify(forecast.ApparentC, forecast.TemperatureC);
        return new(band, isSaved, Finite(forecast.RainProbability) >= 60, Finite(forecast.WindKmh) >= 35,
            band == ThermalBand.Mild && Finite(forecast.MinC) < 14);
    }
    private static double? Finite(double? value) => value is { } number && double.IsFinite(number) ? number : null;
    private static bool SameDayAndArea(ForecastSnapshot forecast, WeatherArea area, DateOnly? day) =>
        area.Cell.IsValid && forecast.Area.Cell.IsValid && forecast.Area.Cell == area.Cell && day == forecast.Day;
}
