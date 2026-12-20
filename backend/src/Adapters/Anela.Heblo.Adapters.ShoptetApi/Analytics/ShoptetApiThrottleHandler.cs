using System.Net;
using System.Net.Http.Headers;

namespace Anela.Heblo.Adapters.ShoptetApi.Analytics;

/// <summary>
/// Puts an adapter HttpClient (orders, shipments, stock, ...) on the process-wide
/// <see cref="ShoptetApiThrottle"/>, so interactive packing calls and background scans spend the
/// same Shoptet rate-limit budget instead of racing each other into 429s (issue #4545).
/// Every attempt waits for a slot; a 429 pushes the shared slot out by the server's
/// <c>Retry-After</c> (or <see cref="DefaultBackoff"/>), so every other caller backs off too.
/// The retry itself lives in the outer resilience handler — this handler only paces and penalizes.
/// </summary>
public sealed class ShoptetApiThrottleHandler : DelegatingHandler
{
    /// <summary>Back-off applied to the shared pacer when a 429 carries no usable Retry-After.</summary>
    public static readonly TimeSpan DefaultBackoff = TimeSpan.FromSeconds(2);

    /// <summary>Upper bound on a Retry-After we honour, so a bogus header cannot stall packing for minutes.</summary>
    public static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);

    private readonly ShoptetApiThrottle _throttle;

    public ShoptetApiThrottleHandler(ShoptetApiThrottle throttle)
    {
        _throttle = throttle;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        await _throttle.WaitAsync(cancellationToken);

        var response = await base.SendAsync(request, cancellationToken);

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
            _throttle.Penalize(GetBackoff(response.Headers.RetryAfter, DateTimeOffset.UtcNow));

        return response;
    }

    public static TimeSpan GetBackoff(RetryConditionHeaderValue? retryAfter, DateTimeOffset now)
    {
        TimeSpan? requested = retryAfter switch
        {
            { Delta: { } delta } => delta,
            { Date: { } date } => date - now,
            _ => null,
        };

        if (requested is not { } value || value <= TimeSpan.Zero)
            return DefaultBackoff;

        return value > MaxBackoff ? MaxBackoff : value;
    }
}
