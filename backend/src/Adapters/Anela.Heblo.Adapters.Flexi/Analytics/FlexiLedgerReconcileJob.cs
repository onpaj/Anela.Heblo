using Anela.Heblo.Domain.Features.BackgroundJobs;
using Anela.Heblo.Persistence.Analytics.Entities;
using Hangfire;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Anela.Heblo.Adapters.Flexi.Analytics;

/// <summary>
/// Nightly month reconciliation of <c>flexi_raw.ledger_entry</c> against FlexiBee (issue #4770): the
/// current month plus <see cref="FlexiLedgerReconcileOptions.MonthsBack"/> previous months, and on
/// <see cref="FlexiLedgerReconcileOptions.FullPassDay"/> every month from <c>InitialBackfillFrom</c>.
/// </summary>
/// <remarks>
/// Attempts = 0, like <see cref="FlexiAnalyticsSyncJob"/>: the job talks to a live ERP on a schedule
/// nobody chose, so a failed run is not retried; the next scheduled run retries every month.
/// Mutual exclusion with the nightly sync and the backfill tool is the PostgreSQL advisory lock inside
/// <see cref="LedgerReconciliationService"/> / <see cref="LedgerSyncService"/>.
/// </remarks>
[AutomaticRetry(Attempts = 0)]
public sealed class FlexiLedgerReconcileJob : IRecurringJob
{
    private readonly ILedgerReconciliationService _reconciliation;
    private readonly IFlexiAnalyticsSyncService _syncService;
    private readonly FlexiLedgerReconcileOptions _options;
    private readonly FlexiAnalyticsSyncOptions _syncOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<FlexiLedgerReconcileJob> _logger;

    public RecurringJobMetadata Metadata { get; }

    public FlexiLedgerReconcileJob(
        ILedgerReconciliationService reconciliation,
        IFlexiAnalyticsSyncService syncService,
        IOptions<FlexiLedgerReconcileOptions> options,
        IOptions<FlexiAnalyticsSyncOptions> syncOptions,
        TimeProvider timeProvider,
        ILogger<FlexiLedgerReconcileJob> logger)
    {
        _reconciliation = reconciliation ?? throw new ArgumentNullException(nameof(reconciliation));
        _syncService = syncService ?? throw new ArgumentNullException(nameof(syncService));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _syncOptions = syncOptions?.Value ?? throw new ArgumentNullException(nameof(syncOptions));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        Metadata = new RecurringJobMetadata
        {
            JobName = "flexi-ledger-reconcile",
            Category = RecurringJobCategory.Integrations,
            DisplayName = "Flexi Ledger Reconcile",
            Description = "Compares accounting months of flexi_raw.ledger_entry with FlexiBee and repairs drift (deleted and never-synced rows). Nightly: current + previous months; weekly: all months.",
            CronExpression = _options.CronExpression,
            DefaultIsEnabled = _options.Enabled,
            TimeZoneId = _options.TimeZone,
        };
    }

    public async Task ExecuteAsync(CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            _logger.LogInformation("Job {JobName} is disabled via configuration. Skipping execution.", Metadata.JobName);
            return;
        }

        var today = TodayInConfiguredZone();
        var months = MonthsToCheck(today, _options, DateOnly.Parse(_syncOptions.InitialBackfillFrom));

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(_options.RequestTimeoutSeconds));

        var results = new List<LedgerMonthCheck>();
        try
        {
            _logger.LogInformation(
                "Job {JobName} started. months={Months} from={From} to={To}",
                Metadata.JobName, months.Count, months[0], months[^1]);

            foreach (var month in months)
            {
                var result = await _reconciliation.ReconcileMonthAsync(month, timeoutCts.Token);
                if (result is null)
                {
                    _logger.LogWarning(
                        "Job {JobName} stopped: another ledger_entry writer holds the lock. Checked {Checked} of {Total} months; the next run retries.",
                        Metadata.JobName, results.Count, months.Count);
                    break;
                }

                results.Add(result);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Host shutdown / redeploy, not a defect. Months done so far are already recorded.
            _logger.LogInformation("Job {JobName} was cancelled by the host (shutdown or redeploy).", Metadata.JobName);
            await RefreshIfChangedAsync(results);
            return;
        }
        catch (Exception ex)
        {
            // Includes our own RequestTimeoutSeconds expiring: not finishing in time is a real problem.
            _logger.LogError(ex, "Job {JobName} failed with an unhandled exception.", Metadata.JobName);
            await RefreshIfChangedAsync(results);
            throw;
        }

        await RefreshIfChangedAsync(results);

        var failed = results.Where(r => r.Status is LedgerMonthCheck.StatusFailed or LedgerMonthCheck.StatusFailedGuard).ToList();
        var repaired = results.Count(r => r.Status == LedgerMonthCheck.StatusRepaired);

        if (failed.Count > 0)
        {
            _logger.LogError(
                "Job {JobName} completed with failures. checked={Checked} repaired={Repaired} failed={Failed} failedMonths={FailedMonths}",
                Metadata.JobName, results.Count, repaired, failed.Count,
                string.Join(",", failed.Select(f => $"{f.Month:yyyy-MM}:{f.Status}")));

            // Rethrow so Hangfire records the run as Failed (see FlexiAnalyticsSyncJob for why).
            throw new InvalidOperationException(
                $"{Metadata.JobName} left {failed.Count} month(s) unreconciled "
                + $"({string.Join(", ", failed.Select(f => $"{f.Month:yyyy-MM} {f.Status}"))}). "
                + "See flexi_raw.ledger_month_check for the per-month status and error.");
        }

        _logger.LogInformation(
            "Job {JobName} completed successfully. checked={Checked} repaired={Repaired}",
            Metadata.JobName, results.Count, repaired);
    }

    private async Task RefreshIfChangedAsync(List<LedgerMonthCheck> results)
    {
        if (results.All(r => r.Status != LedgerMonthCheck.StatusRepaired))
            return;

        // None token: the views must follow rows that are already committed, even after a timeout.
        await _syncService.RefreshReadModelsAsync(CancellationToken.None);
    }

    private DateOnly TodayInConfiguredZone()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(_options.TimeZone);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_timeProvider.GetUtcNow(), zone).DateTime);
    }

    /// <summary>
    /// First day of every month to reconcile, oldest first: all months from <paramref name="initialFrom"/> on
    /// the full-pass weekday, otherwise the current month and <see cref="FlexiLedgerReconcileOptions.MonthsBack"/> before it.
    /// </summary>
    internal static IReadOnlyList<DateOnly> MonthsToCheck(DateOnly today, FlexiLedgerReconcileOptions options, DateOnly initialFrom)
    {
        var current = new DateOnly(today.Year, today.Month, 1);
        var first = today.DayOfWeek == options.FullPassDay
            ? new DateOnly(initialFrom.Year, initialFrom.Month, 1)
            : current.AddMonths(-Math.Max(0, options.MonthsBack));

        var months = new List<DateOnly>();
        for (var m = first; m <= current; m = m.AddMonths(1))
            months.Add(m);
        return months;
    }
}
