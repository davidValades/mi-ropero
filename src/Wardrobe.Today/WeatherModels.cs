namespace Wardrobe.Today.Models;

public sealed record GeoCell(double Latitude, double Longitude)
{
    public bool IsValid => double.IsFinite(Latitude) && double.IsFinite(Longitude) &&
        Latitude is >= -90 and <= 90 && Longitude is >= -180 and <= 180 &&
        Math.Abs(Latitude * 10 - Math.Round(Latitude * 10)) < 0.000001 &&
        Math.Abs(Longitude * 10 - Math.Round(Longitude * 10)) < 0.000001;
    public static GeoCell Approximate(double latitude, double longitude)
    {
        if (!double.IsFinite(latitude) || !double.IsFinite(longitude) || latitude is < -90 or > 90 || longitude is < -180 or > 180)
            throw new ArgumentOutOfRangeException(nameof(latitude), "Zona no válida.");
        return new(Math.Round(latitude, 1, MidpointRounding.AwayFromZero), Math.Round(longitude, 1, MidpointRounding.AwayFromZero));
    }
}
public enum WeatherLocationMode { None, Automatic, Manual }
public enum ThermalBand { None, Cold, Cool, Mild, Hot }
public sealed record WeatherArea(GeoCell Cell, string Label);
public sealed record WeatherSelection(WeatherLocationMode Mode, WeatherArea? Area)
{
    public static WeatherSelection None => new(WeatherLocationMode.None, null);
}
public sealed record ForecastSnapshot(WeatherArea Area, DateOnly Day, string TimeZone,
    DateTimeOffset DownloadedAtUtc, double? TemperatureC, double? ApparentC,
    double? MinC, double? MaxC, int? WeatherCode, double? WindKmh, double? RainProbability)
{
    public int? DailyWeatherCode { get; init; }
    public double? DailyWindMaxKmh { get; init; }
    public IReadOnlyList<HourlyWeatherPoint>? Hourly { get; init; }
}
public sealed record HourlyWeatherPoint(DateTimeOffset InstantUtc, double? TemperatureC, double? ApparentC,
    int? WeatherCode, double? RainProbability, double? WindKmh);
public sealed record TodayClimateContext(ThermalBand Band, bool IsSaved, bool RainWarning, bool WindWarning, bool CoolLater)
{
    public bool IsApproximate { get; init; }
    public static TodayClimateContext Empty => new(ThermalBand.None, false, false, false, false);
}
public sealed record TodayWeatherRecord(int SchemaVersion, Guid? DeviceId, long Generation,
    WeatherSelection Selection, ForecastSnapshot? Forecast);
public sealed record WeatherDisplay(WeatherSelection Selection, ForecastSnapshot? Forecast,
    TodayClimateContext Climate, string Status, string? Error, bool IsBusy)
{
    public static WeatherDisplay Empty => new(WeatherSelection.None, null, TodayClimateContext.Empty, "Elige tu zona", null, false);
}
