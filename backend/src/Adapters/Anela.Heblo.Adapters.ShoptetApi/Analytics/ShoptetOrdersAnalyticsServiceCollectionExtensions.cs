using System.Globalization;
using Anela.Heblo.Adapters.ShoptetApi.Orders;
using Anela.Heblo.Domain.Features.BackgroundJobs;
using Anela.Heblo.Persistence.ShoptetOrders;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Anela.Heblo.Xcc.Telemetry;
using Npgsql;

namespace Anela.Heblo.Adapters.ShoptetApi.Analytics;

public static class ShoptetOrdersAnalyticsServiceCollectionExtensions
{
    /// <summary>
    /// Registers the shoptet_raw mirror. Like the flexi_raw stack, the whole thing stays
    /// unregistered when no connection string is configured, so an unconfigured environment is inert.
    /// </summary>
    public static IServiceCollection AddShoptetOrdersAnalytics(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration[$"{ShoptetOrdersSyncOptions.ConfigurationKey}:ConnectionString"];
        if (string.IsNullOrWhiteSpace(connectionString))
            return services;

        // A non-blank value still need not be a connection string: a Key Vault placeholder, or a
        // typo'd secret name resolving to prose, both clear the blank check and then throw inside
        // NpgsqlDataSourceBuilder — during registration, which takes the whole API down at boot
        // rather than leaving one reporting job unregistered. Reporting is never worth that.
        if (!IsParseableConnectionString(connectionString, out var parseError))
        {
            services.AddStartupWarning(
                "ShoptetOrdersSync",
                $"{ShoptetOrdersSyncOptions.ConfigurationKey}:ConnectionString is set but is not a "
                + "valid Npgsql connection string; the shoptet_raw mirror stays "
                + "unregistered. Check the Key Vault secret "
                + $"{ShoptetOrdersSyncOptions.ConfigurationKey}--ConnectionString.",
                // The parser error can echo part of the connection string, so it stays out of Application Insights.
                $"{ShoptetOrdersSyncOptions.ConfigurationKey}:ConnectionString is set but is not a "
                + $"valid Npgsql connection string ({parseError}); the shoptet_raw mirror stays "
                + "unregistered. Check the Key Vault secret "
                + $"{ShoptetOrdersSyncOptions.ConfigurationKey}--ConnectionString.");
            return services;
        }

        services.Configure<ShoptetOrdersSyncOptions>(
            configuration.GetSection(ShoptetOrdersSyncOptions.ConfigurationKey));

        var maxPoolSize = configuration.GetValue<int?>(
            $"{ShoptetOrdersSyncOptions.ConfigurationKey}:MaxPoolSize") ?? 10;

        services.AddShoptetOrdersPersistenceServices(connectionString, maxPoolSize);

        services.TryAddShoptetApiThrottle(configuration);
        services.TryAddTimeProvider();

        services.AddHttpClient<IShoptetOrderAnalyticsClient, ShoptetOrderAnalyticsClient>((sp, client) =>
        {
            var settings = sp.GetRequiredService<IOptions<ShoptetApiSettings>>().Value;
            var options = sp.GetRequiredService<IOptions<ShoptetOrdersSyncOptions>>().Value;
            client.BaseAddress = new Uri(settings.BaseUrl);
            client.DefaultRequestHeaders.Add("Shoptet-Private-API-Token", settings.ApiToken);
            client.Timeout = TimeSpan.FromSeconds(options.RequestTimeoutSeconds);
        });

        services.AddScoped<IShoptetOrderStore, ShoptetOrderStore>();
        services.AddScoped<IShoptetSyncWatermarkRepository, ShoptetSyncWatermarkRepository>();
        services.AddScoped<ShoptetOrderIngestor>();
        services.AddScoped<ShoptetOrderBackfillService>();
        services.AddScoped<ShoptetOrderIncrementalSyncService>();
        services.AddScoped<IShoptetEntitySyncService>(sp => sp.GetRequiredService<ShoptetOrderBackfillService>());
        services.AddScoped<IShoptetEntitySyncService>(sp => sp.GetRequiredService<ShoptetOrderIncrementalSyncService>());
        services.AddScoped<IShoptetOrderFactRefresher, ShoptetOrderFactRefresher>();
        services.AddScoped<IShoptetOrdersSyncService, ShoptetOrdersSyncService>();
        // Both registrations are needed: the discovery service resolves IRecurringJob to read the
        // metadata, and Hangfire's activator resolves the concrete type when the job actually runs.
        services.AddScoped<ShoptetOrdersSyncJob>();
        services.AddScoped<IRecurringJob, ShoptetOrdersSyncJob>();

        return services;
    }

    /// <summary>
    /// Registers the process-wide Shoptet pacer once. Singleton: the API token has a single
    /// rate-limit budget, so the sync and every adapter client (packing, shipments, order status)
    /// have to queue behind the same clock. The rate stays on the existing
    /// <c>ShoptetOrdersSync:RequestsPerSecond</c> knob so there is only one value to tune.
    /// </summary>
    public static IServiceCollection TryAddShoptetApiThrottle(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        if (services.Any(d => d.ServiceType == typeof(ShoptetApiThrottle)))
            return services;

        services.AddSingleton(new ShoptetApiThrottle(ReadRequestsPerSecond(services, configuration)));
        return services;
    }

    private const double DefaultRequestsPerSecond = 3.0;

    /// <summary>
    /// The throttle now registers in every deployment (via <c>AddShoptetApiAdapter</c>), so a bad
    /// value here must not take the API down at boot: anything that is not a positive finite number
    /// falls back to the default with a warning instead of reaching the throwing constructor.
    /// </summary>
    private static double ReadRequestsPerSecond(IServiceCollection services, IConfiguration configuration)
    {
        var key = $"{ShoptetOrdersSyncOptions.ConfigurationKey}:RequestsPerSecond";
        var raw = configuration[key];
        if (string.IsNullOrWhiteSpace(raw))
            return DefaultRequestsPerSecond;

        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            && double.IsFinite(value)
            && value > 0)
            return value;

        services.AddStartupWarning(
            "ShoptetOrdersSync",
            $"{key} is '{raw}', which is not a positive number; Shoptet API pacing falls back to "
            + $"{DefaultRequestsPerSecond.ToString(CultureInfo.InvariantCulture)} requests/s.");
        return DefaultRequestsPerSecond;
    }

    private static bool IsParseableConnectionString(string value, out string error)
    {
        try
        {
            var builder = new NpgsqlConnectionStringBuilder(value);
            if (string.IsNullOrWhiteSpace(builder.Host))
            {
                error = "no Host";
                return false;
            }

            error = "";
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            error = ex.Message;
            return false;
        }
    }

    private static IServiceCollection TryAddTimeProvider(this IServiceCollection services)
    {
        if (services.All(d => d.ServiceType != typeof(TimeProvider)))
            services.AddSingleton(TimeProvider.System);

        return services;
    }
}
