using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Anela.Heblo.Adapters.ShoptetApi;
using Anela.Heblo.Adapters.ShoptetApi.Analytics;
using Anela.Heblo.Adapters.ShoptetApi.Shipments;
using Anela.Heblo.Application.Features.ShipmentLabels;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Anela.Heblo.Adapters.Shoptet.Tests.Unit;

/// <summary>
/// Issue #4545: interactive Shoptet calls (shipments, order status) must share the process-wide
/// <see cref="ShoptetApiThrottle"/> with background scans and retry a 429 instead of surfacing it
/// to the packer as a 500/503.
/// </summary>
public class ShoptetRateLimitingTests
{
    private const string EmptyShipments = "{\"data\":{\"items\":[]},\"errors\":null}";

    [Fact]
    public void GetBackoff_uses_Retry_After_delta()
    {
        var backoff = ShoptetApiThrottleHandler.GetBackoff(
            new RetryConditionHeaderValue(TimeSpan.FromSeconds(5)), DateTimeOffset.UtcNow);

        backoff.Should().Be(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void GetBackoff_uses_Retry_After_date_relative_to_now()
    {
        var now = new DateTimeOffset(2026, 10, 21, 8, 20, 0, TimeSpan.Zero);

        var backoff = ShoptetApiThrottleHandler.GetBackoff(
            new RetryConditionHeaderValue(now.AddSeconds(7)), now);

        backoff.Should().Be(TimeSpan.FromSeconds(7));
    }

    [Fact]
    public void GetBackoff_falls_back_to_default_without_a_usable_header()
    {
        var now = DateTimeOffset.UtcNow;

        ShoptetApiThrottleHandler.GetBackoff(null, now)
            .Should().Be(ShoptetApiThrottleHandler.DefaultBackoff);
        ShoptetApiThrottleHandler.GetBackoff(new RetryConditionHeaderValue(now.AddSeconds(-3)), now)
            .Should().Be(ShoptetApiThrottleHandler.DefaultBackoff);
    }

    [Fact]
    public void GetBackoff_caps_an_excessive_Retry_After()
    {
        var backoff = ShoptetApiThrottleHandler.GetBackoff(
            new RetryConditionHeaderValue(TimeSpan.FromMinutes(10)), DateTimeOffset.UtcNow);

        backoff.Should().Be(ShoptetApiThrottleHandler.MaxBackoff);
    }

    [Fact]
    public async Task Handler_penalizes_the_shared_throttle_on_429()
    {
        // Arrange — fast throttle so only the penalty can account for the wait.
        var throttle = new ShoptetApiThrottle(requestsPerSecond: 1000);
        using var invoker = new HttpMessageInvoker(new ShoptetApiThrottleHandler(throttle)
        {
            InnerHandler = new StubHandler((_, _) => Task.FromResult(TooManyRequests(TimeSpan.FromMilliseconds(300)))),
        });

        // Act
        using var response = await invoker.SendAsync(
            new HttpRequestMessage(HttpMethod.Get, "https://api.myshoptet.com/api/shipments"), CancellationToken.None);
        var stopwatch = Stopwatch.StartNew();
        await throttle.WaitAsync(CancellationToken.None);

        // Assert — the 429 is passed through untouched, and any other caller now backs off.
        response.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        stopwatch.Elapsed.Should().BeGreaterThan(TimeSpan.FromMilliseconds(200));
    }

    [Fact]
    public async Task Handler_does_not_penalize_on_success()
    {
        var throttle = new ShoptetApiThrottle(requestsPerSecond: 1000);
        using var invoker = new HttpMessageInvoker(new ShoptetApiThrottleHandler(throttle)
        {
            InnerHandler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK))),
        });

        using var response = await invoker.SendAsync(
            new HttpRequestMessage(HttpMethod.Get, "https://api.myshoptet.com/api/shipments"), CancellationToken.None);
        var stopwatch = Stopwatch.StartNew();
        await throttle.WaitAsync(CancellationToken.None);

        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromMilliseconds(150));
    }

    [Fact]
    public void AddShoptetApiAdapter_registers_a_single_shared_throttle()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        services.AddShoptetApiAdapter(BuildConfiguration());
        services.TryAddShoptetApiThrottle(BuildConfiguration());

        services.Count(d => d.ServiceType == typeof(ShoptetApiThrottle)).Should().Be(1);
    }

    [Fact]
    public async Task Shipment_client_retries_a_429_and_succeeds()
    {
        // Arrange — the packing flow's FetchShipmentsAsync, rate-limited once.
        var calls = 0;
        var provider = BuildProvider((_, _) =>
        {
            calls++;
            return Task.FromResult(calls == 1 ? TooManyRequests(TimeSpan.FromMilliseconds(100)) : Ok(EmptyShipments));
        });
        var client = provider.GetRequiredService<IShipmentClient>();

        // Act
        var delivered = await client.HasDeliveredShipmentAsync("126023081");

        // Assert
        delivered.Should().BeFalse();
        calls.Should().Be(2);
    }

    [Fact]
    public async Task Shipment_client_retries_a_rate_limited_POST()
    {
        // Shoptet rejects a 429 before processing, so replaying a write is safe.
        var calls = 0;
        var provider = BuildProvider((_, _) =>
        {
            calls++;
            return Task.FromResult(calls == 1 ? TooManyRequests(TimeSpan.FromMilliseconds(100)) : Ok("{}"));
        });
        var client = provider.GetRequiredService<IShipmentClient>();

        await client.CancelShipmentAsync(Guid.NewGuid());

        calls.Should().Be(2);
    }

    [Fact]
    public async Task Shipment_client_does_not_retry_a_server_error()
    {
        // 5xx may mean the write already landed, so it keeps surfacing exactly as before.
        var calls = 0;
        var provider = BuildProvider((_, _) =>
        {
            calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            {
                Content = new StringContent("down"),
            });
        });
        var client = provider.GetRequiredService<IShipmentClient>();

        var act = () => client.CancelShipmentAsync(Guid.NewGuid());

        await act.Should().ThrowAsync<HttpRequestException>();
        calls.Should().Be(1);
    }

    private static IConfiguration BuildConfiguration() =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Shoptet:BaseUrl"] = "https://api.myshoptet.com/",
            ["Shoptet:ApiToken"] = "test-token",
            // Fast pacing so the tests measure retry behaviour, not the production 3 req/s.
            ["ShoptetOrdersSync:RequestsPerSecond"] = "100",
        }).Build();

    private static IServiceProvider BuildProvider(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddShoptetApiAdapter(BuildConfiguration());

        services.AddHttpClient<IShipmentClient, ShoptetShipmentClient>()
            .ConfigurePrimaryHttpMessageHandler(() => new StubHandler(handler));

        return services.BuildServiceProvider();
    }

    private static HttpResponseMessage Ok(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };

    private static HttpResponseMessage TooManyRequests(TimeSpan retryAfter)
    {
        var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent("{\"errors\":[{\"errorCode\":\"too-many-requests\"}]}"),
        };
        response.Headers.RetryAfter = new RetryConditionHeaderValue(retryAfter);
        return response;
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => _handler(request, ct);
    }
}
