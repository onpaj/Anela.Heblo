using Anela.Heblo.Application.Common;
using Anela.Heblo.Application.Common.TimePeriods;
using Anela.Heblo.Application.Shared.Users;
using Anela.Heblo.Application.Features.Attendance;
using Anela.Heblo.Application.Features.Attendance.Overtime;
using Anela.Heblo.Application.Features.FeatureFlags;
using Anela.Heblo.Application.Features.Configuration;
using Anela.Heblo.Application.Shared.Rag;
using Anela.Heblo.Application.Shared.CostPools;
using Anela.Heblo.Application.Features.Analytics;
using Anela.Heblo.Application.Features.GridLayouts;
using Anela.Heblo.Application.Features.MarketingInvoices;
using Anela.Heblo.Application.Features.BackgroundJobs;
using Anela.Heblo.Application.Features.BackgroundRefresh;
using Anela.Heblo.Application.Features.Bank;
using Anela.Heblo.Application.Features.Catalog;
using Anela.Heblo.Application.Features.Catalog.Inventory;
using Anela.Heblo.Application.Features.Dashboard;
using Anela.Heblo.Application.Features.Ecomail;
using Anela.Heblo.Application.Features.FileStorage;
using Anela.Heblo.Application.Features.InvoiceClassification;
using Anela.Heblo.Application.Features.Invoices;
using Anela.Heblo.Application.Features.ExpeditionList;
using Anela.Heblo.Application.Features.ExpeditionListArchive;
using Anela.Heblo.Application.Features.CatalogDocuments;
using Anela.Heblo.Application.Features.KnowledgeBase;
using Anela.Heblo.Application.Features.LabelIdentification;
using Anela.Heblo.Application.Features.Article;
using Anela.Heblo.Application.Features.Leaflet;
using Anela.Heblo.Application.Features.MeetingTasks;
using Anela.Heblo.Application.Features.MindMaps;
using Anela.Heblo.Application.Features.Purchase;
using Anela.Heblo.Application.Features.FinancialOverview;
using Anela.Heblo.Application.Features.Journal;
using Anela.Heblo.Application.Features.ProductRecommendations;
using Anela.Heblo.Application.Features.Marketing;
using Anela.Heblo.Application.Features.MarketingAds;
using Anela.Heblo.Application.Features.MarketingPerformance;
using Anela.Heblo.Application.Features.Logistics;
using Anela.Heblo.Application.Features.Manufacture;
using Anela.Heblo.Application.Features.OrgChart;
using Anela.Heblo.Application.Features.PackingMaterials;
using Anela.Heblo.Application.Features.ProcessDocs;
using Anela.Heblo.Application.Features.Reporting;
using Anela.Heblo.Application.Features.ProductPricing;
using Anela.Heblo.Application.Features.CarrierCooling;
using Anela.Heblo.Application.Features.WeatherForecast;
using Anela.Heblo.Application.Features.DataQuality;
using Anela.Heblo.Application.Features.Photobank;
using Anela.Heblo.Application.Features.Smartsupp;
using Anela.Heblo.Application.Features.ShipmentLabels;
using Anela.Heblo.Application.Features.ShoptetOrders;
using Anela.Heblo.Application.Features.Packaging;
using Anela.Heblo.Application.Features.Authorization;
using Anela.Heblo.Application.Features.UserManagement;
using Anela.Heblo.Application.Features.Pricing;
using Anela.Heblo.Xcc.Services.Dashboard;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Anela.Heblo.Application;

/// <summary>
/// Main application module registration
/// </summary>
public static class ApplicationModule
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services, IConfiguration configuration, IHostEnvironment? environment = null)
    {
        // Register shared RAG infrastructure
        services.AddSharedRagModule(configuration);

        // Register shared cost pool totals (M1 / M2 / M3 ledger spend)
        services.AddSharedCostPoolsModule();

        // Register MediatR
        services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(typeof(ApplicationModule).Assembly));

        // Register AutoMapper
        services.AddAutoMapper(cfg => { }, typeof(ApplicationModule).Assembly);

        // Register shared time period services
        services.AddScoped<ITimePeriodResolver, TimePeriodResolver>();

        // Register shared user display-name resolver (used by feedback list handlers)
        services.AddScoped<IUserDisplayNameResolver, UserDisplayNameResolver>();

        // Background refresh system, hydration, and service readiness tracking are handled by XCC module

        // Register all feature modules
        services.AddConfigurationModule();
        services.AddAnalyticsModule(configuration);
        services.AddAttendanceModule(configuration);
        services.AddOvertimeModule(configuration);
        services.AddBackgroundJobsModule();
        services.AddBackgroundRefreshModule();
        services.AddBankModule(configuration);
        services.AddCatalogModule(configuration);
        services.AddDashboardModule();
        services.AddFileStorageModule(configuration, environment ?? throw new InvalidOperationException(
            "IHostEnvironment must be supplied to AddApplicationServices so FileStorage can branch validation on Development."));
        services.AddPurchaseModule();
        services.AddFinancialOverviewModule(configuration);
        services.AddJournalModule();
        services.AddProductRecommendationsModule();
        services.AddMarketingModule(configuration);
        services.AddMarketingPerformanceModule(configuration);
        services.AddMarketingAdsModule(configuration);
        services.AddEcomailModule();
        services.AddManufactureModule(configuration);
        services.AddLogisticsModule();
        services.AddUserManagement(configuration);
        services.AddOrgChartServices(configuration);
        services.AddInvoiceClassificationModule();
        services.AddPackingMaterialsModule();
        services.AddProductPricingModule();
        services.AddInvoicesModule(configuration);
        services.AddKnowledgeBaseModule(configuration);
        services.AddProcessDocsModule();
        services.AddReportingModule();
        services.AddCatalogDocumentsModule(configuration);
        services.AddLabelIdentificationModule(configuration);
        services.AddLeafletModule(configuration);
        services.AddArticleModule(configuration);
        services.AddExpeditionListModule(configuration);
        services.AddExpeditionListArchiveModule(configuration);
        services.AddShoptetOrdersModule(configuration);
        services.AddShipmentLabelsModule(configuration);
        services.AddPackagingModule();
        services.AddGridLayoutsModule();
        services.AddMarketingInvoicesModule();
        services.AddCarrierCoolingModule();
        services.AddWeatherForecastModule();
        services.AddDataQualityModule();
        services.AddPhotobankModule(configuration);
        services.AddMeetingTasksModule(configuration);
        services.AddMindMapsModule(configuration);
        services.AddSmartsuppModule(configuration);
        services.AddInventoryModule();
        // services.AddOrdersModule();
        services.AddPricingModule();

        services.AddAuthorizationModule();
        services.AddFeatureFlagsModule(configuration);

        return services;
    }
}