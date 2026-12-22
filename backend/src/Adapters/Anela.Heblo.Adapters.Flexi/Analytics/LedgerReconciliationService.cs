using System.Diagnostics;
using Anela.Heblo.Persistence.Analytics;
using Anela.Heblo.Persistence.Analytics.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Rem.FlexiBeeSDK.Client.Clients.Accounting.Ledger;

namespace Anela.Heblo.Adapters.Flexi.Analytics;

public interface ILedgerReconciliationService
{
    /// <summary>
    /// Makes <c>flexi_raw.ledger_entry</c> for one accounting month equal to FlexiBee and records the
    /// result in <c>flexi_raw.ledger_month_check</c>. Never throws for a FlexiBee or guard problem: that is
    /// the recorded status. Throws only for a caller cancellation. Returns <c>null</c> when another writer of
    /// <c>ledger_entry</c> holds the lock and nothing was done.
    /// </summary>
    Task<LedgerMonthCheck?> ReconcileMonthAsync(DateOnly month, CancellationToken ct = default);

    /// <summary>
    /// Reconciles every month from the month of <paramref name="from"/> to the month of
    /// <paramref name="to"/> (inclusive), oldest first. Returns <c>null</c> when another writer of
    /// <c>ledger_entry</c> (nightly sync, backfill, another reconcile) holds the lock and nothing was done.
    /// </summary>
    Task<IReadOnlyList<LedgerMonthCheck>?> ReconcileRangeAsync(DateOnly from, DateOnly to, CancellationToken ct = default);

    /// <summary>When each month was last checked (<c>flexi_raw.ledger_month_check.CheckedAt</c>), whatever the result.</summary>
    Task<IReadOnlyDictionary<DateOnly, DateTimeOffset>> GetLastCheckedAsync(CancellationToken ct = default);
}

/// <summary>
/// Repairs drift of <c>flexi_raw.ledger_entry</c> from FlexiBee (issue #4770). The incremental sync only
/// upserts rows whose <c>lastUpdate</c> changed, so it never removes lines FlexiBee deleted when a posted
/// document was re-posted, and it never sees lines with an empty <c>lastUpdate</c> (asset depreciation).
/// This service compares whole months by <c>idUcetniDenik</c> and fixes both directions.
/// The <c>sync_state</c> watermark is not touched.
/// </summary>
public sealed class LedgerReconciliationService : ILedgerReconciliationService
{
    private const int DeleteChunkSize = 1000;

    private readonly ILedgerFlexiIdReader _idReader;
    private readonly ILedgerClient _ledgerClient;
    private readonly LedgerSyncService _ledgerSync;
    private readonly AnalyticsDbContext _dbContext;
    private readonly FlexiAnalyticsSyncOptions _syncOptions;
    private readonly FlexiLedgerReconcileOptions _options;
    private readonly ILogger<LedgerReconciliationService> _logger;

