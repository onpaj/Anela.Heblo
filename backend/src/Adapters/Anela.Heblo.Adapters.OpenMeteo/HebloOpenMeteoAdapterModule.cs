using Anela.Heblo.Domain.Features.Logistics.Weather;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Anela.Heblo.Adapters.OpenMeteo;

public static class HebloOpenMeteoAdapterModule
{
    private const int MaxRetryAttempts = 2;

    public static IServiceCollection AddOpenMeteoAdapter(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<WeatherForecastOptions>()
            .Bind(configuration.GetSection(WeatherForecastOptions.ConfigKey))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddMemoryCache();

        services.AddHttpClient<OpenMeteoWeatherForecastClient>((sp, client) =>
        {
            var settings = sp.GetRequiredService<IOptions<WeatherForecastOptions>>().Value;
            client.BaseAddress = new Uri("https://api.open-meteo.com");
            // Timeouts are enforced by the resilience pipeline below (per attempt and in total),
            // so the HttpClient-level timeout must not cut retries short.
            client.Timeout = Timeout.InfiniteTimeSpan;
        })
        .AddStandardResilienceHandler()
        .Configure((options, sp) =>
        {
            var settings = sp.GetRequiredService<IOptions<WeatherForecastOptions>>().Value;
            var attemptTimeout = TimeSpan.FromSeconds(settings.RequestTimeoutSeconds);

            options.AttemptTimeout.Timeout = attemptTimeout;
            options.Retry.MaxRetryAttempts = MaxRetryAttempts;
            options.Retry.Delay = TimeSpan.FromMilliseconds(500);
            options.TotalRequestTimeout.Timeout =
                attemptTimeout * (MaxRetryAttempts + 1) + TimeSpan.FromSeconds(5);

            options.CircuitBreaker.MinimumThroughput = MaxRetryAttempts + 1;
            options.CircuitBreaker.FailureRatio = 0.5;
            options.CircuitBreaker.BreakDuration = TimeSpan.FromSeconds(30);
            // Polly requires SamplingDuration >= 2 * AttemptTimeout.
            var minSampling = attemptTimeout * 2;
            options.CircuitBreaker.SamplingDuration =
                minSampling > TimeSpan.FromSeconds(30) ? minSampling : TimeSpan.FromSeconds(30);
        });

        services.AddTransient<IWeatherForecastClient>(
            sp => sp.GetRequiredService<OpenMeteoWeatherForecastClient>());

        return services;
    }
}
