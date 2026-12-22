namespace Anela.Heblo.Adapters.Flexi.Analytics;

/// <summary>
/// Settings of the <c>flexi-ledger-reconcile</c> job and of <see cref="LedgerReconciliationService"/>.
/// <c>InitialBackfillFrom</c> (start of the weekly full pass) is shared with <see cref="FlexiAnalyticsSyncOptions"/>.
/// </summary>
public class FlexiLedgerReconcileOptions
{
    public const string ConfigurationKey = "FlexiLedgerReconcile";

    /// <summary>
    /// On by default on purpose: the job is the repair for the drift in issue #4770, and every delete is bounded by
    /// <see cref="MaxDeleteShare"/> and the other guards. Set to <c>false</c> to switch it off; the Recurring Jobs page
    /// switch does not stop the registered job.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>After the nightly sync (<c>0 3 * * *</c>), which has its own 120 s budget.</summary>
    public string CronExpression { get; set; } = "30 3 * * *";
    public string TimeZone { get; set; } = "Europe/Prague";

    /// <summary>Nightly run: the current month plus this many previous months.</summary>
    public int MonthsBack { get; set; } = 3;

    /// <summary>On this weekday (in <see cref="TimeZone"/>) the run covers every month from <c>InitialBackfillFrom</c>.</summary>
    public DayOfWeek FullPassDay { get; set; } = DayOfWeek.Sunday;

    /// <summary>
    /// Largest share (0..1) of a month's local rows one run may delete. Above it the month is recorded
    /// <c>FAILED_GUARD</c> and nothing is deleted. The limit is per month by design; there is no total cap
    /// across a multi-month range, because each month is checked against FlexiBee on its own.
    /// </summary>
    public double MaxDeleteShare { get; set; } = 0.10;

    /// <summary>Rows per <c>idUcetniDenik</c> listing page.</summary>
    public int IdPageSize { get; set; } = 5000;

    /// <summary>
    /// Hard stop of the whole run (the nightly sync's 120 s is not shared). Backstop only: the run normally
    /// ends earlier by <see cref="RunBudgetSeconds"/> / <see cref="MaxMonthsPerRun"/>.
    /// </summary>
    public int RequestTimeoutSeconds { get; set; } = 1200;

    /// <summary>
    /// Soft time budget of one run. Production Hangfire has a single worker (<c>WorkerCount = 1</c>), so the run
    /// must not hold it for long: once the budget is spent no further month is started and the remaining months
    /// are picked up by the next run (they stay "stale", see <see cref="FullPassDay"/>). At least one month is always done.
    /// </summary>
    public int RunBudgetSeconds { get; set; } = 600;

    /// <summary>Most months one run reconciles (0 = unlimited). Months beyond it wait for the next run.</summary>
    public int MaxMonthsPerRun { get; set; } = 12;

    /// <summary>
    /// Sanity cap on FlexiBee's <c>@rowCount</c> of one month. A larger answer is recorded <c>FAILED_GUARD</c>
    /// right after the first page, before the rest is read. A real month has tens of thousands of rows at most.
    /// </summary>
    public int MaxMonthRows { get; set; } = 200_000;

    /// <summary>
    /// When the month already has at least <see cref="RatioGuardMinLocalRows"/> local rows, FlexiBee may not report more than
    /// this multiple of the local count (0 = off). Same <c>FAILED_GUARD</c> handling as <see cref="MaxMonthRows"/>.
    /// </summary>
    public double MaxFlexiToLocalRatio { get; set; } = 5.0;

    /// <summary>Local row count from which <see cref="MaxFlexiToLocalRatio"/> applies (a near-empty month may legitimately grow a lot).</summary>
    public int RatioGuardMinLocalRows { get; set; } = 1000;

    /// <summary>Pause between FlexiBee page calls, to keep the load on the shared ERP low.</summary>
    public int ThrottleMilliseconds { get; set; } = 250;
}
