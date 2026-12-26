using Anela.Heblo.Adapters.Microsoft365.Photobank;
using Anela.Heblo.Adapters.Microsoft365.UserManagement;
using Anela.Heblo.Application.Features.Marketing.Services;
using Anela.Heblo.Application.Features.Photobank.Services;
using Anela.Heblo.Application.Features.UserManagement.Services;
using Anela.Heblo.Application.Shared;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Anela.Heblo.Adapters.Microsoft365;

public static class Microsoft365AdapterServiceCollectionExtensions
{
    public static IServiceCollection AddMicrosoft365Adapter(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var useMockAuth = configuration.GetValue<bool>(InfrastructureConfigurationKeys.USE_MOCK_AUTH, false);
        var bypassJwt = configuration.GetValue<bool>(InfrastructureConfigurationKeys.BYPASS_JWT_VALIDATION, false);

        if (useMockAuth || bypassJwt)
        {
            // Register mock GraphService for mock / dev authentication
            services.AddScoped<IGraphService, MockGraphService>();
        }
        else
        {
            services.AddScoped<IOutlookCalendarSync, OutlookCalendarSyncService>();
            services.AddHttpClient(GraphHttpClients.Default, _ => { })
                .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
                {
                    AllowAutoRedirect = true,
                });
            services.AddGraphReadClient();
            services.AddScoped<IPhotobankGraphService, PhotobankGraphService>();

            // Note: GraphServiceClient must be registered in the API layer via Microsoft.Identity.Web's AddMicrosoftGraph()
            services.AddScoped<IGraphService, GraphService>();
        }

        return services;
    }
}
