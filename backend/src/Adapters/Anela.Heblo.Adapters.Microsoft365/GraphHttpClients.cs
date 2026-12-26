using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Polly;

namespace Anela.Heblo.Adapters.Microsoft365;

/// <summary>Names of the Microsoft Graph HTTP clients.</summary>
internal static class GraphHttpClients
{
    /// <summary>Shared client used for reads and writes. Deliberately has NO retry: it carries POST/PATCH/DELETE/uploads.</summary>
    public const string Default = "MicrosoftGraph";

    /// <summary>Client for idempotent GET calls only. Retries transient 502/503/504 with backoff.</summary>
    public const string ReadOnly = "MicrosoftGraphRead";
}

internal sealed class GraphReadRetryOptions
{
    public int MaxRetryAttempts { get; set; } = 3;
    public TimeSpan BaseDelay { get; set; } = TimeSpan.FromSeconds(2);
    /// <summary>Upper bound for a server-supplied Retry-After so one response cannot stall the sync for long.</summary>
    public TimeSpan MaxRetryAfter { get; set; } = TimeSpan.FromSeconds(30);
}

internal static class GraphReadClientExtensions
{
    internal static bool IsRetryableRead(HttpRequestMessage? request, HttpStatusCode? status) =>
        request is not null
        && (request.Method == HttpMethod.Get || request.Method == HttpMethod.Head)
        && status is HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;

    public static IServiceCollection AddGraphReadClient(this IServiceCollection services)
    {
        services.AddOptions<GraphReadRetryOptions>();

        services.AddHttpClient(GraphHttpClients.ReadOnly, _ => { })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                AllowAutoRedirect = true,
            })
            .AddResilienceHandler("microsoft-graph-read", (builder, context) =>
            {
                var opts = context.ServiceProvider.GetRequiredService<IOptions<GraphReadRetryOptions>>().Value;

                builder.AddRetry(new HttpRetryStrategyOptions
                {
                    MaxRetryAttempts = opts.MaxRetryAttempts,
                    BackoffType = DelayBackoffType.Exponential,
                    UseJitter = true,
                    Delay = opts.BaseDelay,
                    // Only idempotent GET/HEAD with a transient gateway status; exceptions are not retried.
                    ShouldHandle = args => new ValueTask<bool>(
                        args.Outcome.Result is { } r && IsRetryableRead(r.RequestMessage, r.StatusCode)),
                    DelayGenerator = args =>
                    {
                        var retryAfter = args.Outcome.Result?.Headers.RetryAfter;
                        TimeSpan? delay = retryAfter?.Delta
                            ?? (retryAfter?.Date is { } date ? date - DateTimeOffset.UtcNow : null);
                        if (delay is null)
                        {
                            return new ValueTask<TimeSpan?>((TimeSpan?)null);
                        }
                        var capped = delay.Value < TimeSpan.Zero ? TimeSpan.Zero
                            : delay.Value > opts.MaxRetryAfter ? opts.MaxRetryAfter : delay.Value;
                        return new ValueTask<TimeSpan?>(capped);
                    },
                });
            });

        return services;
    }
}
