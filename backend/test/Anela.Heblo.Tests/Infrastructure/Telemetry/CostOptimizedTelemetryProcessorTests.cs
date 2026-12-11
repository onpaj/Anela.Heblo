using Anela.Heblo.API.Telemetry;
using Microsoft.ApplicationInsights.Channel;
using Microsoft.ApplicationInsights.DataContracts;
using Microsoft.ApplicationInsights.Extensibility;
using Moq;

namespace Anela.Heblo.Tests.Infrastructure.Telemetry;

/// <summary>
/// The trace rules read the process-wide ASPNETCORE_ENVIRONMENT variable, so these tests
/// mutate it. DisableParallelization keeps other collections from observing the change.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class EnvironmentVariableMutatingCollection
{
    public const string Name = "EnvironmentVariableMutating";
}

[Collection(EnvironmentVariableMutatingCollection.Name)]
public class CostOptimizedTelemetryProcessorTests : IDisposable
{
    private const string EnvironmentVariable = "ASPNETCORE_ENVIRONMENT";

    private readonly Mock<ITelemetryProcessor> _next = new();
    private readonly CostOptimizedTelemetryProcessor _processor;
    private readonly string? _originalEnvironment;

    public CostOptimizedTelemetryProcessorTests()
    {
        _originalEnvironment = Environment.GetEnvironmentVariable(EnvironmentVariable);
        _processor = new CostOptimizedTelemetryProcessor(_next.Object);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(EnvironmentVariable, _originalEnvironment);
    }

    private static RequestTelemetry Request(
        string path,
        int durationMs = 500,
        bool success = true,
        string responseCode = "200",
        string name = "GET /api/catalog")
    {
        return new RequestTelemetry
        {
            Url = new Uri($"https://heblo.example.com{path}"),
            Duration = TimeSpan.FromMilliseconds(durationMs),
            Success = success,
            ResponseCode = responseCode,
            Name = name,
        };
    }

    private static DependencyTelemetry Dependency(string type, int durationMs, bool success)
    {
        return new DependencyTelemetry
        {
            Type = type,
            Duration = TimeSpan.FromMilliseconds(durationMs),
            Success = success,
        };
    }

    private void AssertForwarded(ITelemetry item) =>
        _next.Verify(n => n.Process(item), Times.Once);

    private void AssertDropped() =>
        _next.Verify(n => n.Process(It.IsAny<ITelemetry>()), Times.Never);

    // ---- Requests ----

    [Theory]
    [InlineData("/health")]
    [InlineData("/healthz")]
    [InlineData("/ready")]
    [InlineData("/live")]
    [InlineData("/api/health/live")]
    [InlineData("/api/diagnostics")]
    [InlineData("/swagger/index.html")]
    [InlineData("/favicon.ico")]
    [InlineData("/HEALTH")]
    public void Process_HealthAndMonitoringPaths_AreDropped(string path)
    {
        _processor.Process(Request(path));

        AssertDropped();
    }

    [Fact]
    public void Process_FailedHealthCheckRequest_IsDropped()
    {
        // Documents current behaviour: the excluded-path rule runs before any success check,
        // so even a 500 from a health endpoint is discarded.
        _processor.Process(Request("/api/health", success: false, responseCode: "500"));

        AssertDropped();
    }

    [Theory]
    [InlineData("/static/js/main.js")]
    [InlineData("/static/css/main.CSS")]
    [InlineData("/static/js/main.js.map")]
    [InlineData("/logo.png")]
    [InlineData("/fonts/inter.woff2")]
    public void Process_StaticFileRequests_AreDropped(string path)
    {
        _processor.Process(Request(path));

        AssertDropped();
    }

    [Fact]
    public void Process_SuccessfulOptionsRequest_IsDropped()
    {
        _processor.Process(Request("/api/catalog", name: "OPTIONS /api/catalog"));

        AssertDropped();
    }

    [Fact]
    public void Process_FailedOptionsRequest_IsForwarded()
    {
        var request = Request("/api/catalog", success: false, responseCode: "500", name: "OPTIONS /api/catalog");

        _processor.Process(request);

        AssertForwarded(request);
    }

    [Fact]
    public void Process_FastSuccessfulRequest_IsDropped()
    {
        _processor.Process(Request("/api/catalog", durationMs: 5));

        AssertDropped();
    }

