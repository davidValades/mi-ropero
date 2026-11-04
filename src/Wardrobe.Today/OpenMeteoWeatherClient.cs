using System.Globalization;
using Wardrobe.Today.Models;

namespace Wardrobe.Today;

public sealed class OpenMeteoWeatherClient(HttpClient client, TimeProvider clock, Action<HttpRequestMessage>? configureRequest = null) : IWeatherClient, IForecastWindowClient, IDisposable
{
    public async Task<ForecastSnapshot> GetForecastAsync(WeatherArea area, CancellationToken cancellationToken)
    {
        if (!area.Cell.IsValid) throw new ArgumentException("Zona no válida.", nameof(area));
        var url = "https://api.open-meteo.com/v1/forecast?latitude=" + area.Cell.Latitude.ToString("0.0", CultureInfo.InvariantCulture) +
            "&longitude=" + area.Cell.Longitude.ToString("0.0", CultureInfo.InvariantCulture) +
            "&forecast_days=1&timezone=auto&timeformat=unixtime&temperature_unit=celsius&wind_speed_unit=kmh" +
            "&current=temperature_2m,apparent_temperature,weather_code,wind_speed_10m" +
            "&daily=temperature_2m_min,temperature_2m_max,precipitation_probability_max,weather_code,wind_speed_10m_max" +
            "&hourly=temperature_2m,apparent_temperature,weather_code,precipitation_probability,wind_speed_10m";
        return OpenMeteoParser.ParseForecast(await Get(url, cancellationToken), area, clock.GetUtcNow());
    }
    public async Task<IReadOnlyList<ForecastSnapshot>> GetFourDayForecastAsync(WeatherArea area, CancellationToken cancellationToken)
    {
        if (!area.Cell.IsValid) throw new ArgumentException("Zona no válida.", nameof(area));
        var url = "https://api.open-meteo.com/v1/forecast?latitude=" + area.Cell.Latitude.ToString("0.0", CultureInfo.InvariantCulture) +
            "&longitude=" + area.Cell.Longitude.ToString("0.0", CultureInfo.InvariantCulture) +
            "&forecast_days=4&timezone=auto&timeformat=unixtime&temperature_unit=celsius&wind_speed_unit=kmh" +
            "&daily=temperature_2m_min,temperature_2m_max,precipitation_probability_max,weather_code,wind_speed_10m_max" +
            "&hourly=temperature_2m,apparent_temperature,weather_code,precipitation_probability,wind_speed_10m";
        return OpenMeteoForecastWindowParser.ParseForecast(await Get(url, cancellationToken), area, clock.GetUtcNow());
    }
    public async Task<IReadOnlyList<CityChoice>> SearchCitiesAsync(string query, CancellationToken cancellationToken)
    {
        query = query.Trim(); if (query.Length is < 2 or > 100) return [];
        return OpenMeteoParser.ParseCities(await Get("https://geocoding-api.open-meteo.com/v1/search?name=" + Uri.EscapeDataString(query) + "&count=5&language=es&format=json", cancellationToken));
    }
    private async Task<string> Get(string url, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        configureRequest?.Invoke(request);
        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken);
    }
    public void Dispose() => client.Dispose();
}
