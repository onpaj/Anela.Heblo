using Anela.Heblo.Adapters.Flexi.Analytics;
using Anela.Heblo.Persistence.Analytics;
using Anela.Heblo.Persistence.Analytics.Entities;
using DotNet.Testcontainers.Configurations;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Rem.FlexiBeeSDK.Client.Clients.Accounting.Ledger;
using Rem.FlexiBeeSDK.Model.Accounting.Ledger;
using Testcontainers.PostgreSql;
using Xunit;

namespace Anela.Heblo.Adapters.Flexi.Tests.Analytics;

/// <summary>
/// Month reconciliation against a real PostgreSQL (transaction, ExecuteDelete and the advisory lock are
/// provider-specific, so the in-memory provider cannot stand in). FlexiBee is faked at the two seams the
/// service uses: the ID reader and <see cref="ILedgerClient"/>.
/// </summary>
[Trait("Category", "Integration")]
public class LedgerReconciliationIntegrationTests : IAsyncLifetime
{
    private static readonly DateOnly Nov = new(2026, 11, 1);

    static LedgerReconciliationIntegrationTests()
    {
        TestcontainersSettings.ResourceReaperEnabled = false;
    }

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder().WithImage("postgres:16-alpine").Build();
    private AnalyticsDbContext _db = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        _db = NewContext();
        await _db.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    private AnalyticsDbContext NewContext() =>
        new(new DbContextOptionsBuilder<AnalyticsDbContext>().UseNpgsql(_postgres.GetConnectionString()).Options);

    private sealed class FakeIdReader(Func<LedgerFlexiIdList> answer) : ILedgerFlexiIdReader
    {
        public int? LastMaxRows { get; private set; }

        public Task<LedgerFlexiIdList> ListIdsAsync(DateOnly from, DateOnly to, int? maxRows = null, CancellationToken ct = default)
        {
            LastMaxRows = maxRows;
            var list = answer();
            // Like the real reader: an implausible @rowCount ends the read after the first page.
            if (maxRows is { } cap && list.RowCount > cap)
                throw new LedgerMonthTooLargeException(list.RowCount, cap);
            return Task.FromResult(list);
        }
    }

    private static LedgerFlexiIdList IdList(params long[] ids) => new(ids, ids.Length);

    private static LedgerItemFlexiDto Dto(long id, DateTime date, bool withLastUpdate = true) => new()
    {
        Id = -1,
        JournalId = id.ToString(),
        AccountingDate = date,
        LastUpdate = withLastUpdate ? new DateTimeOffset(date, TimeSpan.Zero) : null,
        AmountLocal = 10.0,
        ParSymbol = $"C{id}",
        DebitAccountList = [new AccountFlexiDto { Code = "551000" }],
        CreditAccountList = [new AccountFlexiDto { Code = "082000" }],
        Currency = [new CurrencyFlexiDto { Code = "CZK" }],
    };

    private async Task SeedLocalAsync(DateOnly date, params long[] ids)
    {
        foreach (var id in ids)
        {
            _db.LedgerEntries.Add(new LedgerEntry
            {
                FlexiId = id,
                Code = $"C{id}",
                EntryDate = date,
                Amount = 10m,
                RawPayload = "{}",
                SyncedAt = DateTimeOffset.UtcNow,
            });
        }

        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }

