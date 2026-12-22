namespace Anela.Heblo.Domain.Accounting.Ledger;

/// <summary>
/// Reads the general ledger pre-aggregated per day and cost centre from the locally synced
/// copy of the ledger (<c>flexi_raw.ledger_entry</c>), instead of querying the ERP live.
/// Data is as fresh as the nightly sync. Only registered when the analytics database is configured.
/// </summary>
public interface ILedgerMonthlyTotalsReader
{
    /// <summary>
    /// Returns ledger totals for entries dated within <paramref name="from"/>..<paramref name="to"/> (inclusive),
    /// one row per (entry date, cost centre). Rows with no cost centre have a null <see cref="LedgerDailyTotals.CostCenter"/>.
    /// All ledger rows are counted in <see cref="LedgerDailyTotals.RowCount"/>, not only those on class 5/6 accounts,
    /// so callers can tell "no data synced" from "no income/expense".
    /// </summary>
    Task<IReadOnlyList<LedgerDailyTotals>> GetDailyTotalsAsync(
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Watermark of the last successful ledger sync (everything changed in FlexiBee before this moment has been
    /// ingested), or null when no successful run is recorded. A completed month is only complete in the synced copy
    /// once this is at or after the start of the next month.
    /// </summary>
    Task<DateTimeOffset?> GetSyncedUpToAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Result of the latest reconciliation of each accounting month in <paramref name="from"/>..<paramref name="to"/>
    /// (inclusive) against FlexiBee. Months that were never checked are not returned. Throws when the check table
    /// cannot be read; callers decide how to degrade.
    /// </summary>
    Task<IReadOnlyList<LedgerMonthCheckResult>> GetMonthChecksAsync(
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken = default);
}

/// <summary>Latest reconciliation result of one accounting month of the synced ledger.</summary>
public class LedgerMonthCheckResult
{
    /// <summary>The month matched FlexiBee already.</summary>
    public const string StatusOk = "OK";

    /// <summary>The month differed from FlexiBee and was repaired.</summary>
    public const string StatusRepaired = "REPAIRED";

    /// <summary>First day of the checked month.</summary>
    public DateOnly Month { get; set; }
    public string Status { get; set; } = "";
    public DateTimeOffset CheckedAt { get; set; }
}

public class LedgerDailyTotals
{
    public DateOnly Date { get; set; }
    public string? CostCenter { get; set; }
    /// <summary>Sum of amounts on rows whose debit account starts with "5".</summary>
    public decimal DebitClass5 { get; set; }
    /// <summary>Sum of amounts on rows whose credit account starts with "5".</summary>
    public decimal CreditClass5 { get; set; }
    /// <summary>Sum of amounts on rows whose debit account starts with "6".</summary>
    public decimal DebitClass6 { get; set; }
    /// <summary>Sum of amounts on rows whose credit account starts with "6".</summary>
    public decimal CreditClass6 { get; set; }
    public int RowCount { get; set; }
}
