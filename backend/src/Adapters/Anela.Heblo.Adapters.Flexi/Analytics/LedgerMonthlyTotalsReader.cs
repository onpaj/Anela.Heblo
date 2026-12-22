using Anela.Heblo.Domain.Accounting.Ledger;
using Anela.Heblo.Persistence.Analytics;
using Microsoft.EntityFrameworkCore;

namespace Anela.Heblo.Adapters.Flexi.Analytics;

/// <summary>
/// Aggregates <c>flexi_raw.ledger_entry</c> per entry date and cost centre in SQL. Class 5 = expenses,
/// class 6 = income (Czech chart of accounts); the prefix test mirrors the live FinancialOverview formulas.
/// </summary>
public sealed class LedgerMonthlyTotalsReader : ILedgerMonthlyTotalsReader
{
    private const string ExpensePrefix = "5";
    private const string IncomePrefix = "6";
    // Same name LedgerSyncService records its watermark under in flexi_raw.sync_state.
    private const string LedgerEntityName = "ledger_entry";

    private readonly AnalyticsDbContext _dbContext;

    public LedgerMonthlyTotalsReader(AnalyticsDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<DateTimeOffset?> GetSyncedUpToAsync(CancellationToken cancellationToken = default)
    {
        var state = await _dbContext.SyncStates
            .AsNoTracking()
            .Where(s => s.EntityName == LedgerEntityName)
            .Select(s => new { s.Watermark })
            .SingleOrDefaultAsync(cancellationToken);
        return state?.Watermark;
    }

    public async Task<IReadOnlyList<LedgerMonthCheckResult>> GetMonthChecksAsync(
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken = default)
    {
        // One row per month (primary key), so this is already the latest check.
        return await _dbContext.LedgerMonthChecks
            .AsNoTracking()
            .Where(c => c.Month >= from && c.Month <= to)
            .Select(c => new LedgerMonthCheckResult
            {
                Month = c.Month,
                Status = c.Status,
                CheckedAt = c.CheckedAt,
            })
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<LedgerDailyTotals>> GetDailyTotalsAsync(
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.LedgerEntries
            .AsNoTracking()
            .Where(e => e.EntryDate >= from && e.EntryDate <= to)
            .GroupBy(e => new { e.EntryDate, e.CostCenter })
            .Select(g => new LedgerDailyTotals
            {
                Date = g.Key.EntryDate,
                CostCenter = g.Key.CostCenter,
                DebitClass5 = g.Sum(e => e.AccountDebit != null && e.AccountDebit.StartsWith(ExpensePrefix) ? e.Amount : 0m),
                CreditClass5 = g.Sum(e => e.AccountCredit != null && e.AccountCredit.StartsWith(ExpensePrefix) ? e.Amount : 0m),
                DebitClass6 = g.Sum(e => e.AccountDebit != null && e.AccountDebit.StartsWith(IncomePrefix) ? e.Amount : 0m),
                CreditClass6 = g.Sum(e => e.AccountCredit != null && e.AccountCredit.StartsWith(IncomePrefix) ? e.Amount : 0m),
                RowCount = g.Count(),
            })
            .ToListAsync(cancellationToken);
    }
}
