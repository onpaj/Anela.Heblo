using System.Collections.Generic;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Anela.Heblo.API.HealthChecks.Database;

/// <summary>
/// Readiness check for the PostgreSQL connection (issue #4717).
/// The probe runs with its own bounded timeout, deliberately decoupled from the request/probe
/// cancellation token: a client-side probe abort must not surface as a TaskCanceledException
/// (Npgsql write-buffer flush) in telemetry. Timeouts and transient failures are retried once;
/// a database that stays unreachable is reported as Unhealthy.
/// </summary>
public sealed class DatabaseHealthCheck : IHealthCheck
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(3);
    private const int MaxAttempts = 2; // one initial attempt + a single retry

    private readonly Func<CancellationToken, Task> _probe;
    private readonly TimeSpan _timeout;

    public DatabaseHealthCheck(NpgsqlDataSource dataSource)
        : this(ct => ProbeAsync(dataSource, ct), DefaultTimeout)
    {
    }

    internal DatabaseHealthCheck(Func<CancellationToken, Task> probe, TimeSpan timeout)
    {
        _probe = probe;
        _timeout = timeout;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return HealthCheckResult.Degraded("Database probe was cancelled by the caller before it started");
        }

        Exception? last = null;
        var timedOut = false;
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            // Own token: the caller's token is intentionally NOT linked, so an aborted
            // probe request cannot cancel the in-flight Npgsql command mid-write.
            using var cts = new CancellationTokenSource(_timeout);
            try
            {
                await _probe(cts.Token);
                return HealthCheckResult.Healthy("Database is reachable");
            }
            catch (OperationCanceledException ex) when (cts.IsCancellationRequested)
            {
                last = ex;
                timedOut = true;
            }
            catch (Exception ex) when (ex is NpgsqlException or TimeoutException or OperationCanceledException)
            {
                last = ex;
                timedOut = ex is TimeoutException or OperationCanceledException;
            }
            catch (Exception ex)
            {
                return HealthCheckResult.Unhealthy("Database probe failed", ex);
            }
        }

        var description = timedOut
            ? $"Database probe timed out after {_timeout.TotalSeconds:0.#}s ({MaxAttempts} attempts)"
            : $"Database is unreachable ({MaxAttempts} attempts)";
        return HealthCheckResult.Unhealthy(description, last, new Dictionary<string, object>
        {
            ["attempts"] = MaxAttempts,
            ["timeoutSeconds"] = _timeout.TotalSeconds,
        });
    }

    private static async Task ProbeAsync(NpgsqlDataSource dataSource, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1;";
        await command.ExecuteScalarAsync(ct);
    }
}
