using Anela.Heblo.Application.Features.MarketingInvoices.Contracts;
using Anela.Heblo.Domain.Features.BackgroundJobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Anela.Heblo.Adapters.GoogleAds;

public static class GoogleAdsAdapterServiceCollectionExtensions
{
    public static IServiceCollection AddGoogleAdsAdapter(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var section = configuration.GetSection(GoogleAdsSettings.ConfigurationKey);
        var settings = section.Get<GoogleAdsSettings>() ?? new GoogleAdsSettings();
        if (!settings.IsConfigured())
        {
            Console.Error.WriteLine(
                "[GoogleAds] Google Ads invoice adapter not configured (GoogleAds:DeveloperToken / GoogleAds:CustomerId missing or placeholder); " +
                "the invoice transaction source and import job are not registered.");
            return services;
        }

        services.Configure<GoogleAdsSettings>(section);
        services.AddSingleton<IAccountBudgetFetcher, SdkAccountBudgetFetcher>();
        services.AddScoped<GoogleAdsTransactionSource>();
        services.AddScoped<IMarketingTransactionSource>(sp =>
            sp.GetRequiredService<GoogleAdsTransactionSource>());
        services.AddScoped<IRecurringJob, GoogleAdsInvoiceImportJob>();
        return services;
    }
}
