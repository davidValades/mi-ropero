using System.Globalization;
using System.Text.Json;
using Wardrobe.Today.Models;

namespace Wardrobe.Today;

public static class OpenMeteoParser
{
    public static ForecastSnapshot ParseForecast(string json, WeatherArea area, DateTimeOffset downloadedAt)
    {
        using var document = JsonDocument.Parse(json); var root = document.RootElement;
        _ = GeoCell.Approximate(root.GetProperty("latitude").GetDouble(), root.GetProperty("longitude").GetDouble());
        var zone = root.GetProperty("timezone").GetString(); if (string.IsNullOrWhiteSpace(zone)) throw Invalid();
        var daily = root.GetProperty("daily"); var dates = daily.GetProperty("time");
        if (dates.GetArrayLength() != 1 || !DateOnly.TryParseExact(dates[0].GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) throw Invalid();
        var dailyUnits = root.GetProperty("daily_units");
        var min = Number(daily, dailyUnits, "temperature_2m_min", "°C", true, -100, 70);
        var max = Number(daily, dailyUnits, "temperature_2m_max", "°C", true, -100, 70);
        if (min > max) throw Invalid();
        var rain = Number(daily, dailyUnits, "precipitation_probability_max", "%", true, 0, 100);
        double? temperature = null, apparent = null, wind = null; int? code = null;
        if (root.TryGetProperty("current", out var current) && current.ValueKind == JsonValueKind.Object)
        {
            var units = root.GetProperty("current_units");
            temperature = Number(current, units, "temperature_2m", "°C", false, -100, 70);
            apparent = Number(current, units, "apparent_temperature", "°C", false, -100, 70);
            wind = Number(current, units, "wind_speed_10m", "km/h", false, 0, 400);
            var weather = Number(current, units, "weather_code", "wmo code", false, 0, 999);
            if (weather is { } w) { if (w != Math.Truncate(w)) throw Invalid(); code = (int)w; }
            if (!current.TryGetProperty("time", out var time) || !DateTime.TryParse(time.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) throw Invalid();
            if (DateOnly.FromDateTime(date) != day) { temperature = apparent = wind = null; code = null; }
        }
        return new(area, day, zone, downloadedAt, temperature, apparent, min, max, code, wind, rain);
    }
    private static double? Number(JsonElement section, JsonElement units, string name, string unit, bool array, double min, double max)
    {
        if (!section.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (array) { if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != 1) throw Invalid(); value = value[0]; }
        if (value.ValueKind == JsonValueKind.Null) return null;
        if (!units.TryGetProperty(name, out var given) || given.GetString() != unit || !value.TryGetDouble(out var number) || !double.IsFinite(number) || number < min || number > max) throw Invalid();
        return number;
    }
    public static IReadOnlyList<CityChoice> ParseCities(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("results", out var cities)) return [];
        var result = new List<CityChoice>();
        foreach (var city in cities.EnumerateArray().Take(5))
        {
            var name = city.GetProperty("name").GetString(); var country = city.GetProperty("country").GetString();
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(country)) continue;
            result.Add(new(city.GetProperty("id").ToString(), name, city.TryGetProperty("admin1", out var region) ? region.GetString() : null, country,
                GeoCell.Approximate(city.GetProperty("latitude").GetDouble(), city.GetProperty("longitude").GetDouble())));
        }
        return result;
    }
    private static InvalidDataException Invalid() => new("La previsión recibida no es válida.");
}