    private static Mock<ILedgerClient> ClientReturning(params LedgerItemFlexiDto[] rows)
    {
        var client = new Mock<ILedgerClient>();
        client.Setup(c => c.GetAsync(
                It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<IEnumerable<string>>(), It.IsAny<IEnumerable<string>>(),
                It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((DateTime _, DateTime _, IEnumerable<string> _, IEnumerable<string> _, string _, int _, int skip, CancellationToken _) =>
                (IReadOnlyList<LedgerItemFlexiDto>)rows.Skip(skip).Take(2).ToList());
        return client;
    }

    private LedgerReconciliationService Create(
        AnalyticsDbContext db, Func<LedgerFlexiIdList> reader, ILedgerClient client, double maxShare = 0.10,
        FlexiLedgerReconcileOptions? options = null)
    {
        var syncOptions = Options.Create(new FlexiAnalyticsSyncOptions { BatchSize = 2, BackfillThrottleMilliseconds = 0 });
        var sync = new LedgerSyncService(client, new SyncWatermarkRepository(db), db, syncOptions, NullLogger<LedgerSyncService>.Instance);
        return new LedgerReconciliationService(
            new FakeIdReader(reader), client, sync, db, syncOptions,
            Options.Create(options ?? new FlexiLedgerReconcileOptions { MaxDeleteShare = maxShare, ThrottleMilliseconds = 0 }),
            NullLogger<LedgerReconciliationService>.Instance);
    }

    private async Task<long[]> LocalIdsAsync(DateOnly from, DateOnly to) =>
        await _db.LedgerEntries.AsNoTracking().Where(x => x.EntryDate >= from && x.EntryDate <= to)
            .OrderBy(x => x.FlexiId).Select(x => x.FlexiId).ToArrayAsync();

    [Fact]
    public async Task Deletes_rows_FlexiBee_lacks_inserts_missing_ones_including_empty_lastUpdate_and_then_reports_OK()
    {
        // 20 real rows + 1 stale row FlexiBee deleted (99). FlexiBee also has a depreciation line (30,
        // empty lastUpdate) and the month neighbours must stay untouched.
        var real = Enumerable.Range(1, 20).Select(i => (long)i).ToArray();
        await SeedLocalAsync(new DateOnly(2026, 11, 10), real);
        await SeedLocalAsync(new DateOnly(2026, 11, 20), 99);
        await SeedLocalAsync(new DateOnly(2026, 10, 31), 500);
        await SeedLocalAsync(new DateOnly(2026, 12, 1), 600);

        var flexiRows = real.Select(i => Dto(i, new DateTime(2026, 11, 10)))
            .Append(Dto(30, new DateTime(2026, 11, 30), withLastUpdate: false))
            .Append(Dto(777, new DateTime(2026, 11, 5))) // not in the ID list -> must not be inserted
            .ToArray();
        var client = ClientReturning(flexiRows);
        var svc = Create(_db, () => IdList([.. real, 30]), client.Object);

        var first = await svc.ReconcileMonthAsync(Nov);

        first!.Status.Should().Be(LedgerMonthCheck.StatusRepaired);
        first.RowsDeleted.Should().Be(1);
        first.RowsInserted.Should().Be(1);
        first.FlexiRows.Should().Be(21);
        first.LocalRowsBefore.Should().Be(21);
        first.LocalRowsAfter.Should().Be(21);
        (await LocalIdsAsync(Nov, new DateOnly(2026, 11, 30))).Should().Equal([.. real, 30]);
        (await _db.LedgerEntries.AsNoTracking().SingleAsync(x => x.FlexiId == 30)).LastModified.Should().BeNull();
        (await LocalIdsAsync(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31))).Should().Equal(500L);
        (await LocalIdsAsync(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31))).Should().Equal(600L);

        var stored = await _db.LedgerMonthChecks.AsNoTracking().SingleAsync(x => x.Month == Nov);
        stored.Status.Should().Be(LedgerMonthCheck.StatusRepaired);
        stored.RowsDeleted.Should().Be(1);
        stored.RowsInserted.Should().Be(1);
        stored.ErrorMessage.Should().BeNull();

        // A second run finds nothing to do and overwrites the single row for the month.
        var second = await svc.ReconcileMonthAsync(Nov);
        second!.Status.Should().Be(LedgerMonthCheck.StatusOk);
        (await _db.LedgerMonthChecks.AsNoTracking().CountAsync()).Should().Be(1);
        (await _db.LedgerMonthChecks.AsNoTracking().SingleAsync()).Status.Should().Be(LedgerMonthCheck.StatusOk);
    }

    [Fact]
    public async Task When_FlexiBee_read_fails_nothing_is_deleted_and_FAILED_is_recorded()
    {
        await SeedLocalAsync(new DateOnly(2026, 11, 10), 1, 2, 3);
        var svc = Create(_db, () => throw new HttpRequestException("FlexiBee down"), ClientReturning().Object);

        var result = await svc.ReconcileMonthAsync(Nov);

        result!.Status.Should().Be(LedgerMonthCheck.StatusFailed);
        result.ErrorMessage.Should().Contain("FlexiBee down");
        (await LocalIdsAsync(Nov, new DateOnly(2026, 11, 30))).Should().Equal(1L, 2L, 3L);
        (await _db.LedgerMonthChecks.AsNoTracking().SingleAsync()).Status.Should().Be(LedgerMonthCheck.StatusFailed);
    }