    public LedgerReconciliationService(
        ILedgerFlexiIdReader idReader,
        ILedgerClient ledgerClient,
        LedgerSyncService ledgerSync,
        AnalyticsDbContext dbContext,
        IOptions<FlexiAnalyticsSyncOptions> syncOptions,
        IOptions<FlexiLedgerReconcileOptions> options,
        ILogger<LedgerReconciliationService> logger)
    {
        _idReader = idReader;
        _ledgerClient = ledgerClient;
        _ledgerSync = ledgerSync;
        _dbContext = dbContext;
        _syncOptions = syncOptions.Value;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<IReadOnlyList<LedgerMonthCheck>?> ReconcileRangeAsync(
        DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (from > to)
            throw new ArgumentException($"Reconcile range ends before it starts: from={from:O} to={to:O}.", nameof(from));

        await using var ledgerLock = await LedgerAdvisoryLock.TryAcquireAsync(_dbContext, ct);
        if (ledgerLock is null)
        {
            _logger.LogWarning(
                "FlexiLedger.ReconcileSkipped from={From} to={To} reason=another ledger_entry writer (sync, backfill or reconcile) is running; the next run retries",
                from, to);
            return null;
        }

        var results = new List<LedgerMonthCheck>();
        var cursor = new DateOnly(from.Year, from.Month, 1);
        while (cursor <= to)
        {
            results.Add(await ReconcileMonthCoreAsync(cursor, ct));
            cursor = cursor.AddMonths(1);
        }

        return results;
    }

    public async Task<IReadOnlyDictionary<DateOnly, DateTimeOffset>> GetLastCheckedAsync(CancellationToken ct = default) =>
        await _dbContext.LedgerMonthChecks.AsNoTracking().ToDictionaryAsync(x => x.Month, x => x.CheckedAt, ct);

    public async Task<LedgerMonthCheck?> ReconcileMonthAsync(DateOnly month, CancellationToken ct = default)
    {
        var results = await ReconcileRangeAsync(month, month, ct);
        return results?.Single();
    }

    private async Task<LedgerMonthCheck> ReconcileMonthCoreAsync(DateOnly requested, CancellationToken ct)
    {
        var month = new DateOnly(requested.Year, requested.Month, 1);
        var monthEnd = month.AddMonths(1).AddDays(-1);
        var timer = Stopwatch.StartNew();

        // A previous failed page can leave entities on the shared tracker; every month starts clean.
        _dbContext.ChangeTracker.Clear();

        var result = new LedgerMonthCheck { Month = month };
        Exception? failure = null;
        try
        {
            await ReconcileAsync(result, month, monthEnd, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // A stop is not a month failure: nothing is recorded, the next run re-checks the month.
            _logger.LogWarning("FlexiLedger.ReconcileMonth month={Month} cancelled by caller", month);
            throw;
        }
        catch (Exception ex)
        {
            failure = ex;
            _dbContext.ChangeTracker.Clear();
            result.Status = LedgerMonthCheck.StatusFailed;
            result.ErrorMessage = Truncate($"{ex.GetType().Name}: {ex.Message}");
            result.RowsDeleted = 0;
            result.RowsInserted = 0;
            result.LocalRowsAfter = await TryCountLocalAsync(month, monthEnd, result.LocalRowsBefore);
        }

        result.CheckedAt = DateTimeOffset.UtcNow;
        await SaveCheckAsync(result);

        const string line =
            "FlexiLedger.ReconcileMonth month={Month} status={Status} flexiRows={FlexiRows} deleted={Deleted} inserted={Inserted} elapsedMs={ElapsedMs}";
        var args = new object?[] { month, result.Status, result.FlexiRows, result.RowsDeleted, result.RowsInserted, timer.ElapsedMilliseconds };

        switch (result.Status)
        {
            case LedgerMonthCheck.StatusFailed or LedgerMonthCheck.StatusFailedGuard:
                _logger.LogError(failure, line + " reason={Reason}", [.. args, result.ErrorMessage]);
                break;
            case LedgerMonthCheck.StatusRepaired:
                _logger.LogWarning(line, args);
                break;
            default:
                _logger.LogInformation(line, args);
                break;
        }

        return result;
    }

    private async Task ReconcileAsync(LedgerMonthCheck result, DateOnly month, DateOnly monthEnd, CancellationToken ct)
    {
        // 1. Our side (cheap; also sizes the sanity cap for FlexiBee's answer).
        var localIds = (await _dbContext.LedgerEntries.AsNoTracking()
                .Where(x => x.EntryDate >= month && x.EntryDate <= monthEnd)
                .Select(x => x.FlexiId)
                .ToListAsync(ct))
            .ToHashSet();
        result.LocalRowsBefore = localIds.Count;
        result.LocalRowsAfter = localIds.Count;

        // 2. FlexiBee's side. Throws on any read problem -> FAILED, nothing touched. An implausible month size
        //    is stopped after the first page -> FAILED_GUARD, before the rest is read.
        LedgerFlexiIdList flexi;
        try
        {
            flexi = await _idReader.ListIdsAsync(month, monthEnd, MaxRowsFor(localIds.Count), ct);
        }
        catch (LedgerMonthTooLargeException ex)
        {
            result.FlexiRows = ex.RowCount;
            result.Status = LedgerMonthCheck.StatusFailedGuard;
            result.ErrorMessage = Truncate($"{ex.Message} Local rows: {localIds.Count}.");
            return;
        }

        result.FlexiRows = flexi.RowCount;
        var flexiIds = flexi.Ids.ToHashSet();

        // 3. Decide. All guards live in LedgerMonthDiff.
        var plan = LedgerMonthDiff.Plan(flexiIds, flexi.RowCount, flexi.Ids.Count, localIds, _options.MaxDeleteShare);
        switch (plan.Outcome)
        {
            case LedgerMonthPlanOutcome.InSync:
                result.Status = LedgerMonthCheck.StatusOk;
                return;
            case LedgerMonthPlanOutcome.Failed:
                result.Status = LedgerMonthCheck.StatusFailed;
                result.ErrorMessage = Truncate(plan.Reason);
                return;
            case LedgerMonthPlanOutcome.FailedGuard:
                result.Status = LedgerMonthCheck.StatusFailedGuard;
                result.ErrorMessage = Truncate(plan.Reason);
                return;
        }

        // 4. Re-read the month exactly like BackfillAsync does for one window (outside the transaction, so
        //    FlexiBee latency never holds a database transaction open). Only rows FlexiBee listed are kept.
        var fetched = await ReadMonthAsync(month, monthEnd, flexiIds, ct);

        var missing = plan.ToInsert.Where(id => !fetched.ContainsKey(id)).ToList();
        if (missing.Count > 0)
        {
            result.Status = LedgerMonthCheck.StatusFailed;
            result.ErrorMessage = Truncate(
                $"Re-read of the month did not return {missing.Count} of {plan.ToInsert.Count} missing rows (e.g. {missing[0]}); nothing was changed.");
            return;
        }

        // 5. Apply: upsert + delete + post-condition in one transaction.
        var strategy = _dbContext.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            _dbContext.ChangeTracker.Clear();
            await using var tx = await _dbContext.Database.BeginTransactionAsync(ct);

            foreach (var chunk in fetched.Values.Chunk(_syncOptions.BatchSize))
                await _ledgerSync.UpsertBatchAsync(chunk.ToList(), ct);

            foreach (var chunk in plan.ToDelete.Chunk(DeleteChunkSize))
            {
                var ids = chunk.ToList();
                await _dbContext.LedgerEntries
                    .Where(x => x.EntryDate >= month && x.EntryDate <= monthEnd && ids.Contains(x.FlexiId))
                    .ExecuteDeleteAsync(ct);
            }

            var afterIds = (await _dbContext.LedgerEntries.AsNoTracking()
                    .Where(x => x.EntryDate >= month && x.EntryDate <= monthEnd)
                    .Select(x => x.FlexiId)
                    .ToListAsync(ct))
                .ToHashSet();

            if (!afterIds.SetEquals(flexiIds))
            {
                await tx.RollbackAsync(CancellationToken.None);
                throw new InvalidOperationException(
                    $"After the repair the month still differs from FlexiBee ({afterIds.Count} local vs {flexiIds.Count} FlexiBee rows); rolled back.");
            }

            await tx.CommitAsync(ct);
            result.LocalRowsAfter = afterIds.Count;
        });

        result.RowsDeleted = plan.ToDelete.Count;
        result.RowsInserted = plan.ToInsert.Count;
        result.Status = LedgerMonthCheck.StatusRepaired;
        return;
    }

