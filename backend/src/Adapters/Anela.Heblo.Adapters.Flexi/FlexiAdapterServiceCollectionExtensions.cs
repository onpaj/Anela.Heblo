using Anela.Heblo.Adapters.Flexi.Accounting.Departments;
using Anela.Heblo.Adapters.Flexi.Accounting.InvoiceClassification;
using Anela.Heblo.Adapters.Flexi.Accounting.Ledger;
using Anela.Heblo.Adapters.Flexi.Accounting.MarketingPerformance;
using Anela.Heblo.Adapters.Flexi.Analytics;
using Anela.Heblo.Adapters.Flexi.Bank;
using Anela.Heblo.Adapters.Flexi.Invoices;
using Anela.Heblo.Adapters.Flexi.Lots;
using Anela.Heblo.Adapters.Flexi.Manufacture;
using Anela.Heblo.Adapters.Flexi.Manufacture.Internal;
using Anela.Heblo.Adapters.Flexi.Materials;
using Anela.Heblo.Adapters.Flexi.Price;
using Anela.Heblo.Adapters.Flexi.ProductAttributes;
using Anela.Heblo.Adapters.Flexi.Products;
using Anela.Heblo.Domain.Features.Catalog.Products;
using Anela.Heblo.Adapters.Flexi.Purchase;
using Anela.Heblo.Adapters.Flexi.Sales;
using Anela.Heblo.Adapters.Flexi.Stock;
using Anela.Heblo.Domain.Features.Purchase;
using Anela.Heblo.Domain.Accounting.Ledger;
using Anela.Heblo.Domain.Features.BackgroundJobs;
using Anela.Heblo.Domain.Features.Catalog.Attributes;
using Anela.Heblo.Domain.Features.Catalog.ConsumedMaterials;
using Anela.Heblo.Domain.Features.Catalog.Lots;
using Anela.Heblo.Domain.Features.Catalog.Price;
using Anela.Heblo.Domain.Features.Catalog.PurchaseHistory;
using Anela.Heblo.Domain.Features.Catalog.Sales;
using Anela.Heblo.Domain.Features.Catalog.Stock;
using Anela.Heblo.Domain.Features.ProductPricing;
using Anela.Heblo.Domain.Features.Bank;
using Anela.Heblo.Domain.Features.UserManagement;
using Anela.Heblo.Domain.Features.InvoiceClassification;
using Anela.Heblo.Domain.Features.Invoices;
using Anela.Heblo.Domain.Features.MarketingPerformance;
using Anela.Heblo.Domain.Features.Manufacture;
using Anela.Heblo.Application.Features.UserManagement.Services;
using Anela.Heblo.Persistence.Analytics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Rem.FlexiBeeSDK.Client.DI;

namespace Anela.Heblo.Adapters.Flexi;