    [Fact]
    public async Task When_the_ID_list_is_shorter_than_rowCount_nothing_is_deleted()
    {
        await SeedLocalAsync(new DateOnly(2026, 11, 10), 1, 2, 3, 4, 5, 6, 7, 8, 9, 10);
        var svc = Create(_db, () => new LedgerFlexiIdList([1L, 2L, 3L], 10), ClientReturning().Object);

        var result = await svc.ReconcileMonthAsync(Nov);

        result!.Status.Should().Be(LedgerMonthCheck.StatusFailed);
        result.RowsDeleted.Should().Be(0);
        (await LocalIdsAsync(Nov, new DateOnly(2026, 11, 30))).Should().HaveCount(10);
    }

    [Fact]
    public async Task When_the_delete_share_is_too_high_nothing_is_deleted_and_FAILED_GUARD_is_recorded()
    {
        await SeedLocalAsync(new DateOnly(2026, 11, 10), 1, 2, 3, 4, 5, 6, 7, 8, 9, 10);
        var svc = Create(_db, () => IdList(1, 2, 3, 4, 5), ClientReturning().Object);

        var result = await svc.ReconcileMonthAsync(Nov);

        result!.Status.Should().Be(LedgerMonthCheck.StatusFailedGuard);
        result.RowsDeleted.Should().Be(0);
        (await LocalIdsAsync(Nov, new DateOnly(2026, 11, 30))).Should().HaveCount(10);
    }

    [Fact]
    public async Task When_FlexiBee_reports_more_rows_than_the_absolute_cap_FAILED_GUARD_is_recorded_and_nothing_changes()
    {
        await SeedLocalAsync(new DateOnly(2026, 11, 10), 1, 2, 3);
        var options = new FlexiLedgerReconcileOptions { MaxMonthRows = 100, ThrottleMilliseconds = 0 };
        var svc = Create(_db, () => new LedgerFlexiIdList([1, 2], 5_000_000), ClientReturning().Object, options: options);

        var result = await svc.ReconcileMonthAsync(Nov);

        result!.Status.Should().Be(LedgerMonthCheck.StatusFailedGuard);
        result.FlexiRows.Should().Be(5_000_000);
        result.ErrorMessage.Should().Contain("sanity cap");
        result.RowsDeleted.Should().Be(0);
        (await LocalIdsAsync(Nov, new DateOnly(2026, 11, 30))).Should().Equal(1, 2, 3);
    }

    [Fact]
    public async Task The_cap_passed_to_the_reader_is_tightened_by_the_local_count_once_it_is_meaningful()
    {
        await SeedLocalAsync(new DateOnly(2026, 11, 10), 1, 2, 3, 4);
        var options = new FlexiLedgerReconcileOptions
        {
            MaxMonthRows = 1000,
            MaxFlexiToLocalRatio = 5,
            RatioGuardMinLocalRows = 4,
            ThrottleMilliseconds = 0,
        };
        var reader = new FakeIdReader(() => IdList(1, 2, 3, 4));
        var syncOptions = Options.Create(new FlexiAnalyticsSyncOptions { BatchSize = 2, BackfillThrottleMilliseconds = 0 });
        var client = ClientReturning().Object;
        var sync = new LedgerSyncService(client, new SyncWatermarkRepository(_db), _db, syncOptions, NullLogger<LedgerSyncService>.Instance);
        var svc = new LedgerReconciliationService(
            reader, client, sync, _db, syncOptions, Options.Create(options), NullLogger<LedgerReconciliationService>.Instance);

        await svc.ReconcileMonthAsync(Nov);

        reader.LastMaxRows.Should().Be(20); // 4 local rows x 5
    }

