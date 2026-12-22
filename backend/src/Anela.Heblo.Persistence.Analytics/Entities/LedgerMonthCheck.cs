namespace Anela.Heblo.Persistence.Analytics.Entities;

/// <summary>
/// Result of the last reconciliation of one accounting month of <c>flexi_raw.ledger_entry</c>
/// against FlexiBee. One row per month (<see cref="Month"/> = first day of the month).
/// </summary>
public class LedgerMonthCheck
{
    /// <summary>The month matched FlexiBee already; nothing changed.</summary>
    public const string StatusOk = "OK";

    /// <summary>The month differed from FlexiBee and was repaired (rows deleted and/or inserted).</summary>
    public const string StatusRepaired = "REPAIRED";

    /// <summary>A FlexiBee read or the repair failed; nothing was deleted or changed.</summary>
    public const string StatusFailed = "FAILED";

    /// <summary>A safety guard stopped the repair; nothing was deleted or changed. Needs a human.</summary>
    public const string StatusFailedGuard = "FAILED_GUARD";

    public const int ErrorMessageMaxLength = 2000;

    public DateOnly Month { get; set; }
    public DateTimeOffset CheckedAt { get; set; }
    public string Status { get; set; } = "";
    public int? FlexiRows { get; set; }
    public int LocalRowsBefore { get; set; }
    public int LocalRowsAfter { get; set; }
    public int RowsDeleted { get; set; }
    public int RowsInserted { get; set; }
    public string? ErrorMessage { get; set; }
}
