using Anela.Heblo.Adapters.Flexi.Analytics;
using Anela.Heblo.Domain.Features.BackgroundJobs;
using Anela.Heblo.Persistence.Analytics.Entities;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace Anela.Heblo.Adapters.Flexi.Tests.Analytics;

public class FlexiLedgerReconcileJobTests
{
    private static readonly DateOnly InitialFrom = new(2025, 11, 1);

    private static readonly DateTimeOffset PassStart = new(2026, 12, 20, 0, 0, 0, TimeSpan.FromHours(1));
    private static readonly IReadOnlyDictionary<DateOnly, DateTimeOffset> NothingChecked = new Dictionary<DateOnly, DateTimeOffset>();

    private static DateOnly[] Plan(
        DateOnly today, FlexiLedgerReconcileOptions options, DateOnly initialFrom,
        IReadOnlyDictionary<DateOnly, DateTimeOffset>? lastChecked = null) =>
        FlexiLedgerReconcileJob.PlanRun(today, PassStart, options, initialFrom, lastChecked ?? NothingChecked).Months.ToArray();

    [Fact]
    public void Nightly_run_covers_current_month_and_MonthsBack_previous_months()
    {
        // Every older month was already checked after the latest full-pass day: nothing else is due.
        var fresh = Enumerable.Range(0, 14).ToDictionary(i => InitialFrom.AddMonths(i), _ => PassStart.AddHours(5));

        var months = Plan(new DateOnly(2026, 12, 21), new FlexiLedgerReconcileOptions { MonthsBack = 3 }, InitialFrom, fresh);

        months.Should().Equal(new DateOnly(2026, 9, 1), new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 1));
    }

    [Fact]
    public void Nightly_run_crosses_the_year_boundary()
    {
        var months = Plan(new DateOnly(2027, 1, 12), new FlexiLedgerReconcileOptions { MonthsBack = 2 }, new DateOnly(2026, 11, 1));

        months.Should().Equal(new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 1), new DateOnly(2027, 1, 1));
    }

    [Fact]
    public void Full_pass_is_due_for_every_month_not_checked_since_the_full_pass_day()
    {
        var months = Plan(new DateOnly(2026, 12, 20), new FlexiLedgerReconcileOptions { MonthsBack = 1, MaxMonthsPerRun = 0 }, new DateOnly(2026, 9, 17));

        months.Should().BeEquivalentTo(new[] { new DateOnly(2026, 9, 1), new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 1) });
    }

    [Fact]
    public void Run_is_capped_to_MaxMonthsPerRun_recent_months_first_then_least_recently_checked()
    {
        var checkedAt = new Dictionary<DateOnly, DateTimeOffset>
        {
            [new DateOnly(2026, 1, 1)] = PassStart.AddDays(-30),
            [new DateOnly(2026, 2, 1)] = PassStart.AddDays(-60),
        };
        var plan = FlexiLedgerReconcileJob.PlanRun(
            new DateOnly(2026, 12, 20), PassStart, new FlexiLedgerReconcileOptions { MonthsBack = 1, MaxMonthsPerRun = 5 },
            new DateOnly(2025, 11, 1), checkedAt);

        plan.Months.Should().HaveCount(5);
        plan.Months.Take(2).Should().Equal(new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 1));
        // never checked first, then the oldest check (Feb before Jan).
        plan.Months.Skip(2).Should().Equal(new DateOnly(2025, 11, 1), new DateOnly(2025, 12, 1), new DateOnly(2026, 3, 1));
        plan.Deferred.Should().Be(14 - 5 + 0); // 14 months from 2025-11 to 2026-12, all due
    }

    [Fact]
    public void Months_checked_since_the_full_pass_day_are_not_due_again_so_a_capped_pass_resumes_and_ends()
    {
        var done = Enumerable.Range(0, 10).ToDictionary(i => InitialFrom.AddMonths(i), _ => PassStart.AddHours(4));

        var plan = FlexiLedgerReconcileJob.PlanRun(
            new DateOnly(2026, 12, 22), PassStart, new FlexiLedgerReconcileOptions { MonthsBack = 1, MaxMonthsPerRun = 12 }, InitialFrom, done);

        // 2025-11..2026-08 are done; 2026-09 and 2026-10 are still due and come after the recent months.
        plan.Months.Should().Equal(new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 1), new DateOnly(2026, 9, 1), new DateOnly(2026, 10, 1));
        plan.Deferred.Should().Be(0);
    }

    private static LedgerMonthCheck Check(DateOnly month, string status) => new() { Month = month, Status = status };

    private static (FlexiLedgerReconcileJob Job, Mock<ILedgerReconciliationService> Reconcile, Mock<IFlexiAnalyticsSyncService> Sync) Create(
        Func<DateOnly, LedgerMonthCheck?> reconcile, FlexiLedgerReconcileOptions? options = null, FakeTimeProvider? clock = null)
    {
        var reconciliation = new Mock<ILedgerReconciliationService>();
        reconciliation.Setup(r => r.ReconcileMonthAsync(It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((DateOnly m, CancellationToken _) => reconcile(m));
        // Every month was already checked after the latest full-pass day (Sunday): only the recent months are due.
        reconciliation.Setup(r => r.GetLastCheckedAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Enumerable.Range(0, 14).ToDictionary(i => InitialFrom.AddMonths(i), _ => new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero)));
        var sync = new Mock<IFlexiAnalyticsSyncService>();
        // Monday 2026-12-21 03:30 Prague.
        clock ??= new FakeTimeProvider(new DateTimeOffset(2026, 12, 21, 2, 30, 0, TimeSpan.Zero));
        var job = new FlexiLedgerReconcileJob(
            reconciliation.Object, sync.Object,
            Options.Create(options ?? new FlexiLedgerReconcileOptions { MonthsBack = 1 }),
            Options.Create(new FlexiAnalyticsSyncOptions { InitialBackfillFrom = "2025-11-01" }),
            clock, NullLogger<FlexiLedgerReconcileJob>.Instance);
        return (job, reconciliation, sync);
    }

    [Fact]
    public async Task Stops_starting_months_once_the_time_budget_is_spent_and_does_not_fail()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 21, 2, 30, 0, TimeSpan.Zero));
        var (job, reconcile, _) = Create(
            m => { clock.Advance(TimeSpan.FromSeconds(400)); return Check(m, LedgerMonthCheck.StatusOk); },
            new FlexiLedgerReconcileOptions { MonthsBack = 3, RunBudgetSeconds = 600 }, clock);

        await job.ExecuteAsync();

        // 400 s after the first month, 800 s after the second: the third is never started.
        reconcile.Verify(r => r.ReconcileMonthAsync(It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task Does_at_least_one_month_even_when_the_budget_is_zero()
    {
        var (job, reconcile, _) = Create(m => Check(m, LedgerMonthCheck.StatusOk), new FlexiLedgerReconcileOptions { MonthsBack = 3, RunBudgetSeconds = 0 });

        await job.ExecuteAsync();

        reconcile.Verify(r => r.ReconcileMonthAsync(It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Refreshes_the_views_once_when_any_month_was_repaired()
    {
        var (job, reconcile, sync) = Create(m =>
            Check(m, m.Month == 11 ? LedgerMonthCheck.StatusRepaired : LedgerMonthCheck.StatusOk));

        await job.ExecuteAsync();

        reconcile.Verify(r => r.ReconcileMonthAsync(new DateOnly(2026, 11, 1), It.IsAny<CancellationToken>()), Times.Once);
        reconcile.Verify(r => r.ReconcileMonthAsync(new DateOnly(2026, 12, 1), It.IsAny<CancellationToken>()), Times.Once);
        sync.Verify(s => s.RefreshReadModelsAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Does_not_refresh_the_views_when_nothing_changed()
    {
        var (job, _, sync) = Create(m => Check(m, LedgerMonthCheck.StatusOk));

        await job.ExecuteAsync();

        sync.Verify(s => s.RefreshReadModelsAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(LedgerMonthCheck.StatusFailed)]
    [InlineData(LedgerMonthCheck.StatusFailedGuard)]
    public async Task Fails_the_run_after_all_months_when_a_month_failed_and_still_refreshes_repaired_ones(string failedStatus)
    {
        var (job, reconcile, sync) = Create(m =>
            Check(m, m.Month == 11 ? failedStatus : LedgerMonthCheck.StatusRepaired));

        var act = () => job.ExecuteAsync();

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*2026-11*");
        reconcile.Verify(r => r.ReconcileMonthAsync(It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        sync.Verify(s => s.RefreshReadModelsAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Stops_without_failing_when_another_writer_holds_the_lock()
    {
        var (job, reconcile, sync) = Create(_ => null);

        await job.ExecuteAsync();

        reconcile.Verify(r => r.ReconcileMonthAsync(It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()), Times.Once);
        sync.Verify(s => s.RefreshReadModelsAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Disabled_job_does_nothing()
    {
        var (job, reconcile, _) = Create(m => Check(m, LedgerMonthCheck.StatusOk), new FlexiLedgerReconcileOptions { Enabled = false });

        await job.ExecuteAsync();

        reconcile.VerifyNoOtherCalls();
    }

    [Fact]
    public void Metadata_is_visible_on_the_Recurring_Jobs_page_after_the_nightly_sync()
    {
        var (job, _, _) = Create(m => Check(m, LedgerMonthCheck.StatusOk));

        job.Metadata.JobName.Should().Be("flexi-ledger-reconcile");
        job.Metadata.Category.Should().Be(RecurringJobCategory.Integrations);
        job.Metadata.CronExpression.Should().Be("30 3 * * *");
        job.Metadata.TimeZoneId.Should().Be("Europe/Prague");
        job.Metadata.DefaultIsEnabled.Should().BeTrue();
    }

    [Fact]
    public void AddFlexiAdapter_registers_the_reconcile_job_next_to_the_sync_job()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["FlexiBeeSettings:Server"] = "https://example.flexibee.eu",
            ["FlexiBeeSettings:Login"] = "t",
            ["FlexiBeeSettings:Password"] = "t",
            ["FlexiBeeSettings:Company"] = "t",
            ["AnalyticsDatabase:ConnectionString"] = "Host=localhost;Database=Heblo_V3;Username=u;Password=p",
        }).Build();
        var services = new ServiceCollection();

        services.AddFlexiAdapter(configuration);

        services.Should().ContainSingle(d => d.ServiceType == typeof(IRecurringJob) && d.ImplementationType == typeof(FlexiLedgerReconcileJob));
        services.Should().ContainSingle(d => d.ServiceType == typeof(IRecurringJob) && d.ImplementationType == typeof(FlexiAnalyticsSyncJob));
        services.Should().Contain(d => d.ServiceType == typeof(ILedgerReconciliationService));
    }
}
