namespace Wardrobe.Web.Today;
public static class OpenMeteoParser
{
    public static ForecastSnapshot ParseForecast(string json, WeatherArea area, DateTimeOffset downloadedAt)
        => Wardrobe.Today.OpenMeteoParser.ParseForecast(json, area, downloadedAt);
    public static IReadOnlyList<CityChoice> ParseCities(string json) => Wardrobe.Today.OpenMeteoParser.ParseCities(json);
}
