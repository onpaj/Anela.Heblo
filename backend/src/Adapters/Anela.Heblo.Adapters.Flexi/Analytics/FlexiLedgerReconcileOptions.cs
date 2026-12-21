namespace Anela.Heblo.Adapters.Flexi.Analytics;

/// <summary>
/// Settings of the <c>flexi-ledger-reconcile</c> job and of <see cref="LedgerReconciliationService"/>.
/// <c>InitialBackfillFrom</c> (start of the weekly full pass) is shared with <see cref="FlexiAnalyticsSyncOptions"/>.
/// </summary>
public class FlexiLedgerReconcileOptions
{
    public const string ConfigurationKey = "FlexiLedgerReconcile";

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
    /// <c>FAILED_GUARD</c> and nothing is deleted.
    /// </summary>
    public double MaxDeleteShare { get; set; } = 0.10;

    /// <summary>Rows per <c>idUcetniDenik</c> listing page.</summary>
    public int IdPageSize { get; set; } = 5000;

    /// <summary>Own budget for the whole run (the nightly sync's 120 s is not shared). The weekly full pass reads ~80 months.</summary>
    public int RequestTimeoutSeconds { get; set; } = 3600;

    /// <summary>Pause between FlexiBee page calls, to keep the load on the shared ERP low.</summary>
    public int ThrottleMilliseconds { get; set; } = 250;
}
