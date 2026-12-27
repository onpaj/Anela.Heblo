using Anela.Heblo.Application.Features.FinancialOverview;
using Anela.Heblo.Application.Features.FinancialOverview.Services;
using Anela.Heblo.Domain.Accounting.Ledger;
using Anela.Heblo.Domain.Features.FinancialOverview;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Polly.Timeout;

namespace Anela.Heblo.Tests.Application.FinancialOverview;

public class FinancialAnalysisServiceLedgerWarmupTests
{
    private const int Months = 3;

    private readonly Mock<ILedgerService> _ledger = new();
    private readonly Mock<IStockValueService> _stock = new();
    private readonly Mock<ILedgerMonthlyTotalsReader> _reader = new();
    private readonly CapturingLogger _logger = new();
    private readonly IMemoryCache _cache = new MemoryCache(new MemoryCacheOptions());
    private readonly List<DateTime> _liveFroms = new();

    public FinancialAnalysisServiceLedgerWarmupTests()
    {
        _ledger
            .Setup(x => x.GetLedgerItems(
                It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<IEnumerable<string>?>(),
                It.IsAny<IEnumerable<string>?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback((DateTime from, DateTime _, IEnumerable<string>? _, IEnumerable<string>? _, string? _, CancellationToken _) => _liveFroms.Add(from))
            .ReturnsAsync(new List<LedgerItem>());
        _stock
            .Setup(x => x.GetStockValueChangesAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<MonthlyStockChange>());
    }

    private FinancialAnalysisService CreateService() => new(
        _ledger.Object, _stock.Object, _logger,
        Options.Create(new FinancialAnalysisOptions { MonthsToCache = Months + 1 }), _cache, _reader.Object);

    private static DateOnly FirstOfPreviousMonth(int monthsBack)
    {
        var d = DateTime.UtcNow;
        var m = new DateTime(d.Year, d.Month, 1).AddMonths(-monthsBack);
        return new DateOnly(m.Year, m.Month, 1);
    }

    [Fact]
    public async Task Refresh_ReadsWholeRangeFromSyncedLedgerWithOneAggregation()
    {
        var oldest = FirstOfPreviousMonth(Months);
        var newestStart = FirstOfPreviousMonth(1);
        _reader.Setup(r => r.GetMonthChecksAsync(It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Enumerable.Range(1, Months).Select(i => new LedgerMonthCheckResult
            {
                Month = FirstOfPreviousMonth(i),
                Status = LedgerMonthCheckResult.StatusOk,
                CheckedAt = DateTimeOffset.UtcNow,
            }).ToList());
        _reader.Setup(r => r.GetSyncedUpToAsync(It.IsAny<CancellationToken>())).ReturnsAsync(DateTimeOffset.UtcNow);
        _reader.Setup(r => r.GetDailyTotalsAsync(It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Enumerable.Range(1, Months).Select(i => new LedgerDailyTotals
            {
                Date = FirstOfPreviousMonth(i),
                CreditClass6 = 100m * i,
                DebitClass5 = 10m * i,
                RowCount = 1,
            }).ToList());

        await CreateService().RefreshFinancialDataAsync(null, null);

        _reader.Verify(r => r.GetDailyTotalsAsync(
            oldest, newestStart.AddMonths(1).AddDays(-1), It.IsAny<CancellationToken>()), Times.Once);
        _reader.Verify(r => r.GetDailyTotalsAsync(It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()), Times.Once);
        _reader.Verify(r => r.GetMonthChecksAsync(It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()), Times.Once);
        _ledger.Verify(x => x.GetLedgerItems(
            It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<IEnumerable<string>?>(),
            It.IsAny<IEnumerable<string>?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);

        // Per-month results are the same as the per-month path: income = credit6 - debit6, expenses = debit5 - credit5.
        for (var i = 1; i <= Months; i++)
        {
            var m = FirstOfPreviousMonth(i);
            _cache.TryGetValue($"financial_monthly_data_{m.Year}_{m.Month}", out MonthlyFinancialData? data).Should().BeTrue();
            data!.Income.Should().Be(100m * i);
            data.Expenses.Should().Be(10m * i);
        }
    }

    [Fact]
    public async Task Refresh_WhenLedgerReadTimesOut_LogsTimeoutReasonForEachMonthNotNoSyncedRows()
    {
        _reader.Setup(r => r.GetMonthChecksAsync(It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<LedgerMonthCheckResult>());
        _reader.Setup(r => r.GetDailyTotalsAsync(It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutRejectedException("10 s"));

        await CreateService().RefreshFinancialDataAsync(null, null);

        var warning = _logger.Messages.Single(m => m.Contains("Synced ledger is missing"));
        warning.Should().Contain("synced ledger read timed out");
        warning.Should().NotContain("no synced rows or ledger sync not past the month end");
        // The reader is not queried again for each month; the months are read live in one query pair.
        _reader.Verify(r => r.GetDailyTotalsAsync(It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Refresh_WhenLedgerReadFailsOtherwise_LogsFailureReasonNotNoSyncedRows()
    {
        _reader.Setup(r => r.GetMonthChecksAsync(It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<LedgerMonthCheckResult>());
        _reader.Setup(r => r.GetDailyTotalsAsync(It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("boom"));

        await CreateService().RefreshFinancialDataAsync(null, null);

        _logger.Messages.Single(m => m.Contains("Synced ledger is missing"))
            .Should().Contain("synced ledger read failed (InvalidOperationException)");
    }

    private sealed class CapturingLogger : ILogger<FinancialAnalysisService>
    {
        public List<string> Messages { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }
}
