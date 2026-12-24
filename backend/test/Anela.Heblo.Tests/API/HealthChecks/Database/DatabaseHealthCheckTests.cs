using System.Threading;
using System.Threading.Tasks;
using Anela.Heblo.API.HealthChecks.Database;
using FluentAssertions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;
using Xunit;

namespace Anela.Heblo.Tests.API.HealthChecks.Database;

public class DatabaseHealthCheckTests
{
    private static readonly TimeSpan ShortTimeout = TimeSpan.FromMilliseconds(50);

    [Fact]
    public async Task Success_ReturnsHealthy_WithSingleAttempt()
    {
        var calls = 0;
        var check = new DatabaseHealthCheck(_ => { calls++; return Task.CompletedTask; }, ShortTimeout);

        var result = await check.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None);

        result.Status.Should().Be(HealthStatus.Healthy);
        calls.Should().Be(1);
    }

    [Fact]
    public async Task ProbeCancelledByCaller_ReturnsDegraded_WithoutException_AndWithoutQuery()
    {
        var calls = 0;
        var check = new DatabaseHealthCheck(_ => { calls++; return Task.CompletedTask; }, ShortTimeout);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var result = await check.CheckHealthAsync(new HealthCheckContext(), cts.Token);

        result.Status.Should().Be(HealthStatus.Degraded);
        result.Exception.Should().BeNull();
        calls.Should().Be(0);
    }

    [Fact]
    public async Task CallerCancelsDuringQuery_DoesNotCancelTheQuery()
    {
        using var callerCts = new CancellationTokenSource();
        var check = new DatabaseHealthCheck(async ct =>
        {
            callerCts.Cancel();
            await Task.Delay(10, ct); // would throw if linked to the caller token
        }, TimeSpan.FromSeconds(5));

        var result = await check.CheckHealthAsync(new HealthCheckContext(), callerCts.Token);

        result.Status.Should().Be(HealthStatus.Healthy);
    }

    [Fact]
    public async Task DbTimeout_RetriesOnce_ThenReturnsUnhealthy()
    {
        var calls = 0;
        var check = new DatabaseHealthCheck(async ct => { calls++; await Task.Delay(Timeout.Infinite, ct); }, ShortTimeout);

        var result = await check.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None);

        result.Status.Should().Be(HealthStatus.Unhealthy);
        result.Description.Should().Contain("timed out");
        calls.Should().Be(2);
    }

    [Fact]
    public async Task DbTimeout_ThenRecovers_ReturnsHealthy()
    {
        var calls = 0;
        var check = new DatabaseHealthCheck(async ct =>
        {
            if (++calls == 1) await Task.Delay(Timeout.Infinite, ct);
        }, ShortTimeout);

        var result = await check.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None);

        result.Status.Should().Be(HealthStatus.Healthy);
        calls.Should().Be(2);
    }

    [Fact]
    public async Task DbDown_RetriesOnce_ThenReturnsUnhealthy()
    {
        var calls = 0;
        var check = new DatabaseHealthCheck(_ => { calls++; throw new NpgsqlException("connection refused"); }, ShortTimeout);

        var result = await check.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None);

        result.Status.Should().Be(HealthStatus.Unhealthy);
        result.Exception.Should().BeOfType<NpgsqlException>();
        calls.Should().Be(2);
    }

    [Fact]
    public async Task NonTransientError_ReturnsUnhealthy_WithoutRetry()
    {
        var calls = 0;
        var check = new DatabaseHealthCheck(_ => { calls++; throw new InvalidOperationException("boom"); }, ShortTimeout);

        var result = await check.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None);

        result.Status.Should().Be(HealthStatus.Unhealthy);
        calls.Should().Be(1);
    }
}
