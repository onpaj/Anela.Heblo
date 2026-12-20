using System.Text;
using Anela.Heblo.Adapters.ShoptetApi.Analytics;
using Anela.Heblo.Adapters.ShoptetApi.CustomerOrders;
using Anela.Heblo.Adapters.ShoptetApi.Customers;
using Anela.Heblo.Adapters.ShoptetApi.EshopUrl;
using Anela.Heblo.Adapters.ShoptetApi.Expedition;
using Anela.Heblo.Adapters.ShoptetApi.IssuedInvoices;
using Anela.Heblo.Adapters.ShoptetApi.IssuedInvoices.Mapping;
using Anela.Heblo.Adapters.ShoptetApi.Orders;
using Anela.Heblo.Adapters.ShoptetApi.Pricing;
using Anela.Heblo.Adapters.ShoptetApi.Products;
using Anela.Heblo.Adapters.ShoptetApi.Shipments;
using Anela.Heblo.Adapters.ShoptetApi.Stock;
using Anela.Heblo.Application.Features.CustomerOrders.Contracts;
using Anela.Heblo.Application.Features.Packaging.Contracts;
using Anela.Heblo.Application.Features.ShipmentLabels;
using Anela.Heblo.Application.Features.ShoptetCustomers;
using Anela.Heblo.Application.Features.ShoptetOrders;
using Anela.Heblo.Domain.Features.Catalog.Eshop;
using Anela.Heblo.Domain.Features.Catalog.EshopUrl;
using Anela.Heblo.Domain.Features.Catalog.Price;
using Anela.Heblo.Domain.Features.Catalog.Stock;
using Anela.Heblo.Domain.Features.Logistics;
using Anela.Heblo.Domain.Features.ProductPricing;
using Anela.Heblo.Application.Features.Logistics.Picking;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Retry;
using QuestPDF.Infrastructure;

namespace Anela.Heblo.Adapters.ShoptetApi;

