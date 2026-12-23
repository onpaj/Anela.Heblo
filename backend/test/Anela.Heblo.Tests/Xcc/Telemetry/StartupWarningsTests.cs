using Anela.Heblo.Adapters.GoogleAds;
using Anela.Heblo.Adapters.MetaAds;
using Anela.Heblo.Adapters.ShoptetApi.Analytics;
using Anela.Heblo.Application.Features.MarketingAds;
using Anela.Heblo.Xcc.Telemetry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Anela.Heblo.Tests.Xcc.Telemetry;

public class StartupWarningsTests
{
    [Fact]
    public void Collector_StoresWarningsInInsertionOrder()
    {
        var collector = new StartupWarningCollector();

        collector.Add("A", "first");
        collector.Add("B", "second");

        Assert.Equal(
            new[] { new StartupWarning("A", "first"), new StartupWarning("B", "second") },
            collector.GetAll());
    }

    [Fact]
    public void Collector_DeduplicatesSameSourceAndMessage()
    {
        var collector = new StartupWarningCollector();

        collector.Add("A", "same");
        collector.Add("A", "same");
        collector.Add("B", "same");

        Assert.Equal(2, collector.GetAll().Count);
    }

    [Fact]
    public void AddStartupWarning_SharesOneCollectorAcrossCalls()
    {
        var services = new ServiceCollection();
        var originalError = Console.Error;
        Console.SetError(TextWriter.Null);
        try
        {
            services.AddStartupWarning("A", "one");
            services.AddStartupWarning("B", "two");
            services.AddStartupWarning("A", "one");
        }
        finally
        {
            Console.SetError(originalError);
        }

        using var provider = services.BuildServiceProvider();
        Assert.Equal(2, provider.GetRequiredService<IStartupWarnings>().GetAll().Count);
        Assert.Single(services, d => d.ServiceType == typeof(IStartupWarnings));
    }

    [Fact]
    public void AddStartupWarning_KeepsWritingToConsoleError()
    {
        var originalError = Console.Error;
        var writer = new StringWriter();
        Console.SetError(writer);
        try
        {
            new ServiceCollection().AddStartupWarning("Src", "something not configured");
        }
        finally
        {
            Console.SetError(originalError);
        }

        Assert.Equal("[Src] something not configured" + Environment.NewLine, writer.ToString());
    }

    [Fact]
    public void LogStartupWarnings_WithoutWarnings_LogsNothing()
    {
        var sink = new CapturingLoggerProvider();
        using var provider = BuildProvider(new ServiceCollection(), sink);

        provider.LogStartupWarnings();

        Assert.Empty(sink.Entries);
    }

    [Fact]
    public void LogStartupWarnings_LogsEachWarningOnceAtWarningWithStructuredProperties()
    {
        var sink = new CapturingLoggerProvider();
        var services = new ServiceCollection();
        var originalError = Console.Error;
        Console.SetError(TextWriter.Null);
        try
        {
            services.AddStartupWarning("MetaAds", "adapter not configured");
            services.AddStartupWarning("MetaAds", "adapter not configured");
            services.AddStartupWarning("GoogleAds", "adapter not configured");
        }
        finally
        {
            Console.SetError(originalError);
        }
        using var provider = BuildProvider(services, sink);

        provider.LogStartupWarnings();

        Assert.Equal(2, sink.Entries.Count);
        Assert.All(sink.Entries, e =>
        {
            Assert.Equal(LogLevel.Warning, e.Level);
            Assert.Equal(StartupWarningsExtensions.LoggerCategory, e.Category);
        });
        Assert.Equal("MetaAds", sink.Entries[0].Properties["Source"]);
        Assert.Equal("adapter not configured", sink.Entries[0].Properties["Message"]);
        Assert.Equal("GoogleAds", sink.Entries[1].Properties["Source"]);
        Assert.Contains("not configured", sink.Entries[1].Text);
    }