    [Fact]
    public async Task When_FlexiBee_reports_zero_rows_but_local_has_rows_the_month_is_never_wiped()
    {
        await SeedLocalAsync(new DateOnly(2026, 11, 10), 1, 2, 3);
        var svc = Create(_db, () => IdList(), ClientReturning().Object);

        var result = await svc.ReconcileMonthAsync(Nov);

        result!.Status.Should().Be(LedgerMonthCheck.StatusFailedGuard);
        (await LocalIdsAsync(Nov, new DateOnly(2026, 11, 30))).Should().HaveCount(3);
    }

    [Fact]
    public async Task Month_with_no_rows_on_either_side_is_OK()
    {
        var svc = Create(_db, () => IdList(), ClientReturning().Object);

        var result = await svc.ReconcileMonthAsync(new DateOnly(2030, 1, 1));

        result!.Status.Should().Be(LedgerMonthCheck.StatusOk);
    }

    [Fact]
    public async Task When_the_month_re_read_misses_a_row_FlexiBee_listed_nothing_changes()
    {
        // The SDK swallows errors into an empty list: a failed re-read must not turn into "delete only".
        await SeedLocalAsync(new DateOnly(2026, 11, 10), 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 99);
        var svc = Create(_db, () => IdList(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 30), ClientReturning().Object);

        var result = await svc.ReconcileMonthAsync(Nov);

        result!.Status.Should().Be(LedgerMonthCheck.StatusFailed);
        (await LocalIdsAsync(Nov, new DateOnly(2026, 11, 30))).Should().Contain(99L).And.NotContain(30L);
    }

    [Fact]
    public async Task When_the_post_condition_fails_the_whole_month_transaction_is_rolled_back()
    {
        // FlexiBee lists 30 for November but the re-read returns it dated December: after the repair the
        // November sets still differ, so the delete of 99 must be rolled back with everything else.
        await SeedLocalAsync(new DateOnly(2026, 11, 10), 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 99);
        var rows = Enumerable.Range(1, 20).Select(i => Dto(i, new DateTime(2026, 11, 10)))
            .Append(Dto(30, new DateTime(2026, 12, 2))).ToArray();
        var svc = Create(_db, () => IdList([.. Enumerable.Range(1, 20).Select(i => (long)i), 30]), ClientReturning(rows).Object);

        var result = await svc.ReconcileMonthAsync(Nov);

        result!.Status.Should().Be(LedgerMonthCheck.StatusFailed);
        result.ErrorMessage.Should().Contain("rolled back");
        (await LocalIdsAsync(Nov, new DateOnly(2026, 11, 30))).Should().Contain(99L).And.HaveCount(21);
        (await LocalIdsAsync(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31))).Should().BeEmpty();
    }

    [Fact]
    public async Task Does_not_run_while_another_ledger_writer_holds_the_lock_and_does_not_touch_data()
    {
        await SeedLocalAsync(new DateOnly(2026, 11, 10), 1, 2, 3, 99);
        await using var otherDb = NewContext();
        await using var held = await LedgerAdvisoryLock.AcquireAsync(otherDb, CancellationToken.None);
        var svc = Create(_db, () => IdList(1, 2, 3), ClientReturning().Object, maxShare: 1.0);

        var result = await svc.ReconcileMonthAsync(Nov);

        result.Should().BeNull();
        (await LocalIdsAsync(Nov, new DateOnly(2026, 11, 30))).Should().Contain(99L);
        (await _db.LedgerMonthChecks.AsNoTracking().CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task The_nightly_sync_waits_for_the_reconcile_lock_instead_of_running_in_parallel()
    {
        var client = new Mock<ILedgerClient>();
        client.Setup(c => c.GetChangedSinceAsync(It.IsAny<DateTime>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<LedgerItemFlexiDto>());
        await using var otherDb = NewContext();
        var held = await LedgerAdvisoryLock.AcquireAsync(otherDb, CancellationToken.None);
        var sync = new LedgerSyncService(
            client.Object, new SyncWatermarkRepository(_db), _db,
            Options.Create(new FlexiAnalyticsSyncOptions { BatchSize = 2 }), NullLogger<LedgerSyncService>.Instance);

        var running = sync.SyncAsync();
        await Task.Delay(500);
        running.IsCompleted.Should().BeFalse("the sync must wait while the reconcile holds the ledger lock");

        await held.DisposeAsync();
        (await running.WaitAsync(TimeSpan.FromSeconds(20))).IsSuccess.Should().BeTrue();
    }
}
