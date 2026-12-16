using System.Net.Http;
using System.Text.Json;

namespace FloatPixel.Core.Services;

public sealed record WeatherSnapshot(
    bool Available,
    int Temp,
    int High,
    int Low,
    string Condition,
    string UnitSymbol);

public sealed class WeatherService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };
    private WeatherSnapshot? _cached;
    private DateTimeOffset _lastFetch = DateTimeOffset.MinValue;

    public async Task<WeatherSnapshot> GetWeatherAsync(double? lat, double? lon, bool fahrenheit)
    {
        if (_cached is not null && DateTimeOffset.UtcNow - _lastFetch < TimeSpan.FromMinutes(25))
        {
            return _cached;
        }

        double useLat = lat ?? 28.6139;
        double useLon = lon ?? 77.2090;

        try
        {
            if (lat is null || lon is null)
            {
                var geoJson = await Http.GetStringAsync("https://ipapi.co/json/");
                using var geoDoc = JsonDocument.Parse(geoJson);
                if (geoDoc.RootElement.TryGetProperty("latitude", out var la) &&
                    geoDoc.RootElement.TryGetProperty("longitude", out var lo))
                {
                    useLat = la.GetDouble();
                    useLon = lo.GetDouble();
                }
            }
        }
        catch { }

        try
        {
            string unit = fahrenheit ? "fahrenheit" : "celsius";
            string url = $"https://api.open-meteo.com/v1/forecast?latitude={useLat:F4}&longitude={useLon:F4}&current=temperature_2m,weather_code&daily=temperature_2m_max,temperature_2m_min&temperature_unit={unit}&timezone=auto";
            var json = await Http.GetStringAsync(url);
            using var doc = JsonDocument.Parse(json);

            var current = doc.RootElement.GetProperty("current");
            int temp = (int)Math.Round(current.GetProperty("temperature_2m").GetDouble());
            int code = current.GetProperty("weather_code").GetInt32();

            var daily = doc.RootElement.GetProperty("daily");
            int high = (int)Math.Round(daily.GetProperty("temperature_2m_max")[0].GetDouble());
            int low = (int)Math.Round(daily.GetProperty("temperature_2m_min")[0].GetDouble());

            _cached = new WeatherSnapshot(true, temp, high, low, DecodeWmoCode(code), fahrenheit ? "°F" : "°");
            _lastFetch = DateTimeOffset.UtcNow;
            return _cached;
        }
        catch
        {
            return _cached ?? new WeatherSnapshot(false, 20, 24, 15, "Clear", fahrenheit ? "°F" : "°");
        }
    }

    private static string DecodeWmoCode(int code) => code switch
    {
        0 => "Clear",
        1 or 2 => "Partly cloudy",
        3 => "Cloudy",
        45 or 48 => "Fog",
        51 or 53 or 55 => "Drizzle",
        61 or 63 or 65 or 80 or 81 or 82 => "Rain",
        71 or 73 or 75 => "Snow",
        95 or 96 or 99 => "Thunderstorm",
        _ => "Clear"
    };
}