    [Fact]
    public void GoogleAdsExtension_WhenPartlyConfigured_RaisesStartupWarning()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["GoogleAds:CustomerId"] = "1234567890" })
            .Build();
        var services = new ServiceCollection();
        var originalError = Console.Error;
        Console.SetError(TextWriter.Null);
        try
        {
            services.AddGoogleAdsMarketingAds(configuration);
        }
        finally
        {
            Console.SetError(originalError);
        }

        using var provider = services.BuildServiceProvider();
        var warning = Assert.Single(provider.GetRequiredService<IStartupWarnings>().GetAll());
        Assert.Equal("GoogleAds", warning.Source);
        Assert.Contains("partly configured", warning.Message);
    }

    [Fact]
    public void GoogleAdsAdapter_WhenNotConfigured_RaisesStartupWarningAndKeepsConsoleLine()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        var originalError = Console.Error;
        var writer = new StringWriter();
        Console.SetError(writer);
        try
        {
            services.AddGoogleAdsAdapter(configuration);
        }
        finally
        {
            Console.SetError(originalError);
        }

        using var provider = services.BuildServiceProvider();
        var warning = Assert.Single(provider.GetRequiredService<IStartupWarnings>().GetAll());
        Assert.Equal("GoogleAds", warning.Source);
        Assert.Contains("not configured", warning.Message);
        Assert.Equal($"[GoogleAds] {warning.Message}{Environment.NewLine}", writer.ToString());
    }

    [Fact]
    public void MetaAdsAdapter_WhenNotConfigured_RaisesStartupWarningAndKeepsConsoleLine()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        var originalError = Console.Error;
        var writer = new StringWriter();
        Console.SetError(writer);
        try
        {
            services.AddMetaAdsAdapter(configuration);
        }
        finally
        {
            Console.SetError(originalError);
        }

        using var provider = services.BuildServiceProvider();
        var warning = Assert.Single(provider.GetRequiredService<IStartupWarnings>().GetAll());
        Assert.Equal("MetaAds", warning.Source);
        Assert.Contains("not configured", warning.Message);
        Assert.Equal($"[MetaAds] {warning.Message}{Environment.NewLine}", writer.ToString());
    }

    [Theory]
    [InlineData("AdsDatabase:ConnectionString", "XXX-XXX-XXXX", "looks like a placeholder")]
    [InlineData("AdsDatabase:MaxPoolSize", "-3", "must be a positive integer")]
    public void MarketingAdsModule_WhenMisconfigured_RaisesStartupWarning(string key, string value, string expected)
    {
        var settings = new Dictionary<string, string?> { ["AdsDatabase:ConnectionString"] = "Host=localhost;Database=ads" };
        settings[key] = value;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        var warnings = Collect(s => s.AddMarketingAdsModule(configuration));

        Assert.Contains(warnings, w => w.Source == "MarketingAds" && w.Message.Contains(expected));
    }

    [Fact]
    public void ShoptetOrdersAnalytics_WhenConnectionStringInvalid_RaisesStartupWarning()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ShoptetOrdersSync:ConnectionString"] = "Host=h;Password=secret;frag;SSL Mode=x" })
            .Build();

        var warnings = Collect(s => s.AddShoptetOrdersAnalytics(configuration));

        Assert.Contains(warnings, w => w.Source == "ShoptetOrdersSync" && w.Message.Contains("not a valid Npgsql connection string"));
        // The parser error can echo fragments of the connection string; it must not reach Application Insights.
        Assert.DoesNotContain(warnings, w => w.Message.Contains("frag", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ShoptetApiThrottle_WhenRequestsPerSecondInvalid_RaisesStartupWarning()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ShoptetOrdersSync:RequestsPerSecond"] = "-1" })
            .Build();

        var warnings = Collect(s => s.TryAddShoptetApiThrottle(configuration));

        Assert.Contains(warnings, w => w.Source == "ShoptetOrdersSync" && w.Message.Contains("not a positive number"));
    }

    private static IReadOnlyList<StartupWarning> Collect(Action<IServiceCollection> register)
    {
        var services = new ServiceCollection();
        var originalError = Console.Error;
        Console.SetError(TextWriter.Null);
        try
        {
            register(services);
        }
        finally
        {
            Console.SetError(originalError);
        }

        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IStartupWarnings>().GetAll();
    }

    private static ServiceProvider BuildProvider(IServiceCollection services, CapturingLoggerProvider sink)
    {
        services.AddLogging(b => b.AddProvider(sink));
        return services.BuildServiceProvider();
    }

    private sealed record Entry(string Category, LogLevel Level, string Text, Dictionary<string, object?> Properties);

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public List<Entry> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, Entries);

        public void Dispose() { }

        private sealed class CapturingLogger(string category, List<Entry> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                var props = new Dictionary<string, object?>();
                if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
                    foreach (var p in pairs)
                        props[p.Key] = p.Value;
                entries.Add(new Entry(category, logLevel, formatter(state, exception), props));
            }
        }
    }
}
