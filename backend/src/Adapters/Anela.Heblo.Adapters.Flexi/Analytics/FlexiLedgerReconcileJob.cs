using Anela.Heblo.Domain.Features.BackgroundJobs;
using Anela.Heblo.Persistence.Analytics.Entities;
using Hangfire;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Anela.Heblo.Adapters.Flexi.Analytics;

/// <summary>
/// Nightly month reconciliation of <c>flexi_raw.ledger_entry</c> against FlexiBee (issue #4770): the
/// current month plus <see cref="FlexiLedgerReconcileOptions.MonthsBack"/> previous months, and on
/// <see cref="FlexiLedgerReconcileOptions.FullPassDay"/> every month from <c>InitialBackfillFrom</c> becomes due.
/// A run is bounded by <see cref="FlexiLedgerReconcileOptions.MaxMonthsPerRun"/> and
/// <see cref="FlexiLedgerReconcileOptions.RunBudgetSeconds"/> so it does not hold the single Hangfire worker;
/// months left over are resumed by the following nightly runs.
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
        var startedAt = _timeProvider.GetTimestamp();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(_options.RequestTimeoutSeconds));

        var results = new List<LedgerMonthCheck>();
        var deferred = 0;
        try
        {
            var lastChecked = await _reconciliation.GetLastCheckedAsync(timeoutCts.Token)
                              ?? new Dictionary<DateOnly, DateTimeOffset>();
            var plan = PlanRun(
                today, PassStart(today), _options, DateOnly.Parse(_syncOptions.InitialBackfillFrom), lastChecked);
            var months = plan.Months;
            deferred = plan.Deferred;

            _logger.LogInformation(
                "Job {JobName} started. months={Months} from={From} to={To} deferredToNextRun={Deferred}",
                Metadata.JobName, months.Count, months[0], months[^1], deferred);

            foreach (var month in months)
            {
                // Single Hangfire worker: stop starting months once the budget is spent (at least one is always done).
                if (results.Count > 0
                    && _timeProvider.GetElapsedTime(startedAt) >= TimeSpan.FromSeconds(_options.RunBudgetSeconds))
                {
                    deferred += months.Count - results.Count;
                    _logger.LogInformation(
                        "Job {JobName} time budget of {Budget}s spent after {Checked} of {Total} months; the rest is picked up by the next run.",
                        Metadata.JobName, _options.RunBudgetSeconds, results.Count, months.Count);
                    break;
                }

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
            "Job {JobName} completed successfully. checked={Checked} repaired={Repaired} deferredToNextRun={Deferred}",
            Metadata.JobName, results.Count, repaired, deferred);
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

    /// <summary>Start (midnight in the configured zone) of the most recent <see cref="FlexiLedgerReconcileOptions.FullPassDay"/>, today included.</summary>
    private DateTimeOffset PassStart(DateOnly today)
    {
        var daysSince = ((int)today.DayOfWeek - (int)_options.FullPassDay + 7) % 7;
        var day = today.AddDays(-daysSince);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(_options.TimeZone);
        var local = day.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    /// <summary>The months one run reconciles, in order, and how many wait for the next run.</summary>
    internal sealed record RunPlan(IReadOnlyList<DateOnly> Months, int Deferred);

    /// <summary>
    /// Recent months (current + <see cref="FlexiLedgerReconcileOptions.MonthsBack"/>) always come first. After them come the
    /// months of the full pass that is still due: not checked since <paramref name="passStart"/> (the latest full-pass day),
    /// oldest check first. So the weekly pass starts on the full-pass day and, capped by
    /// <see cref="FlexiLedgerReconcileOptions.MaxMonthsPerRun"/>, resumes on the following runs until every month is done.
    /// </summary>
    internal static RunPlan PlanRun(
        DateOnly today, DateTimeOffset passStart, FlexiLedgerReconcileOptions options, DateOnly initialFrom,
        IReadOnlyDictionary<DateOnly, DateTimeOffset> lastChecked)
    {
        var current = new DateOnly(today.Year, today.Month, 1);
        var recentFrom = current.AddMonths(-Math.Max(0, options.MonthsBack));

        var recent = new List<DateOnly>();
        for (var m = recentFrom; m <= current; m = m.AddMonths(1))
            recent.Add(m);

        var due = new List<DateOnly>();
        for (var m = new DateOnly(initialFrom.Year, initialFrom.Month, 1); m < recentFrom; m = m.AddMonths(1))
        {
            if (!lastChecked.TryGetValue(m, out var checkedAt) || checkedAt < passStart)
                due.Add(m);
        }

        var ordered = recent
            .Concat(due.OrderBy(m => lastChecked.TryGetValue(m, out var c) ? c : DateTimeOffset.MinValue).ThenBy(m => m))
            .ToList();

        var take = options.MaxMonthsPerRun > 0 ? Math.Min(ordered.Count, Math.Max(options.MaxMonthsPerRun, 1)) : ordered.Count;
        // Priority order is kept: if the time budget cuts the run short, what is left is the least urgent.
        var months = ordered.Take(take).ToList();
        return new RunPlan(months, ordered.Count - take);
    }
}