public static class FlexiAdapterServiceCollectionExtensions
{
    public static IServiceCollection AddFlexiAdapter(this IServiceCollection services, IConfiguration configuration)
    {

        services.AddFlexiBee(configuration);

        // Configure AutoMapper
        services.AddAutoMapper(cfg => { }, typeof(FlexiAdapterServiceCollectionExtensions));

        // Add memory cache for FlexiProductPriceErpClient
        services.AddMemoryCache();

        services.AddHttpClient();

        // Add TimeProvider for FlexiStockClient
        services.AddSingleton(TimeProvider.System);

        services.AddScoped<IErpStockDomainService, FlexiStockTakingDomainService>();

        services.AddSingleton<ICatalogAttributesClient, FlexiProductAttributesQueryClient>();
        services.AddSingleton<ICatalogNdWriter, FlexiNdWriter>();
        services.AddSingleton<ICatalogSalesClient, FlexiCatalogSalesClient>();
        services.AddSingleton<ICatalogSetPartsClient, FlexiCatalogSetPartsClient>();
        services.AddSingleton<IConsumedMaterialsClient, FlexiConsumedMaterialsQueryClient>();
        services.AddSingleton<IErpStockClient, FlexiStockClient>();
        services.AddScoped<IProductPriceErpClient, FlexiProductPriceErpClient>();
        services.AddScoped<IErpPriceWriter, FlexiProductPriceWriter>();
        services.AddScoped<IErpPurchasePriceWriter, FlexiPurchasePriceWriter>();
        services.AddScoped<IProductVatRateProvider, FlexiProductVatRateProvider>();
        services.AddSingleton<IPurchaseHistoryClient, FlexiPurchaseHistoryQueryClient>();

        services.AddSingleton<IManufactureHistoryClient, FlexiManufactureHistoryClient>();

        services.AddSingleton<ISupplierRepository, FlexiSupplierRepository>();


        services.AddSingleton<Anela.Heblo.Domain.Features.Catalog.Lots.ILotsClient, FlexiLotsClient>();
        services.AddSingleton<ISeasonalDataParser, SeasonalDataParser>();

        services.AddSingleton<ILedgerService, LedgerService>();
        services.Configure<FlexiLedgerOptions>(configuration.GetSection(FlexiLedgerOptions.SectionName));
        services.AddSingleton<IManufactureTemplateCache, ManufactureTemplateCache>();
        services.AddScoped<IFlexiManufactureTemplateService, FlexiManufactureTemplateService>();
        services.AddScoped<IFefoConsumptionAllocator, FefoConsumptionAllocator>();
        services.AddScoped<IFlexiIngredientRequirementAggregator, FlexiIngredientRequirementAggregator>();
        services.AddScoped<IFlexiIngredientStockValidator, FlexiIngredientStockValidator>();
        services.AddScoped<IFlexiLotLoader, FlexiLotLoader>();
        services.AddScoped<IFlexiManufactureDocumentService, FlexiManufactureDocumentService>();
        services.AddScoped<IManufactureClient, FlexiManufactureClient>();
        services.AddScoped<IProductWeightClient, FlexiProductClient>();
        services.AddScoped<IDepartmentClient, FlexiDepartmentClient>();
        services.AddScoped<IDepartmentQueryService, FlexiDepartmentQueryService>();

        // Invoice Classification clients
        services.AddScoped<IReceivedInvoicesClient, FlexiReceivedInvoicesClient>();
        services.AddScoped<IInvoiceClassificationsClient, FlexiInvoiceClassificationsClient>();

        // Real ad-cost source; overrides the NoOp fallback registered by AddMarketingPerformanceModule
        // (AddApplicationServices runs before AddFlexiAdapter in Program.cs, so this registration wins).
        services.AddScoped<IMonthlyAdCostSource, FlexiMonthlyAdCostSource>();

        // Issued Invoice client (for invoice import)
        services.AddScoped<IIssuedInvoiceClient, FlexiIssuedInvoiceClient>();

        // Bank statement import services
        services.AddScoped<FlexiBankAccountClient>();
        services.AddScoped<IBankStatementImportService, FlexiBankStatementImportService>();

        // Analytics sync — registered only when the analytics database is configured
        var analyticsConnectionString = configuration["AnalyticsDatabase:ConnectionString"];
        if (!string.IsNullOrWhiteSpace(analyticsConnectionString))
        {
            services.AddAnalyticsPersistenceServices(
                analyticsConnectionString,
                configuration.GetValue<int?>("AnalyticsDatabase:MaxPoolSize") ?? 10);
            services.Configure<FlexiAnalyticsSyncOptions>(
                configuration.GetSection(FlexiAnalyticsSyncOptions.ConfigurationKey));
            services.AddScoped<ISyncWatermarkRepository, SyncWatermarkRepository>();
            // Read side of the synced ledger: FinancialOverview reads completed months from here.
            services.AddScoped<ILedgerMonthlyTotalsReader, LedgerMonthlyTotalsReader>();

            services.AddScoped<LedgerSyncService>();
            services.AddScoped<IEntitySyncService>(sp => sp.GetRequiredService<LedgerSyncService>());
            services.AddScoped<ILedgerBackfillService>(sp => sp.GetRequiredService<LedgerSyncService>());
            services.AddScoped<IEntitySyncService, DepartmentSyncService>();
            services.AddScoped<IEntitySyncService, AccountingTemplateSyncService>();
            services.AddScoped<IEntitySyncService, ContactSyncService>();

            services.AddScoped<IFlexiAnalyticsSyncService, FlexiAnalyticsSyncService>();
            services.AddScoped<IRecurringJob, FlexiAnalyticsSyncJob>();

            // Month reconciliation of ledger_entry against FlexiBee (issue #4770).
            services.Configure<FlexiLedgerReconcileOptions>(
                configuration.GetSection(FlexiLedgerReconcileOptions.ConfigurationKey));
            services.AddScoped<ILedgerFlexiIdReader, LedgerFlexiIdReader>();
            services.AddScoped<ILedgerReconciliationService, LedgerReconciliationService>();
            services.AddScoped<IRecurringJob, FlexiLedgerReconcileJob>();
        }

        return services;
    }
}