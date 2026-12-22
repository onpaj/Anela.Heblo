using Anela.Heblo.Adapters.GoogleAds;
using Anela.Heblo.Adapters.MetaAds;
using Anela.Heblo.Application.Features.MarketingInvoices.Contracts;
using Anela.Heblo.Domain.Features.BackgroundJobs;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Anela.Heblo.Tests.Features.MarketingInvoices;

public class AdapterRegistrationGuardTests
{
    private static IConfiguration Config(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private static bool Registers<T>(IServiceCollection services) =>
        services.Any(d => d.ServiceType == typeof(T));

    [Fact]
    public void MetaAds_registers_source_and_job_when_configured()
    {
        var services = new ServiceCollection();
        services.AddMetaAdsAdapter(Config(new()
        {
            ["MetaAds:AccountId"] = "act_123456789",
            ["MetaAds:AccessToken"] = "real-token",
        }));

        Registers<IMarketingTransactionSource>(services).Should().BeTrue();
        Registers<IRecurringJob>(services).Should().BeTrue();
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("act_XXXXXXXXX", "real-token")]
    [InlineData("act_123456789", "")]
    [InlineData("act_123456789", "-- stored in secrets.json --")]
    public void MetaAds_registers_nothing_when_unconfigured_or_placeholder(string? accountId, string? token)
    {
        var services = new ServiceCollection();
        services.AddMetaAdsAdapter(Config(new()
        {
            ["MetaAds:AccountId"] = accountId,
            ["MetaAds:AccessToken"] = token,
        }));

        Registers<IMarketingTransactionSource>(services).Should().BeFalse();
        Registers<IRecurringJob>(services).Should().BeFalse();
    }

    [Fact]
    public void GoogleAds_registers_source_and_job_when_configured()
    {
        var services = new ServiceCollection();
        services.AddGoogleAdsAdapter(Config(new()
        {
            ["GoogleAds:CustomerId"] = "123-456-7890",
            ["GoogleAds:DeveloperToken"] = "real-token",
        }));

        Registers<IMarketingTransactionSource>(services).Should().BeTrue();
        Registers<IRecurringJob>(services).Should().BeTrue();
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("XXX-XXX-XXXX", "real-token")]
    [InlineData("123-456-7890", "-- stored in secrets.json --")]
    [InlineData("123-456-7890", "")]
    public void GoogleAds_registers_nothing_when_unconfigured_or_placeholder(string? customerId, string? token)
    {
        var services = new ServiceCollection();
        services.AddGoogleAdsAdapter(Config(new()
        {
            ["GoogleAds:CustomerId"] = customerId,
            ["GoogleAds:DeveloperToken"] = token,
        }));

        Registers<IMarketingTransactionSource>(services).Should().BeFalse();
        Registers<IRecurringJob>(services).Should().BeFalse();
    }
}
