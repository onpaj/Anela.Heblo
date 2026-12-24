using System.ComponentModel.DataAnnotations;

namespace Anela.Heblo.Adapters.OpenMeteo;

public sealed class WeatherForecastOptions
{
    public const string ConfigKey = "WeatherForecast";

    [Required, MinLength(1)]
    public List<WeatherCity> Cities { get; init; } = new();
    public int CacheDurationMinutes { get; init; } = 180;
    public int RequestTimeoutSeconds { get; init; } = 5;

    /// <summary>
    /// How long the last successful forecast is kept as a fallback (last-known-good) and served
    /// when Open-Meteo is unavailable after the fresh cache entry has expired.
    /// </summary>
    [Range(1, 10080)]
    public int StaleCacheDurationMinutes { get; init; } = 1440;
}

public sealed class WeatherCity
{
    public string Name { get; init; } = string.Empty;
    public double Latitude { get; init; }
    public double Longitude { get; init; }
}
