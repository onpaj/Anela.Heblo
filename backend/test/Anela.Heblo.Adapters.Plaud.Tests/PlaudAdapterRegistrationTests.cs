using Anela.Heblo.Application.Features.MeetingTasks.Services;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Anela.Heblo.Adapters.Plaud.Tests;

public sealed class PlaudAdapterRegistrationTests
{
    private sealed class FakeDiagnostics : IPlaudDiagnosticsClient
    {
        public Func<Task<PlaudCliVersionInfo>> Version { get; set; } =
            () => Task.FromResult(new PlaudCliVersionInfo { Version = "0.3.20", Commit = "abc", Built = "now" });

        public Task<PlaudCliVersionInfo> GetCliVersionAsync(CancellationToken ct = default) => Version();
        public Task<PlaudDiagnosticCommandResult> RunRecentAsync(int days, TimeSpan t, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<PlaudDiagnosticCommandResult> RunFilesAsync(int page, int size, TimeSpan t, CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Fact]
    public void AddPlaudAdapter_ResolvesSameSingletonForBothInterfaces()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddPlaudAdapter(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();

        var client = provider.GetRequiredService<IPlaudClient>();
        var diagnostics = provider.GetRequiredService<IPlaudDiagnosticsClient>();

        diagnostics.Should().BeSameAs(client);
    }

    [Fact]
    public void AddPlaudAdapter_RegistersVersionLoggerAfterBootstrapper()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddPlaudAdapter(new ConfigurationBuilder().Build());

        var hosted = services.Where(d => d.ServiceType == typeof(IHostedService))
            .Select(d => d.ImplementationType).ToList();

        hosted.IndexOf(typeof(PlaudCliVersionLogger)).Should().BeGreaterThan(hosted.IndexOf(typeof(PlaudTokenBootstrapper)));
        hosted.Should().Contain(typeof(PlaudTokenBootstrapper));
    }

    [Fact]
    public async Task VersionLogger_NeverThrows_WhenVersionReadFails()
    {
        var client = new FakeDiagnostics { Version = () => throw new InvalidOperationException("boom") };
        var logger = new PlaudCliVersionLogger(client, NullLogger<PlaudCliVersionLogger>.Instance);

        var act = () => logger.StartAsync(CancellationToken.None);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task VersionLogger_LogsWarningWithVersion()
    {
        var entries = new List<(LogLevel, string)>();
        var logger = new PlaudCliVersionLogger(new FakeDiagnostics(), new ListLogger(entries));

        await logger.StartAsync(CancellationToken.None);

        entries.Should().ContainSingle(e => e.Item1 == LogLevel.Warning
            && e.Item2 == "Plaud CLI version 0.3.20 (commit abc, built now)");
    }

    private sealed class ListLogger : ILogger<PlaudCliVersionLogger>
    {
        private readonly List<(LogLevel, string)> _entries;
        public ListLogger(List<(LogLevel, string)> entries) => _entries = entries;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel l, EventId e, TState s, Exception? ex, Func<TState, Exception?, string> f) =>
            _entries.Add((l, f(s, ex)));
    }
}
