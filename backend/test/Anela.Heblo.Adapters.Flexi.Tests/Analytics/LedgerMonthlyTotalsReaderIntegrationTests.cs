using Anela.Heblo.Adapters.Flexi.Analytics;
using Anela.Heblo.Persistence.Analytics;
using Anela.Heblo.Persistence.Analytics.Entities;
using DotNet.Testcontainers.Configurations;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;
using Xunit;

namespace Anela.Heblo.Adapters.Flexi.Tests.Analytics;

/// <summary>
/// Runs the SQL aggregation of <see cref="LedgerMonthlyTotalsReader"/> on a real PostgreSQL (Npgsql translation of
/// StartsWith / conditional Sum / GroupBy), which the EF in-memory provider used elsewhere cannot prove.
/// </summary>
[Trait("Category", "Integration")]
public class LedgerMonthlyTotalsReaderIntegrationTests : IAsyncLifetime
{
    static LedgerMonthlyTotalsReaderIntegrationTests()
    {
        // Podman does not support the Ryuk/ResourceReaper container; disable it to avoid NullReferenceException
        TestcontainersSettings.ResourceReaperEnabled = false;
    }

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder().WithImage("postgres:16-alpine").Build();
    private AnalyticsDbContext _dbContext = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        _dbContext = new AnalyticsDbContext(new DbContextOptionsBuilder<AnalyticsDbContext>()
            .UseNpgsql(_postgres.GetConnectionString()).Options);
        await _dbContext.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    private static LedgerEntry Entry(long id, DateOnly date, string? debit, string? credit, decimal amount, string? costCenter) =>
        new()
        {
            FlexiId = id,
            EntryDate = date,
            AccountDebit = debit,
            AccountCredit = credit,
            Amount = amount,
            CostCenter = costCenter,
            RawPayload = "{}",
            SyncedAt = DateTimeOffset.UtcNow,
        };

    [Fact]
    public async Task GetDailyTotalsAsync_AggregatesPrefix5And6PerDayAndCostCenter()
    {
        var d = new DateOnly(2026, 3, 10);
        _dbContext.LedgerEntries.AddRange(
            Entry(1, d, "501001", "321000", 1000m, "ESHOP"),
            Entry(2, d, "518000", "321000", 400m, "ESHOP"),
            Entry(3, d, "321000", "501001", 100m, "ESHOP"),   // credit 5
            Entry(4, d, "311000", "602000", 5000m, "ESHOP"),  // credit 6
            Entry(5, d, "602000", "311000", 250m, "ESHOP"),   // debit 6
            Entry(6, d, "501001", "518000", 60m, "ESHOP"),    // 5 -> 5
            Entry(7, d, "221000", "311000", 9999m, "ESHOP"),  // balance sheet only: counted, not summed
            Entry(8, d, "501002", "321000", 30m, null),       // no cost centre: separate group
            Entry(9, d.AddDays(1), "501001", "321000", 7m, "ESHOP"),
            Entry(10, new DateOnly(2026, 4, 1), "501001", "321000", 1m, "ESHOP"), // outside range
            Entry(11, new DateOnly(2026, 2, 28), "501001", "321000", 1m, "ESHOP")); // outside range
        await _dbContext.SaveChangesAsync();

        var rows = await new LedgerMonthlyTotalsReader(_dbContext)
            .GetDailyTotalsAsync(new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31));

        rows.Should().HaveCount(3);

        var eshop = rows.Single(r => r.Date == d && r.CostCenter == "ESHOP");
        eshop.DebitClass5.Should().Be(1000m + 400m + 60m);
        eshop.CreditClass5.Should().Be(100m + 60m);
        eshop.CreditClass6.Should().Be(5000m);
        eshop.DebitClass6.Should().Be(250m);
        eshop.RowCount.Should().Be(7);

        var noCenter = rows.Single(r => r.Date == d && r.CostCenter == null);
        noCenter.DebitClass5.Should().Be(30m);
        noCenter.RowCount.Should().Be(1);

        rows.Single(r => r.Date == d.AddDays(1)).DebitClass5.Should().Be(7m);
    }

    [Fact]
    public async Task GetSyncedUpToAsync_ReturnsLedgerEntryWatermark_OrNull()
    {
        var reader = new LedgerMonthlyTotalsReader(_dbContext);
        (await reader.GetSyncedUpToAsync()).Should().BeNull();

        var watermark = new DateTimeOffset(2026, 3, 31, 1, 0, 0, TimeSpan.Zero);
        _dbContext.SyncStates.Add(new SyncState { EntityName = "ledger_entry", Watermark = watermark });
        _dbContext.SyncStates.Add(new SyncState { EntityName = "contact", Watermark = watermark.AddYears(-1) });
        await _dbContext.SaveChangesAsync();

        (await reader.GetSyncedUpToAsync()).Should().Be(watermark);
    }
}
