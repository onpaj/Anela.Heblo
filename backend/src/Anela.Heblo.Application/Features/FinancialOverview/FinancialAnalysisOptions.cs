namespace Anela.Heblo.Application.Features.FinancialOverview;

public class FinancialAnalysisOptions
{
    public const string ConfigKey = "FinancialAnalysisOptions";

    public int MonthsToCache { get; set; } = 24;

    /// <summary>
    /// Days subtracted from today to pick the comparison cutoff date, absorbing ERP data lag.
    /// The partial (cutoff) month is cut at this date's day-of-month across every compared year.
    /// </summary>
    public int PartialMonthLagDays { get; set; } = 5;

    /// <summary>
    /// A completed month is read from the synced ledger only while its latest reconciliation check
    /// (<c>flexi_raw.ledger_month_check</c>) is OK/REPAIRED and at most this many days old; otherwise it is read live.
    /// Default 8 tolerates one missed weekly full pass.
    /// </summary>
    public int TrustedCheckMaxAgeDays { get; set; } = 8;
}
