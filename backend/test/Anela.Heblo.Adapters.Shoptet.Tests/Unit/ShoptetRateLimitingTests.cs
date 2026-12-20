using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Anela.Heblo.Adapters.ShoptetApi;
using Anela.Heblo.Adapters.ShoptetApi.Analytics;
using Anela.Heblo.Adapters.ShoptetApi.IssuedInvoices;
using Anela.Heblo.Adapters.ShoptetApi.Orders;
using Anela.Heblo.Adapters.ShoptetApi.Products;
using Anela.Heblo.Adapters.ShoptetApi.Shipments;
using Anela.Heblo.Adapters.ShoptetApi.Stock;
using Anela.Heblo.Application.Features.ShipmentLabels;
using Anela.Heblo.Application.Features.ShoptetCustomers;
using Anela.Heblo.Domain.Features.Catalog.Eshop;
using Anela.Heblo.Domain.Features.Catalog.Stock;
using Anela.Heblo.Domain.Features.ProductPricing;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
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

    [Theory]
    [InlineData("0")]
    [InlineData("-2")]
    [InlineData("not-a-number")]
    public void TryAddShoptetApiThrottle_falls_back_to_default_rate_for_invalid_value(string configured)
    {
        // A bad pacing value must not stop the API at startup: AddShoptetApiAdapter runs in
        // every deployment, including ones that never configured the sync.
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ShoptetOrdersSync:RequestsPerSecond"] = configured,
        }).Build();
        var services = new ServiceCollection();

        var register = () => services.TryAddShoptetApiThrottle(configuration);

        register.Should().NotThrow();
        var throttle = services.BuildServiceProvider().GetRequiredService<ShoptetApiThrottle>();
        throttle.MinInterval.Should().Be(TimeSpan.FromSeconds(1d / 3.0));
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

    [Fact]
    public async Task Retry_clamps_an_excessive_Retry_After_header_to_the_maximum_backoff()
    {
        // Thufir question: does the retry itself cap a huge Retry-After, not only the throttle penalty?
        var logs = new CapturingLoggerProvider();
        var services = new ServiceCollection();
        services.AddLogging(b => b.AddProvider(logs));
        services.AddShoptetApiAdapter(BuildConfiguration());
        services.AddHttpClient<IShipmentClient, ShoptetShipmentClient>()
            .ConfigurePrimaryHttpMessageHandler(() => new StubHandler(
                (_, _) => Task.FromResult(TooManyRequests(TimeSpan.FromHours(1)))));
        var client = services.BuildServiceProvider().GetRequiredService<IShipmentClient>();

        // Cancel as soon as the first retry is scheduled; we only need the delay it chose.
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try { await client.HasDeliveredShipmentAsync("126023081", cts.Token); }
        catch (Exception) { /* cancelled while waiting for the scheduled retry */ }

        var delayMs = logs.Messages.Single(m => m.Contains("Retry 1 of")).Split("in ").Last().Split(' ')[0];
        int.Parse(delayMs).Should().BeLessThanOrEqualTo((int)ShoptetApiThrottleHandler.MaxBackoff.TotalMilliseconds);
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public List<string> Messages { get; } = new();
        public ILogger CreateLogger(string categoryName) => new Capture(this, categoryName);
        public void Dispose() { }

        private sealed class Capture(CapturingLoggerProvider owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> f)
            {
                if (category == "ShoptetRateLimitResilience") lock (owner.Messages) owner.Messages.Add(f(state, ex));
            }
        }
    }

    /// <summary>
    /// HttpClient names of every adapter client that <c>AddShoptetApiAdapter</c> puts on the shared
    /// throttle — the five with the 429-only retry plus stock and products with their own retry.
    /// </summary>
    public static TheoryData<string> ThrottledClients => new()
    {
        nameof(ShoptetOrderClient),
        nameof(IShipmentClient),
        nameof(IShoptetInvoiceClient),
        nameof(IShoptetCustomerClient),
        nameof(IEshopPriceListClient),
        nameof(IEshopStockClient),
        nameof(IEshopProductClient),
    };

    [Theory]
    [MemberData(nameof(ThrottledClients))]
    public async Task Client_waits_on_the_shared_throttle_for_every_429_retry_attempt(string clientName)
    {
        // Arrange — the real AddShoptetApiAdapter chain; only the network (primary handler) is stubbed.
        // A slow pacer (one slot per 400 ms) makes a throttle wait observable: the 429 asks for just
        // 100 ms, so without the throttle inside the retry both attempts would go out almost at once.
        var clock = Stopwatch.StartNew();
        var attempts = new List<TimeSpan>();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddShoptetApiAdapter(BuildConfiguration(requestsPerSecond: 2.5));
        // Stock and product clients retry with their own exponential backoff (1 s / 2 s base) and do not
        // honour Retry-After. Zero it so the only thing that can space the two attempts by >300 ms is the
        // shared throttle; otherwise the backoff alone would satisfy the assertion even with the throttle
        // placed outside the retry (Thufir finding int-guard-bypassable).
        services.Configure<ShoptetStockClientOptions>(o => o.RetryBaseDelaySeconds = 0);
        services.Configure<ShoptetProductClientOptions>(o => o.RetryBaseDelaySeconds = 0);
        services.AddHttpClient(clientName).ConfigurePrimaryHttpMessageHandler(() => new StubHandler((_, _) =>
        {
            lock (attempts)
            {
                attempts.Add(clock.Elapsed);
                return Task.FromResult(attempts.Count == 1
                    ? TooManyRequests(TimeSpan.FromMilliseconds(100))
                    : Ok(EmptyShipments));
            }
        }));
        await using var provider = services.BuildServiceProvider();
        var throttle = provider.GetRequiredService<ShoptetApiThrottle>();
        var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient(clientName);

        // A background job takes the current slot on the shared throttle.
        await throttle.WaitAsync(CancellationToken.None);
        var backgroundSlot = clock.Elapsed;

        // Act
        using var response = await client.GetAsync("https://api.myshoptet.com/api/shipments");

        // Assert — the first attempt queued behind the background job and the retry queued behind
        // the first attempt, i.e. both went through the same singleton throttle.
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        attempts.Should().HaveCount(2);
        (attempts[0] - backgroundSlot).Should().BeGreaterThan(MinThrottledGap,
            "the first attempt must wait for the slot the background job holds on the shared throttle");
        (attempts[1] - attempts[0]).Should().BeGreaterThan(MinThrottledGap,
            "the retry must wait for its own slot on the shared throttle, not only the 100 ms Retry-After");
    }

    /// <summary>Clearly above the 100 ms Retry-After, safely below the 400 ms throttle interval.</summary>
    private static readonly TimeSpan MinThrottledGap = TimeSpan.FromMilliseconds(300);

    private static IConfiguration BuildConfiguration(double requestsPerSecond = 100) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Shoptet:BaseUrl"] = "https://api.myshoptet.com/",
            ["Shoptet:ApiToken"] = "test-token",
            // Fast pacing by default so the tests measure retry behaviour, not the production 3 req/s.
            ["ShoptetOrdersSync:RequestsPerSecond"] = requestsPerSecond.ToString(System.Globalization.CultureInfo.InvariantCulture),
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
