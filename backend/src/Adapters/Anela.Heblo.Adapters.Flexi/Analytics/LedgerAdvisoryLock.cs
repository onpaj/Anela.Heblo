using System.Data.Common;
using Anela.Heblo.Persistence.Analytics;
using Microsoft.EntityFrameworkCore;

namespace Anela.Heblo.Adapters.Flexi.Analytics;

/// <summary>
/// Cross-process mutual exclusion for everything that writes <c>flexi_raw.ledger_entry</c>: the nightly
/// sync, the backfill tool and the month reconciliation. A PostgreSQL session-level advisory lock is held
/// on the context's own connection, so it also works between the Hangfire host and the CLI tool, and is
/// released by the server if the process dies. Non-PostgreSQL providers (the in-memory unit tests) get a
/// no-op lock (the lock is advisory only; it guards no table directly).
/// </summary>
internal static class LedgerAdvisoryLock
{
    // Arbitrary, but fixed: "LEDGER" in ASCII. Shared by every writer of ledger_entry.
    private const long LockKey = 0x4C45444745520001;

    /// <summary>Waits (cancellable) until the lock is free.</summary>
    public static async Task<IAsyncDisposable> AcquireAsync(AnalyticsDbContext db, CancellationToken ct)
    {
        if (!IsPostgres(db))
            return NoLock.Instance;

        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await ExecuteAsync(db.Database.GetDbConnection(), "SELECT pg_advisory_lock(@k)", ct);
            return new HeldLock(db);
        }
        catch
        {
            await db.Database.CloseConnectionAsync();
            throw;
        }
    }

    /// <summary>Returns null immediately when somebody else holds the lock.</summary>
    public static async Task<IAsyncDisposable?> TryAcquireAsync(AnalyticsDbContext db, CancellationToken ct)
    {
        if (!IsPostgres(db))
            return NoLock.Instance;

        await db.Database.OpenConnectionAsync(ct);
        try
        {
            var acquired = await ExecuteAsync(db.Database.GetDbConnection(), "SELECT pg_try_advisory_lock(@k)", ct);
            if (acquired is true)
                return new HeldLock(db);

            await db.Database.CloseConnectionAsync();
            return null;
        }
        catch
        {
            await db.Database.CloseConnectionAsync();
            throw;
        }
    }

    private static bool IsPostgres(AnalyticsDbContext db) =>
        db.Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true;

    private static async Task<object?> ExecuteAsync(DbConnection connection, string sql, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "k";
        parameter.Value = LockKey;
        command.Parameters.Add(parameter);
        return await command.ExecuteScalarAsync(ct);
    }

    private sealed class HeldLock(AnalyticsDbContext db) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                await ExecuteAsync(db.Database.GetDbConnection(), "SELECT pg_advisory_unlock(@k)", CancellationToken.None);
            }
            catch
            {
                // A broken connection has already dropped its session locks server-side.
            }
            finally
            {
                await db.Database.CloseConnectionAsync();
            }
        }
    }

    private sealed class NoLock : IAsyncDisposable
    {
        public static readonly NoLock Instance = new();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
