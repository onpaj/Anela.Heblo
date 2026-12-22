using Anela.Heblo.Adapters.Flexi.Analytics;
using Anela.Heblo.Application.Features.FinancialOverview;
using Anela.Heblo.Application.Features.FinancialOverview.Services;
using Anela.Heblo.Domain.Accounting.Ledger;
using Anela.Heblo.Domain.Features.FinancialOverview;
using Anela.Heblo.Persistence.Analytics;
using Anela.Heblo.Persistence.Analytics.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Anela.Heblo.Adapters.Flexi.Tests.Analytics;

/// <summary>
/// FinancialOverview reads completed months from the synced ledger (flexi_raw.ledger_entry) and only the
/// current month / sync gaps live. The same fixture rows feed an EF in-memory <c>ledger_entry</c> and a simulated
/// (Moq) live ERP, so these tests check the service arithmetic, department exclusion and fallback logic of both paths.
/// They do not prove the Npgsql SQL translation: <see cref="LedgerMonthlyTotalsReaderIntegrationTests"/> covers that on PostgreSQL.
/// </summary>
public class FinancialOverviewLedgerEntryTests
{
    private static readonly DateTime Now = DateTime.UtcNow;
    private static readonly DateTime ThisMonth = new(Now.Year, Now.Month, 1);
    private static readonly DateTime Prev1 = ThisMonth.AddMonths(-1);
    private static readonly DateTime Prev2 = ThisMonth.AddMonths(-2);
    private static readonly DateTime Prev3 = ThisMonth.AddMonths(-3);

    private sealed record Row(long Id, DateTime Date, string? Debit, string? Credit, decimal Amount, string? CostCenter);

    // Covers: debit 5 (expense), credit 5 (reversal), credit 6 (income), debit 6 (income reversal),
    // 5->5 reclassification, a non-5/6 row, rows without cost centre, and two cost centres (BUVOL is excluded).
    private static List<Row> FixtureFor(DateTime monthStart, long idBase) => new()
    {
        new(idBase + 1, monthStart.AddDays(2), "501001", "321000", 1000m, "ESHOP"),
        new(idBase + 2, monthStart.AddDays(3), "518000", "321000", 400m, "BUVOL"),
        new(idBase + 3, monthStart.AddDays(4), "321000", "501001", 100m, "ESHOP"),      // credit 5 reversal
        new(idBase + 4, monthStart.AddDays(5), "311000", "602000", 5000m, "ESHOP"),
        new(idBase + 5, monthStart.AddDays(6), "311000", "604000", 700m, "BUVOL"),
        new(idBase + 6, monthStart.AddDays(7), "602000", "311000", 250m, null),         // debit 6 reversal, no cost centre
        new(idBase + 7, monthStart.AddDays(8), "501001", "518000", 60m, "ESHOP"),       // 5->5 reclassification
        new(idBase + 8, monthStart.AddDays(9), "221000", "311000", 9999m, "ESHOP"),     // balance-sheet only, ignored
        new(idBase + 9, monthStart.AddDays(10), "501002", "321000", 30m, null),         // expense, no cost centre
    };

    private static List<Row> AllRows(params DateTime[] months) =>
        months.SelectMany((m, i) => FixtureFor(m, (i + 1) * 100)).ToList();