    [Fact]
    public void Process_FastFailedRequest_IsForwarded()
    {
        var request = Request("/api/catalog", durationMs: 5, success: false, responseCode: "500");

        _processor.Process(request);

        AssertForwarded(request);
    }

    [Fact]
    public void Process_SlowSuccessfulApiRequest_IsForwarded()
    {
        var request = Request("/api/catalog", durationMs: 10);

        _processor.Process(request);

        AssertForwarded(request);
    }

    [Fact]
    public void Process_PathMerelyContainingHealth_IsForwarded()
    {
        // Prefix match only — a business endpoint containing "health" elsewhere must survive.
        var request = Request("/api/products/health-cream");

        _processor.Process(request);

        AssertForwarded(request);
    }

    // ---- Dependencies ----

    [Theory]
    [InlineData("SQL", 1)]
    [InlineData("SQL", 5000)]
    [InlineData("Http", 1)]
    [InlineData("Http", 5000)]
    public void Process_FailedDependency_IsAlwaysForwarded(string type, int durationMs)
    {
        var dependency = Dependency(type, durationMs, success: false);

        _processor.Process(dependency);

        AssertForwarded(dependency);
    }

    [Fact]
    public void Process_FastSuccessfulSqlDependency_IsDropped()
    {
        _processor.Process(Dependency("SQL", 30, success: true));

        AssertDropped();
    }

    [Fact]
    public void Process_SlowSuccessfulSqlDependency_IsForwarded()
    {
        var dependency = Dependency("SQL", 60, success: true);

        _processor.Process(dependency);

        AssertForwarded(dependency);
    }

    [Fact]
    public void Process_FastSuccessfulHttpDependency_IsDropped()
    {
        _processor.Process(Dependency("Http", 80, success: true));

        AssertDropped();
    }

    [Fact]
    public void Process_SlowSuccessfulHttpDependency_IsForwarded()
    {
        var dependency = Dependency("Http", 150, success: true);

        _processor.Process(dependency);

        AssertForwarded(dependency);
    }

    [Fact]
    public void Process_FastSuccessfulDependencyOfOtherType_IsForwarded()
    {
        var dependency = Dependency("Azure blob", 5, success: true);

        _processor.Process(dependency);

        AssertForwarded(dependency);
    }

    // ---- Traces ----

    [Theory]
    [InlineData(SeverityLevel.Verbose)]
    [InlineData(SeverityLevel.Information)]
    public void Process_LowSeverityTraceInProduction_IsDropped(SeverityLevel severity)
    {
        Environment.SetEnvironmentVariable(EnvironmentVariable, "Production");

        _processor.Process(new TraceTelemetry("message", severity));

        AssertDropped();
    }

    [Theory]
    [InlineData(SeverityLevel.Warning)]
    [InlineData(SeverityLevel.Error)]
    [InlineData(SeverityLevel.Critical)]
    public void Process_HighSeverityTraceInProduction_IsForwarded(SeverityLevel severity)
    {
        Environment.SetEnvironmentVariable(EnvironmentVariable, "Production");
        var trace = new TraceTelemetry("message", severity);

        _processor.Process(trace);

        AssertForwarded(trace);
    }

    [Fact]
    public void Process_InformationTraceWithoutEnvironmentVariable_IsDroppedAsProduction()
    {
        Environment.SetEnvironmentVariable(EnvironmentVariable, null);

        _processor.Process(new TraceTelemetry("message", SeverityLevel.Information));

        AssertDropped();
    }

    [Theory]
    [InlineData("Staging", SeverityLevel.Information)]
    [InlineData("Staging", SeverityLevel.Verbose)]
    [InlineData("Development", SeverityLevel.Information)]
    [InlineData("Development", SeverityLevel.Verbose)]
    public void Process_LowSeverityTraceOutsideProduction_IsForwarded(string environment, SeverityLevel severity)
    {
        Environment.SetEnvironmentVariable(EnvironmentVariable, environment);
        var trace = new TraceTelemetry("message", severity);

        _processor.Process(trace);

        AssertForwarded(trace);
    }

    // ---- Other telemetry ----

    [Fact]
    public void Process_ExceptionTelemetry_IsForwarded()
    {
        var exception = new ExceptionTelemetry(new InvalidOperationException("boom"));

        _processor.Process(exception);

        AssertForwarded(exception);
    }
}