    /// <summary>Largest FlexiBee <c>@rowCount</c> accepted for a month: the absolute cap, tightened by the local size once it is meaningful.</summary>
    private int MaxRowsFor(int localRows)
    {
        var cap = (long)_options.MaxMonthRows;
        if (_options.MaxFlexiToLocalRatio > 0 && localRows >= _options.RatioGuardMinLocalRows)
            cap = Math.Min(cap, (long)Math.Ceiling(localRows * _options.MaxFlexiToLocalRatio));
        return (int)Math.Min(cap, int.MaxValue);
    }

    private async Task<Dictionary<long, LedgerEntry>> ReadMonthAsync(
        DateOnly month, DateOnly monthEnd, IReadOnlySet<long> flexiIds, CancellationToken ct)
    {
        var rows = new Dictionary<long, LedgerEntry>();
        var skip = 0;
        while (true)
        {
            var batch = await _ledgerClient.GetAsync(
                month.ToDateTime(TimeOnly.MinValue),
                monthEnd.ToDateTime(TimeOnly.MinValue),
                debitAccountPrefixes: null,
                creditAccountPrefix: null,
                departmentId: null,
                limit: _syncOptions.BatchSize,
                skip: skip,
                cancellationToken: ct);

            if (batch.Count == 0)
                break;

            foreach (var dto in batch)
            {
                var entry = LedgerSyncService.Map(dto);
                if (flexiIds.Contains(entry.FlexiId))
                    rows[entry.FlexiId] = entry; // duplicates across pages: last one wins, as in UpsertBatchAsync
            }

            skip += batch.Count;
            if (batch.Count < _syncOptions.BatchSize)
                break;

            if (_options.ThrottleMilliseconds > 0)
                await Task.Delay(_options.ThrottleMilliseconds, ct);
        }

        return rows;
    }

    private async Task SaveCheckAsync(LedgerMonthCheck result)
    {
        // CancellationToken.None: recording why a month failed must not depend on the run being alive.
        _dbContext.ChangeTracker.Clear();
        var existing = await _dbContext.LedgerMonthChecks.FirstOrDefaultAsync(x => x.Month == result.Month);
        if (existing is null)
        {
            _dbContext.LedgerMonthChecks.Add(result);
        }
        else
        {
            existing.CheckedAt = result.CheckedAt;
            existing.Status = result.Status;
            existing.FlexiRows = result.FlexiRows;
            existing.LocalRowsBefore = result.LocalRowsBefore;
            existing.LocalRowsAfter = result.LocalRowsAfter;
            existing.RowsDeleted = result.RowsDeleted;
            existing.RowsInserted = result.RowsInserted;
            existing.ErrorMessage = result.ErrorMessage;
        }

        await _dbContext.SaveChangesAsync(CancellationToken.None);
        _dbContext.ChangeTracker.Clear();
    }

    private async Task<int> TryCountLocalAsync(DateOnly month, DateOnly monthEnd, int fallback)
    {
        try
        {
            return await _dbContext.LedgerEntries.CountAsync(x => x.EntryDate >= month && x.EntryDate <= monthEnd);
        }
        catch
        {
            return fallback;
        }
    }

    private static string? Truncate(string? message) =>
        message is { Length: > LedgerMonthCheck.ErrorMessageMaxLength } ? message[..LedgerMonthCheck.ErrorMessageMaxLength] : message;
}