public static class ShoptetApiAdapterServiceCollectionExtensions
{
    public static IServiceCollection AddShoptetApiAdapter(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        QuestPDF.Settings.License = LicenseType.Community;

        services.AddOptions<ShoptetApiSettings>()
            .Bind(configuration.GetSection(ShoptetApiSettings.ConfigurationKey));

        // One pacer for the whole token (#4545): interactive packing calls and background scans
        // must share the Shoptet rate-limit budget, and a 429 on any of them backs all of them off.
        services.TryAddShoptetApiThrottle(configuration);
        services.TryAddTransient<ShoptetApiThrottleHandler>();

        services.AddHttpClient<ShoptetOrderClient>((sp, client) =>
        {
            var settings = sp.GetRequiredService<IOptions<ShoptetApiSettings>>().Value;
            client.BaseAddress = new Uri(settings.BaseUrl);
            client.DefaultRequestHeaders.Add("Shoptet-Private-API-Token", settings.ApiToken);
        })
        .AddShoptetRateLimiting("shoptet-orders");
        services.AddTransient<IEshopOrderClient>(sp => sp.GetRequiredService<ShoptetOrderClient>());
        services.AddTransient<IShoptetOrderTestClient>(sp => sp.GetRequiredService<ShoptetOrderClient>());
        services.AddTransient<IShoptetExpeditionOrderSource>(sp => sp.GetRequiredService<ShoptetOrderClient>());

        var stockClient = services.AddHttpClient<IEshopStockClient, ShoptetStockClient>((sp, client) =>
        {
            var settings = sp.GetRequiredService<IOptions<ShoptetApiSettings>>().Value;
            client.BaseAddress = new Uri(settings.BaseUrl);
            client.DefaultRequestHeaders.Add("Shoptet-Private-API-Token", settings.ApiToken);
            client.Timeout = Timeout.InfiniteTimeSpan;
        });

        stockClient.AddResilienceHandler("shoptet-stock", (builder, context) =>
        {
            var opts = context.ServiceProvider.GetRequiredService<IOptions<ShoptetStockClientOptions>>().Value;
            var logger = context.ServiceProvider.GetRequiredService<ILoggerFactory>()
                .CreateLogger("ShoptetStockResilience");

            builder
                .AddRetry(new HttpRetryStrategyOptions
                {
                    MaxRetryAttempts = opts.MaxRetryAttempts,
                    BackoffType = DelayBackoffType.Exponential,
                    UseJitter = true,
                    Delay = TimeSpan.FromSeconds(opts.RetryBaseDelaySeconds),
                    ShouldHandle = args =>
                    {
                        if (args.Outcome.Exception is OperationCanceledException oce &&
                            oce.CancellationToken.IsCancellationRequested)
                        {
                            return new ValueTask<bool>(false);
                        }
                        return new ValueTask<bool>(HttpClientResiliencePredicates.IsTransient(args.Outcome));
                    },
                    OnRetry = args =>
                    {
                        logger.LogWarning(
                            "Retrying {OperationName}. Attempt {AttemptNumber} of {MaxAttempts}. ExceptionType={ExceptionType} ExceptionMessage={ExceptionMessage}",
                            "ShoptetStockClient.ListAsync",
                            args.AttemptNumber + 1,
                            opts.MaxRetryAttempts,
                            args.Outcome.Exception?.GetType().Name,
                            args.Outcome.Exception?.Message);
                        return ValueTask.CompletedTask;
                    }
                })
                .AddTimeout(TimeSpan.FromSeconds(opts.TimeoutSeconds));
        });

        // Inner: paces every retry attempt on the shared Shoptet budget.
        stockClient.AddHttpMessageHandler<ShoptetApiThrottleHandler>();

        var productClient = services.AddHttpClient<IEshopProductClient, ShoptetProductClient>((sp, client) =>
        {
            var settings = sp.GetRequiredService<IOptions<ShoptetApiSettings>>().Value;
            client.BaseAddress = new Uri(settings.BaseUrl);
            client.DefaultRequestHeaders.Add("Shoptet-Private-API-Token", settings.ApiToken);
            client.Timeout = Timeout.InfiniteTimeSpan;
        });

        productClient.AddResilienceHandler("shoptet-products", (builder, context) =>
        {
            var opts = context.ServiceProvider.GetRequiredService<IOptions<ShoptetProductClientOptions>>().Value;
            var logger = context.ServiceProvider.GetRequiredService<ILoggerFactory>()
                .CreateLogger("ShoptetProductResilience");

            builder
                .AddRetry(new HttpRetryStrategyOptions
                {
                    MaxRetryAttempts = opts.MaxRetryAttempts,
                    BackoffType = DelayBackoffType.Exponential,
                    UseJitter = true,
                    Delay = TimeSpan.FromSeconds(opts.RetryBaseDelaySeconds),
                    // IsTransient covers 5xx, 408 and 429 (Shoptet rate limit).
                    ShouldHandle = args =>
                    {
                        if (args.Outcome.Exception is OperationCanceledException oce &&
                            oce.CancellationToken.IsCancellationRequested)
                        {
                            return new ValueTask<bool>(false);
                        }
                        return new ValueTask<bool>(HttpClientResiliencePredicates.IsTransient(args.Outcome));
                    },
                    OnRetry = args =>
                    {
                        logger.LogWarning(
                            "Retrying {OperationName}. Attempt {AttemptNumber} of {MaxAttempts}. StatusCode={StatusCode} ExceptionType={ExceptionType} ExceptionMessage={ExceptionMessage}",
                            "ShoptetProductClient.ListAsync",
                            args.AttemptNumber + 1,
                            opts.MaxRetryAttempts,
                            (int?)args.Outcome.Result?.StatusCode,
                            args.Outcome.Exception?.GetType().Name,
                            args.Outcome.Exception?.Message);
                        return ValueTask.CompletedTask;
                    }
                })
                .AddTimeout(TimeSpan.FromSeconds(opts.TimeoutSeconds));
        });

        // Inner: paces every retry attempt on the shared Shoptet budget.
        productClient.AddHttpMessageHandler<ShoptetApiThrottleHandler>();

        services.AddHttpClient<IShoptetInvoiceClient, ShoptetInvoiceClient>((sp, client) =>
        {
            var settings = sp.GetRequiredService<IOptions<ShoptetApiSettings>>().Value;
            client.BaseAddress = new Uri(settings.BaseUrl);
            client.DefaultRequestHeaders.Add("Shoptet-Private-API-Token", settings.ApiToken);
        })
        .AddShoptetRateLimiting("shoptet-invoices");

        services.AddHttpClient<IShipmentClient, ShoptetShipmentClient>((sp, client) =>
        {
            var settings = sp.GetRequiredService<IOptions<ShoptetApiSettings>>().Value;
            client.BaseAddress = new Uri(settings.BaseUrl);
            client.DefaultRequestHeaders.Add("Shoptet-Private-API-Token", settings.ApiToken);
        })
        .AddShoptetRateLimiting("shoptet-shipments");

        // Customer-care order lookups (MCP FindCustomerOrders / GetCustomerOrder) — GET-only client.
        services.AddHttpClient<ICustomerOrderSource, ShoptetCustomerOrderSource>((sp, client) =>
        {
            var settings = sp.GetRequiredService<IOptions<ShoptetApiSettings>>().Value;
            client.BaseAddress = new Uri(settings.BaseUrl);
            client.DefaultRequestHeaders.Add("Shoptet-Private-API-Token", settings.ApiToken);
        });

        services.AddHttpClient<IShoptetCustomerClient, ShoptetCustomerClient>((sp, client) =>
        {
            var settings = sp.GetRequiredService<IOptions<ShoptetApiSettings>>().Value;
            client.BaseAddress = new Uri(settings.BaseUrl);
            client.DefaultRequestHeaders.Add("Shoptet-Private-API-Token", settings.ApiToken);
        })
        .AddShoptetRateLimiting("shoptet-customers");

        services.AddHttpClient<IEshopPriceListClient, ShoptetPriceListClient>((sp, client) =>
        {
            var settings = sp.GetRequiredService<IOptions<ShoptetApiSettings>>().Value;
            client.BaseAddress = new Uri(settings.BaseUrl);
            client.DefaultRequestHeaders.Add("Shoptet-Private-API-Token", settings.ApiToken);
        })
        .AddShoptetRateLimiting("shoptet-pricelists");

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IProductPriceEshopClient, ShoptetEshopPriceClient>();

        services.Configure<ShoptetStockClientOptions>(
            configuration.GetSection(ShoptetStockClientOptions.SettingsKey));
        services.Configure<ShoptetProductClientOptions>(
            configuration.GetSection(ShoptetProductClientOptions.SettingsKey));

        services.AddTransient<IPickingListSource, ShoptetApiExpeditionListSource>();
        services.AddTransient<IPackingOrderClient, ShoptetApiPackingOrderClient>();
        services.AddTransient<IPackingOrderCountSource, ShoptetApiPackingOrderClient>();
        services.AddTransient<IPackingOrderShippingSource, ShoptetApiPackingOrderClient>();

        services.AddHttpClient<IProductEshopUrlClient, HeurekaProductFeedClient>();
        services.Configure<HeurekaFeedOptions>(configuration.GetSection(HeurekaFeedOptions.ConfigKey));

        services.AddSingleton<BillingMethodMapper>();
        services.AddSingleton<ShippingMethodMapper>();
        services.AddSingleton<ShoptetInvoiceMapper>();
        services.AddSingleton<ShoptetApiInvoiceSource>();
        services.AddSingleton<IShippingMethodCatalog, ShippingMethodCatalog>();

        // shoptet_raw reporting mirror — no-op unless ShoptetOrdersSync:ConnectionString is set.
        services.AddShoptetOrdersAnalytics(configuration);

        return services;
    }

