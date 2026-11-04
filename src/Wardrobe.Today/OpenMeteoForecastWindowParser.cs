using System.Text;
using System.Text.Json;
using Wardrobe.Today.Models;

namespace Wardrobe.Today;

public static class OpenMeteoForecastWindowParser
{
    private static readonly (string Name, string Unit)[] DailyFields =
    [
        ("temperature_2m_min", "°C"), ("temperature_2m_max", "°C"),
        ("precipitation_probability_max", "%"), ("weather_code", "wmo code"), ("wind_speed_10m_max", "km/h")
    ];
    private static readonly (string Name, string Unit)[] HourlyFields =
    [
        ("temperature_2m", "°C"), ("apparent_temperature", "°C"), ("weather_code", "wmo code"),
        ("precipitation_probability", "%"), ("wind_speed_10m", "km/h")
    ];

    public static IReadOnlyList<ForecastSnapshot> ParseForecast(string json, WeatherArea area, DateTimeOffset downloadedAt)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var zoneId = root.GetProperty("timezone").GetString();
            if (string.IsNullOrWhiteSpace(zoneId) || DailyWeatherSummary.GetZone(zoneId) is not { } zone) throw Invalid();

            var daily = root.GetProperty("daily");
            var dailyTimes = daily.GetProperty("time");
            if (dailyTimes.ValueKind != JsonValueKind.Array || dailyTimes.GetArrayLength() != 4) throw Invalid();
            ValidateSection(daily, root.GetProperty("daily_units"), 4, DailyFields);
            var days = new DateOnly[4];
            for (var index = 0; index < days.Length; index++)
            {
                days[index] = LocalDay(Instant(dailyTimes[index]), zone);
                if (index > 0 && days[index] != days[index - 1].AddDays(1)) throw Invalid();
            }

            var hourly = root.GetProperty("hourly");
            var hourlyTimes = hourly.GetProperty("time");
            if (hourlyTimes.ValueKind != JsonValueKind.Array || hourlyTimes.GetArrayLength() == 0) throw Invalid();
            ValidateSection(hourly, root.GetProperty("hourly_units"), hourlyTimes.GetArrayLength(), HourlyFields);
            var buckets = new List<int>[] { [], [], [], [] };
            DateTimeOffset? previous = null;
            for (var index = 0; index < hourlyTimes.GetArrayLength(); index++)
            {
                var instant = Instant(hourlyTimes[index]);
                var dayIndex = LocalDay(instant, zone).DayNumber - days[0].DayNumber;
                if (previous is { } before && instant <= before || dayIndex is < 0 or >= 4) throw Invalid();
                buckets[dayIndex].Add(index);
                previous = instant;
            }

            var result = new List<ForecastSnapshot>(4);
            for (var index = 0; index < days.Length; index++)
            {
                if (buckets[index].Count == 0) throw Invalid();
                var snapshot = OpenMeteoParser.ParseForecast(Slice(root, daily, hourly, index, buckets[index]), area, downloadedAt);
                // The daily parser tolerates invalid optional hours by discarding them. A window must not hide that failure.
                if (snapshot.Hourly is null || snapshot.Hourly.Count != buckets[index].Count) throw Invalid();
                result.Add(snapshot);
            }
            return result;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or ArgumentException)
        {
            throw new InvalidDataException("La previsión recibida no es válida.", exception);
        }
    }

    private static void ValidateSection(JsonElement section, JsonElement units, int count, (string Name, string Unit)[] fields)
    {
        if (section.ValueKind != JsonValueKind.Object || units.ValueKind != JsonValueKind.Object ||
            !units.TryGetProperty("time", out var timeUnit) || timeUnit.GetString() != "unixtime") throw Invalid();
        foreach (var property in section.EnumerateObject())
            if (property.Value.ValueKind != JsonValueKind.Null &&
                (property.Value.ValueKind != JsonValueKind.Array || property.Value.GetArrayLength() != count)) throw Invalid();
        foreach (var (name, expectedUnit) in fields)
        {
            var hasValues = section.TryGetProperty(name, out var values) && values.ValueKind != JsonValueKind.Null;
            if (units.TryGetProperty(name, out var unit))
            {
                if (unit.GetString() != expectedUnit) throw Invalid();
            }
            else if (hasValues) throw Invalid();
        }
    }

    private static DateTimeOffset Instant(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var seconds)) throw Invalid();
        return DateTimeOffset.FromUnixTimeSeconds(seconds);
    }

    private static DateOnly LocalDay(DateTimeOffset instant, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);

    private static string Slice(JsonElement root, JsonElement daily, JsonElement hourly, int dayIndex, IReadOnlyList<int> hourIndices)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (var property in root.EnumerateObject())
            {
                // This operation requests forecast data only, so current readings never stand in for any day's weather.
                if (property.Name is "current" or "current_units") continue;
                writer.WritePropertyName(property.Name);
                if (property.Name == "daily") WriteSection(writer, daily, [dayIndex]);
                else if (property.Name == "hourly") WriteSection(writer, hourly, hourIndices);
                else property.Value.WriteTo(writer);
            }
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteSection(Utf8JsonWriter writer, JsonElement section, IReadOnlyList<int> indices)
    {
        writer.WriteStartObject();
        foreach (var property in section.EnumerateObject())
        {
            writer.WritePropertyName(property.Name);
            if (property.Value.ValueKind == JsonValueKind.Null) writer.WriteNullValue();
            else
            {
                writer.WriteStartArray();
                foreach (var index in indices) property.Value[index].WriteTo(writer);
                writer.WriteEndArray();
            }
        }
        writer.WriteEndObject();
    }

    private static InvalidDataException Invalid() => new("La previsión recibida no es válida.");
}