    private static AnalyticsDbContext CreateContext(
        IEnumerable<Row> rows, DateTimeOffset? syncedUpTo = null, bool addOkChecks = true)
    {
        var ctx = new AnalyticsDbContext(new DbContextOptionsBuilder<AnalyticsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var rowList = rows.ToList();
        ctx.LedgerEntries.AddRange(rowList.Select(r => new LedgerEntry
        {
            FlexiId = r.Id,
            EntryDate = DateOnly.FromDateTime(r.Date),
            AccountDebit = r.Debit,
            AccountCredit = r.Credit,
            Amount = r.Amount,
            CostCenter = r.CostCenter,
        }));
        if (addOkChecks)
        {
            // Every month of the fixture has a fresh OK reconciliation, so these tests exercise the zero-row/watermark rules only.
            foreach (var month in rowList.Select(r => new DateOnly(r.Date.Year, r.Date.Month, 1)).Distinct().ToList())
                AddCheck(ctx, month, LedgerMonthCheck.StatusOk, DateTimeOffset.UtcNow);
        }
        ctx.SyncStates.Add(new SyncState { EntityName = "ledger_entry", Watermark = syncedUpTo ?? DateTimeOffset.UtcNow, LastRunStatus = "OK" });
        ctx.SaveChanges();
        return ctx;
    }

    private static void AddCheck(AnalyticsDbContext ctx, DateOnly month, string status, DateTimeOffset checkedAt) =>
        ctx.LedgerMonthChecks.Add(new LedgerMonthCheck { Month = month, Status = status, CheckedAt = checkedAt });

    /// <summary>Simulates FlexiBee ucetni-denik/query on the same rows (server-side prefix filter, Department = code or "").</summary>
    private static Mock<ILedgerService> LiveLedger(IEnumerable<Row> rows)
    {
        var items = rows.Select(r => new LedgerItem
        {
            Date = r.Date,
            DebitAccountNumber = r.Debit ?? string.Empty,
            CreditAccountNumber = r.Credit ?? string.Empty,
            Department = r.CostCenter ?? string.Empty,
            Amount = r.Amount,
        }).ToList();

        var mock = new Mock<ILedgerService>();
        mock.Setup(x => x.GetLedgerItems(It.IsAny<DateTime>(), It.IsAny<DateTime>(),
                It.IsAny<IEnumerable<string>?>(), It.IsAny<IEnumerable<string>?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((DateTime from, DateTime to, IEnumerable<string>? debit, IEnumerable<string>? credit, string? _, CancellationToken __) =>
            {
                var d = debit?.ToList();
                var c = credit?.ToList();
                return (IList<LedgerItem>)items
                    .Where(i => i.Date >= from && i.Date <= to)
                    .Where(i => d == null || d.Any(p => i.DebitAccountNumber.StartsWith(p)))
                    .Where(i => c == null || c.Any(p => i.CreditAccountNumber.StartsWith(p)))
                    .ToList();
            });
        return mock;
    }

    private static Mock<IStockValueService> NoStock()
    {
        var mock = new Mock<IStockValueService>();
        mock.Setup(x => x.GetStockValueChangesAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<MonthlyStockChange>());
        return mock;
    }

    private static FinancialAnalysisService CreateService(
        ILedgerService ledger, ILedgerMonthlyTotalsReader? reader, ILogger<FinancialAnalysisService>? logger = null) =>
        new(ledger, NoStock().Object, logger ?? Mock.Of<ILogger<FinancialAnalysisService>>(),
            Options.Create(new FinancialAnalysisOptions { MonthsToCache = 24 }),
            new MemoryCache(new MemoryCacheOptions()), reader);

    private static void VerifyNoLiveLedgerCall(Mock<ILedgerService> ledger) =>
        ledger.Verify(x => x.GetLedgerItems(It.IsAny<DateTime>(), It.IsAny<DateTime>(),
            It.IsAny<IEnumerable<string>?>(), It.IsAny<IEnumerable<string>?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Never);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Overview_LedgerEntryAndLivePath_ProduceIdenticalFigures(bool excludeDepartment)
    {
        var rows = AllRows(Prev3, Prev2, Prev1);
        var excluded = excludeDepartment ? new[] { "buvol" } : null; // case-insensitive, like the live path

        await using var ctx = CreateContext(rows);
        var fromLedgerEntry = await CreateService(LiveLedger(rows).Object, new LedgerMonthlyTotalsReader(ctx))
            .GetFinancialOverviewAsync(3, false, excluded);
        var live = await CreateService(LiveLedger(rows).Object, reader: null)
            .GetFinancialOverviewAsync(3, false, excluded);

        fromLedgerEntry.Data.Should().HaveCount(3);
        fromLedgerEntry.Data.Select(d => (d.Year, d.Month, d.Income, d.Expenses))
            .Should().Equal(live.Data.Select(d => (d.Year, d.Month, d.Income, d.Expenses)));
        fromLedgerEntry.Summary.TotalIncome.Should().Be(live.Summary.TotalIncome);
        fromLedgerEntry.Summary.TotalExpenses.Should().Be(live.Summary.TotalExpenses);
    }

    [Fact]
    public async Task Overview_KnownFixture_ProducesExpectedClass5And6Totals()
    {
        // Per month, hand-computed from FixtureFor:
        //   expenses = debit5 (1000+400+60+30 = 1490 incl. 5->5 row) - credit5 (100+60 = 160) = 1330
        //   income   = credit6 (5000+700) - debit6 (250) = 5450
        var rows = AllRows(Prev1);
        await using var ctx = CreateContext(rows);

        var all = await CreateService(LiveLedger(rows).Object, new LedgerMonthlyTotalsReader(ctx))
            .GetFinancialOverviewAsync(1, false);
        all.Data.Single().Expenses.Should().Be(1330m);
        all.Data.Single().Income.Should().Be(5450m);

        // BUVOL excluded: expenses lose 400, income loses 700; rows without cost centre stay.
        var filtered = await CreateService(LiveLedger(rows).Object, new LedgerMonthlyTotalsReader(ctx))
            .GetFinancialOverviewAsync(1, false, new[] { "BUVOL" });
        filtered.Data.Single().Expenses.Should().Be(930m);
        filtered.Data.Single().Income.Should().Be(4750m);
    }

    [Fact]
    public async Task Overview_CompletedMonthsOnly_MakesNoLiveLedgerCall()
    {
        var rows = AllRows(Prev2, Prev1);
        await using var ctx = CreateContext(rows);
        var ledger = LiveLedger(rows);

        await CreateService(ledger.Object, new LedgerMonthlyTotalsReader(ctx))
            .GetFinancialOverviewAsync(2, false, new[] { "BUVOL" });

        VerifyNoLiveLedgerCall(ledger);
    }

    [Fact]
    public async Task Overview_IncludeCurrentMonth_ReadsOnlyCurrentMonthLive()
    {
        var rows = AllRows(Prev2, Prev1, ThisMonth);
        // The synced table may already hold current-month rows; they must not be used (current month is live).
        await using var ctx = CreateContext(rows);
        var ledger = LiveLedger(rows);

        var result = await CreateService(ledger.Object, new LedgerMonthlyTotalsReader(ctx))
            .GetFinancialOverviewAsync(3, false, new[] { "BUVOL" }, includeCurrentMonth: true);

        result.Data.Should().HaveCount(3);
        var today = Now.Date;
        ledger.Verify(x => x.GetLedgerItems(ThisMonth, today, It.IsAny<IEnumerable<string>?>(), It.IsAny<IEnumerable<string>?>(),
            It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        ledger.Verify(x => x.GetLedgerItems(It.Is<DateTime>(d => d < ThisMonth), It.IsAny<DateTime>(),
            It.IsAny<IEnumerable<string>?>(), It.IsAny<IEnumerable<string>?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Overview_SyncGapInOneMonth_FallsBackLiveForThatMonthAndLogsWarning()
    {
        var rows = AllRows(Prev3, Prev2, Prev1);
        var synced = rows.Where(r => r.Date.Month != Prev2.Month || r.Date.Year != Prev2.Year); // Prev2 missing from the sync
        await using var ctx = CreateContext(synced);
        var ledger = LiveLedger(rows);
        var logger = new CapturingLogger();

        var result = await CreateService(ledger.Object, new LedgerMonthlyTotalsReader(ctx), logger)
            .GetFinancialOverviewAsync(3, false, new[] { "BUVOL" });
        var reference = await CreateService(LiveLedger(rows).Object, reader: null)
            .GetFinancialOverviewAsync(3, false, new[] { "BUVOL" });

        result.Data.Select(d => (d.Year, d.Month, d.Income, d.Expenses))
            .Should().Equal(reference.Data.Select(d => (d.Year, d.Month, d.Income, d.Expenses)));

        // Only the gap month is read live, never the covered ones.
        var gapEnd = Prev2.AddMonths(1).AddDays(-1);
        ledger.Verify(x => x.GetLedgerItems(Prev2, gapEnd, It.IsAny<IEnumerable<string>?>(), It.IsAny<IEnumerable<string>?>(),
            It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        ledger.Invocations.Count.Should().Be(2);
        logger.Warnings.Should().ContainSingle(w => w.Contains(Prev2.ToString("yyyy-MM")));
    }

    [Fact]
    public async Task Overview_MonthPartlySynced_WatermarkBeforeMonthEnd_FallsBackLiveAndLogsWarning()
    {
        var rows = AllRows(Prev2, Prev1);
        // The last successful sync ran in the middle of Prev1: its rows exist but the month is incomplete.
        await using var ctx = CreateContext(rows, new DateTimeOffset(Prev1.AddDays(15), TimeSpan.Zero));
        var ledger = LiveLedger(rows);
        var logger = new CapturingLogger();

        var result = await CreateService(ledger.Object, new LedgerMonthlyTotalsReader(ctx), logger)
            .GetFinancialOverviewAsync(2, false);

        result.Data.Should().HaveCount(2);
        // Prev2 is complete in the watermark's eyes (served from the table); Prev1 is read live.
        var prev1End = Prev1.AddMonths(1).AddDays(-1);
        ledger.Verify(x => x.GetLedgerItems(Prev1, prev1End, It.IsAny<IEnumerable<string>?>(), It.IsAny<IEnumerable<string>?>(),
            It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        ledger.Invocations.Count.Should().Be(2);
        logger.Warnings.Should().ContainSingle(w => w.Contains(Prev1.ToString("yyyy-MM")));
    }

    [Fact]
    public async Task Overview_EmptySyncedTable_FallsBackToLiveForAllMonths()
    {
        var rows = AllRows(Prev2, Prev1);
        await using var ctx = CreateContext(Array.Empty<Row>());
        var ledger = LiveLedger(rows);
        var logger = new CapturingLogger();

        var result = await CreateService(ledger.Object, new LedgerMonthlyTotalsReader(ctx), logger)
            .GetFinancialOverviewAsync(2, false);

        result.Data.Should().HaveCount(2);
        result.Data.Should().OnlyContain(d => d.Income == 5450m && d.Expenses == 1330m);
        logger.Warnings.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Overview_ReaderThrows_FallsBackToLive()
    {
        var rows = AllRows(Prev1);
        var reader = new Mock<ILedgerMonthlyTotalsReader>();
        reader.Setup(x => x.GetDailyTotalsAsync(It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("db down"));

        var result = await CreateService(LiveLedger(rows).Object, reader.Object).GetFinancialOverviewAsync(1, false);

        result.Data.Single().Income.Should().Be(5450m);
    }

    private static async Task<(Mock<ILedgerService> Ledger, CapturingLogger Logger, GetFinancialOverviewResponse Result)> RunWithCheck(
        string? status, TimeSpan? age)
    {
        var rows = AllRows(Prev1);
        await using var ctx = CreateContext(rows, addOkChecks: false);
        if (status != null)
        {
            AddCheck(ctx, DateOnly.FromDateTime(Prev1), status, DateTimeOffset.UtcNow - (age ?? TimeSpan.Zero));
            ctx.SaveChanges();
        }
        var ledger = LiveLedger(rows);
        var logger = new CapturingLogger();
        var result = await CreateService(ledger.Object, new LedgerMonthlyTotalsReader(ctx), logger).GetFinancialOverviewAsync(1, false);
        return (ledger, logger, result);
    }

    [Fact]
    public void DomainTrustedStatusConstants_MatchTheEntityStatuses()
    {
        // FinancialAnalysisService compares the raw status string with the Domain constants.
        LedgerMonthCheckResult.StatusOk.Should().Be(LedgerMonthCheck.StatusOk);
        LedgerMonthCheckResult.StatusRepaired.Should().Be(LedgerMonthCheck.StatusRepaired);
    }

    [Theory]
    [InlineData(LedgerMonthCheck.StatusOk)]
    [InlineData(LedgerMonthCheck.StatusRepaired)]
    public async Task Overview_FreshOkOrRepairedCheck_ReadsFromLedgerEntry(string status)
    {
        var (ledger, logger, result) = await RunWithCheck(status, TimeSpan.FromDays(1));

        VerifyNoLiveLedgerCall(ledger);
        logger.Warnings.Should().BeEmpty();
        result.Data.Single().Income.Should().Be(5450m);
    }

    [Theory]
    [InlineData(LedgerMonthCheck.StatusFailed)]
    [InlineData(LedgerMonthCheck.StatusFailedGuard)]
    public async Task Overview_FailedCheck_ReadsLiveAndWarnsWithReason(string status)
    {
        var (ledger, logger, result) = await RunWithCheck(status, TimeSpan.FromHours(1));

        ledger.Invocations.Count.Should().Be(2);
        result.Data.Single().Expenses.Should().Be(1330m);
        logger.Warnings.Should().ContainSingle(w => w.Contains(Prev1.ToString("yyyy-MM")) && w.Contains(status));
    }

    [Fact]
    public async Task Overview_NoCheckRow_ReadsLiveAndWarns()
    {
        var (ledger, logger, _) = await RunWithCheck(null, null);

        ledger.Invocations.Count.Should().Be(2);
        logger.Warnings.Should().ContainSingle(w => w.Contains(Prev1.ToString("yyyy-MM")) && w.Contains("no reconciliation check"));
    }

    [Fact]
    public async Task Overview_CheckOlderThanMaxAge_ReadsLiveAndWarns()
    {
        var (ledger, logger, _) = await RunWithCheck(LedgerMonthCheck.StatusOk, TimeSpan.FromDays(9));

        ledger.Invocations.Count.Should().Be(2);
        logger.Warnings.Should().ContainSingle(w => w.Contains(Prev1.ToString("yyyy-MM")) && w.Contains("stale"));
    }

    [Fact]
    public async Task Overview_CheckJustInsideMaxAge_ReadsFromLedgerEntry()
    {
        var (ledger, _, _) = await RunWithCheck(LedgerMonthCheck.StatusOk, TimeSpan.FromDays(7.9));

        VerifyNoLiveLedgerCall(ledger);
    }

    [Fact]
    public async Task Overview_OnlyUntrustedMonthIsReadLive_AndWarningIsLoggedOnce()
    {
        var rows = AllRows(Prev3, Prev2, Prev1);
        await using var ctx = CreateContext(rows, addOkChecks: false);
        AddCheck(ctx, DateOnly.FromDateTime(Prev3), LedgerMonthCheck.StatusOk, DateTimeOffset.UtcNow);
        AddCheck(ctx, DateOnly.FromDateTime(Prev2), LedgerMonthCheck.StatusFailed, DateTimeOffset.UtcNow);
        // Prev1 has no check row.
        ctx.SaveChanges();
        var ledger = LiveLedger(rows);
        var logger = new CapturingLogger();

        await CreateService(ledger.Object, new LedgerMonthlyTotalsReader(ctx), logger).GetFinancialOverviewAsync(3, false);

        ledger.Verify(x => x.GetLedgerItems(It.Is<DateTime>(d => d < Prev2), It.IsAny<DateTime>(),
            It.IsAny<IEnumerable<string>?>(), It.IsAny<IEnumerable<string>?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Never);
        logger.Warnings.Should().ContainSingle(w => w.Contains(Prev2.ToString("yyyy-MM")) && w.Contains(Prev1.ToString("yyyy-MM")));
    }

    [Fact]
    public async Task Overview_ZeroRowMonthWithOkCheck_StillReadLive()
    {
        var rows = AllRows(Prev2, Prev1);
        await using var ctx = CreateContext(rows.Where(r => r.Date.Month != Prev2.Month || r.Date.Year != Prev2.Year));
        AddCheck(ctx, DateOnly.FromDateTime(Prev2), LedgerMonthCheck.StatusOk, DateTimeOffset.UtcNow);
        ctx.SaveChanges();
        var ledger = LiveLedger(rows);

        var result = await CreateService(ledger.Object, new LedgerMonthlyTotalsReader(ctx)).GetFinancialOverviewAsync(2, false);

        ledger.Invocations.Count.Should().Be(2);
        result.Data.Should().OnlyContain(d => d.Income == 5450m);
    }

    [Fact]
    public async Task Overview_CheckTableUnavailable_FallsBackToZeroRowRuleAndPageLoads()
    {
        var rows = AllRows(Prev1);
        await using var real = CreateContext(rows, addOkChecks: false);
        var inner = new LedgerMonthlyTotalsReader(real);
        var reader = new Mock<ILedgerMonthlyTotalsReader>();
        reader.Setup(x => x.GetDailyTotalsAsync(It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .Returns((DateOnly f, DateOnly t, CancellationToken c) => inner.GetDailyTotalsAsync(f, t, c));
        reader.Setup(x => x.GetSyncedUpToAsync(It.IsAny<CancellationToken>()))
            .Returns((CancellationToken c) => inner.GetSyncedUpToAsync(c));
        reader.Setup(x => x.GetMonthChecksAsync(It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("relation flexi_raw.ledger_month_check does not exist"));
        var ledger = LiveLedger(rows);
        var logger = new CapturingLogger();

        var result = await CreateService(ledger.Object, reader.Object, logger).GetFinancialOverviewAsync(1, false);

        VerifyNoLiveLedgerCall(ledger);
        result.Data.Single().Income.Should().Be(5450m);
        logger.Warnings.Should().ContainSingle(w => w.Contains("month checks"));
    }

    [Fact]
    public async Task Comparison_UntrustedMonth_ReadsLive()
    {
        var lastYear = ThisMonth.AddYears(-1);
        var jan = new DateTime(lastYear.Year, 1, 1);
        var rows = AllRows(jan);
        await using var ctx = CreateContext(rows, addOkChecks: false);
        AddCheck(ctx, DateOnly.FromDateTime(jan), LedgerMonthCheck.StatusFailed, DateTimeOffset.UtcNow);
        ctx.SaveChanges();
        var ledger = LiveLedger(rows);

        await CreateService(ledger.Object, new LedgerMonthlyTotalsReader(ctx))
            .GetFinancialComparisonAsync(1, false, null, includePartialMonth: false);

        ledger.Verify(x => x.GetLedgerItems(It.Is<DateTime>(d => d.Year == jan.Year && d.Month == 1), It.IsAny<DateTime>(),
            It.IsAny<IEnumerable<string>?>(), It.IsAny<IEnumerable<string>?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.AtLeastOnce);
    }

    [Fact]
    public async Task Comparison_CompletedMonths_ComeFromLedgerEntryAndMatchLivePath()
    {
        var lastYear = ThisMonth.AddYears(-1);
        var rows = AllRows(new DateTime(lastYear.Year, 1, 1), new DateTime(lastYear.Year, 2, 1));
        await using var ctx = CreateContext(rows);
        var ledger = LiveLedger(rows);

        var fromLedgerEntry = await CreateService(ledger.Object, new LedgerMonthlyTotalsReader(ctx))
            .GetFinancialComparisonAsync(2, false, new[] { "BUVOL" }, includePartialMonth: false);
        var live = await CreateService(LiveLedger(rows).Object, reader: null)
            .GetFinancialComparisonAsync(2, false, new[] { "BUVOL" }, includePartialMonth: false);

        var a = fromLedgerEntry.Series.Single(s => s.Year == lastYear.Year).Months;
        var b = live.Series.Single(s => s.Year == lastYear.Year).Months;
        a.Select(m => (m.Month, m.Income, m.Expenses)).Should().Equal(b.Select(m => (m.Month, m.Income, m.Expenses)));
        a.Single(m => m.Month == 1).Expenses.Should().Be(930m);

        // January and February are synced: not read live. (The other months of the year have no synced rows
        // in this fixture, so they correctly take the sync-gap fallback.)
        ledger.Verify(x => x.GetLedgerItems(It.Is<DateTime>(d => d.Year == lastYear.Year && d.Month <= 2), It.IsAny<DateTime>(),
            It.IsAny<IEnumerable<string>?>(), It.IsAny<IEnumerable<string>?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Refresh_WarmUpOfCompletedMonth_ReadsLedgerEntryNotLive()
    {
        var rows = AllRows(Prev1);
        await using var ctx = CreateContext(rows);
        var ledger = LiveLedger(rows);
        var service = CreateService(ledger.Object, new LedgerMonthlyTotalsReader(ctx));

        await service.RefreshFinancialDataAsync(Prev1, Prev1.AddMonths(1).AddDays(-1));
        var cached = await service.GetFinancialOverviewAsync(1, false);

        VerifyNoLiveLedgerCall(ledger);
        cached.Data.Single().Income.Should().Be(5450m);
        cached.Data.Single().Expenses.Should().Be(1330m);
    }

    private sealed class CapturingLogger : ILogger<FinancialAnalysisService>
    {
        public List<string> Warnings { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
                Warnings.Add(formatter(state, exception));
        }
    }
}
