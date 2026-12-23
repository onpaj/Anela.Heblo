using Anela.Heblo.Application.Features.MarketingInvoices.Contracts;
using Anela.Heblo.Domain.Features.BackgroundJobs;
using Anela.Heblo.Xcc.Telemetry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Anela.Heblo.Adapters.MetaAds;

public static class MetaAdsAdapterServiceCollectionExtensions
{
    public static IServiceCollection AddMetaAdsAdapter(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var section = configuration.GetSection(MetaAdsSettings.ConfigurationKey);
        var settings = section.Get<MetaAdsSettings>() ?? new MetaAdsSettings();
        if (!settings.IsConfigured())
        {
            services.AddStartupWarning(
                "MetaAds",
                "Meta Ads adapter not configured (MetaAds:AccountId / MetaAds:AccessToken missing or placeholder); " +
                "the invoice transaction source and import job are not registered.");
            return services;
        }

        services.Configure<MetaAdsSettings>(section);
        services.AddHttpClient<MetaAdsTransactionSource>();
        services.AddScoped<IMarketingTransactionSource>(sp =>
            sp.GetRequiredService<MetaAdsTransactionSource>());
        services.AddScoped<IRecurringJob, MetaAdsInvoiceImportJob>();
        return services;
    }
}