    /// <summary>
    /// Shares the process-wide <see cref="ShoptetApiThrottle"/> and retries Shoptet's
    /// <c>429 too-many-requests</c> honouring <c>Retry-After</c> (#4545). Only 429 is retried: Shoptet
    /// rejects a rate-limited request before processing it, so replaying a POST/PATCH is safe, while
    /// 5xx and network failures keep surfacing as before (a write may already have landed).
    /// </summary>
    private static IHttpClientBuilder AddShoptetRateLimiting(this IHttpClientBuilder builder, string name)
    {
        // Outer: 429 retry. Inner (added after): throttle, so every attempt waits for a shared slot.
        builder.AddResilienceHandler(name, (pipeline, context) =>
        {
            var logger = context.ServiceProvider.GetRequiredService<ILoggerFactory>()
                .CreateLogger("ShoptetRateLimitResilience");

            pipeline.AddRetry(new HttpRetryStrategyOptions
            {
                MaxRetryAttempts = ShoptetRateLimitMaxRetryAttempts,
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                Delay = TimeSpan.FromSeconds(1),
                MaxDelay = ShoptetApiThrottleHandler.MaxBackoff,
                // Not ShouldRetryAfterHeader: that honours an arbitrarily large Retry-After and ignores MaxDelay.
                // Clamp it to MaxBackoff the same way the shared throttle does; no header -> exponential back-off.
                DelayGenerator = args =>
                {
                    var retryAfter = args.Outcome.Result?.Headers.RetryAfter;
                    return new ValueTask<TimeSpan?>(retryAfter is null
                        ? null
                        : ShoptetApiThrottleHandler.GetBackoff(retryAfter, DateTimeOffset.UtcNow));
                },
                ShouldHandle = args => ValueTask.FromResult(IsShoptetRateLimited(args.Outcome)),
                OnRetry = args =>
                {
                    var request = args.Outcome.Result?.RequestMessage;
                    logger.LogWarning(
                        "Shoptet rate-limited {Client} {Method} {Path}. Retry {AttemptNumber} of {MaxAttempts} in {DelayMs} ms",
                        name,
                        request?.Method.Method,
                        request?.RequestUri?.AbsolutePath,
                        args.AttemptNumber + 1,
                        ShoptetRateLimitMaxRetryAttempts,
                        (int)args.RetryDelay.TotalMilliseconds);
                    return ValueTask.CompletedTask;
                },
            });
        });

        return builder.AddHttpMessageHandler<ShoptetApiThrottleHandler>();
    }

    /// <summary>Retries after a 429 before giving up and letting the caller surface it.</summary>
    private const int ShoptetRateLimitMaxRetryAttempts = 3;

    private static bool IsShoptetRateLimited(Outcome<HttpResponseMessage> outcome) =>
        outcome.Result?.StatusCode == System.Net.HttpStatusCode.TooManyRequests;
}
