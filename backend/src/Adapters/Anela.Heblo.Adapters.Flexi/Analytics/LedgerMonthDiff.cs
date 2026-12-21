namespace Anela.Heblo.Adapters.Flexi.Analytics;

internal enum LedgerMonthPlanOutcome
{
    /// <summary>Local and FlexiBee ID sets are equal.</summary>
    InSync,

    /// <summary>Sets differ and the repair is within the safety limits.</summary>
    Repair,

    /// <summary>The FlexiBee ID list is unusable (incomplete, duplicated, inconsistent). Change nothing.</summary>
    Failed,

    /// <summary>A safety guard stopped the repair. Change nothing; needs a human.</summary>
    FailedGuard,
}

internal sealed record LedgerMonthPlan(
    LedgerMonthPlanOutcome Outcome,
    string? Reason,
    IReadOnlyList<long> ToDelete,
    IReadOnlyList<long> ToInsert)
{
    public static LedgerMonthPlan None(LedgerMonthPlanOutcome outcome, string? reason = null) =>
        new(outcome, reason, [], []);
}

/// <summary>
/// The decision part of the month reconciliation, free of I/O so every guard can be tested on its own.
///
/// FlexiBee's SDK (and our raw ID reader's callers) must never let "the read failed" look like "FlexiBee
/// has no rows" -- deleting on that confusion would wipe a month. Every rule below that returns
/// <see cref="LedgerMonthPlanOutcome.Failed"/> or <see cref="LedgerMonthPlanOutcome.FailedGuard"/> plans
/// no delete and no insert.
/// </summary>
internal static class LedgerMonthDiff
{
    /// <param name="flexiIds">Distinct <c>idUcetniDenik</c> values FlexiBee listed for the month.</param>
    /// <param name="flexiRowCount">FlexiBee's <c>@rowCount</c> for the month's filter.</param>
    /// <param name="fetchedIdCount">How many IDs the paged listing returned in total (duplicates included).</param>
    /// <param name="localIds"><c>flexi_id</c> values stored locally with <c>entry_date</c> in the month.</param>
    /// <param name="maxDeleteShare">Largest share (0..1) of the local month's rows one run may delete.</param>
    public static LedgerMonthPlan Plan(
        IReadOnlySet<long> flexiIds,
        int flexiRowCount,
        int fetchedIdCount,
        IReadOnlySet<long> localIds,
        double maxDeleteShare)
    {
        if (fetchedIdCount != flexiRowCount)
        {
            return LedgerMonthPlan.None(LedgerMonthPlanOutcome.Failed,
                $"FlexiBee ID list is incomplete: fetched {fetchedIdCount} IDs but @rowCount is {flexiRowCount}.");
        }

        if (flexiIds.Count != fetchedIdCount)
        {
            return LedgerMonthPlan.None(LedgerMonthPlanOutcome.Failed,
                $"FlexiBee ID list contains duplicates: {fetchedIdCount} IDs fetched, {flexiIds.Count} distinct.");
        }

        if (flexiRowCount == 0)
        {
            return localIds.Count == 0
                ? LedgerMonthPlan.None(LedgerMonthPlanOutcome.InSync)
                : LedgerMonthPlan.None(LedgerMonthPlanOutcome.FailedGuard,
                    $"FlexiBee reports no rows for the month but {localIds.Count} local rows exist; refusing to delete a whole month.");
        }

        var toDelete = localIds.Where(id => !flexiIds.Contains(id)).OrderBy(id => id).ToList();
        var toInsert = flexiIds.Where(id => !localIds.Contains(id)).OrderBy(id => id).ToList();

        if (toDelete.Count == 0 && toInsert.Count == 0)
            return LedgerMonthPlan.None(LedgerMonthPlanOutcome.InSync);

        if (toDelete.Count > 0 && toDelete.Count > maxDeleteShare * localIds.Count)
        {
            return LedgerMonthPlan.None(LedgerMonthPlanOutcome.FailedGuard,
                $"Would delete {toDelete.Count} of {localIds.Count} local rows, above the allowed share {maxDeleteShare:P0}.");
        }

        return new LedgerMonthPlan(LedgerMonthPlanOutcome.Repair, null, toDelete, toInsert);
    }
}
