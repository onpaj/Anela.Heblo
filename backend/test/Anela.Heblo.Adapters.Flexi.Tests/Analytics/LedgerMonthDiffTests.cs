using Anela.Heblo.Adapters.Flexi.Analytics;
using FluentAssertions;
using Xunit;

namespace Anela.Heblo.Adapters.Flexi.Tests.Analytics;

public class LedgerMonthDiffTests
{
    private static HashSet<long> Set(params long[] ids) => ids.ToHashSet();

    private static LedgerMonthPlan Plan(
        HashSet<long> flexi, HashSet<long> local, int? rowCount = null, int? fetchedIdCount = null, double maxShare = 0.10) =>
        LedgerMonthDiff.Plan(flexi, rowCount ?? flexi.Count, fetchedIdCount ?? flexi.Count, local, maxShare);

    [Fact]
    public void Equal_sets_are_in_sync()
    {
        var plan = Plan(Set(1, 2, 3), Set(1, 2, 3));

        plan.Outcome.Should().Be(LedgerMonthPlanOutcome.InSync);
        plan.ToDelete.Should().BeEmpty();
        plan.ToInsert.Should().BeEmpty();
    }

    [Fact]
    public void Rows_only_local_are_deleted_and_rows_only_in_flexi_are_inserted()
    {
        var local = Enumerable.Range(1, 20).Select(i => (long)i).ToHashSet();
        var flexi = Enumerable.Range(2, 20).Select(i => (long)i).ToHashSet(); // 1 gone, 21 new

        var plan = Plan(flexi, local);

        plan.Outcome.Should().Be(LedgerMonthPlanOutcome.Repair);
        plan.ToDelete.Should().Equal(1L);
        plan.ToInsert.Should().Equal(21L);
    }

    [Fact]
    public void Missing_rows_only_is_a_repair_without_deletes()
    {
        var plan = Plan(Set(1, 2, 3), Set(1, 2));

        plan.Outcome.Should().Be(LedgerMonthPlanOutcome.Repair);
        plan.ToDelete.Should().BeEmpty();
        plan.ToInsert.Should().Equal(3L);
    }

    [Fact]
    public void Fewer_ids_fetched_than_row_count_fails_and_plans_nothing()
    {
        var plan = Plan(Set(1, 2), Set(1, 2, 3), rowCount: 5, fetchedIdCount: 2);

        plan.Outcome.Should().Be(LedgerMonthPlanOutcome.Failed);
        plan.ToDelete.Should().BeEmpty();
        plan.ToInsert.Should().BeEmpty();
    }

    [Fact]
    public void More_ids_fetched_than_row_count_fails()
    {
        var plan = Plan(Set(1, 2, 3), Set(1), rowCount: 2, fetchedIdCount: 3);

        plan.Outcome.Should().Be(LedgerMonthPlanOutcome.Failed);
    }

    [Fact]
    public void Duplicate_ids_in_the_list_fail()
    {
        // 3 ids fetched, matching @rowCount, but only 2 distinct: the list cannot be trusted.
        var plan = Plan(Set(1, 2), Set(1, 2), rowCount: 3, fetchedIdCount: 3);

        plan.Outcome.Should().Be(LedgerMonthPlanOutcome.Failed);
    }

    [Fact]
    public void Empty_id_list_with_rows_expected_fails_and_never_deletes()
    {
        var plan = Plan(Set(), Set(1, 2, 3), rowCount: 3, fetchedIdCount: 0);

        plan.Outcome.Should().Be(LedgerMonthPlanOutcome.Failed);
        plan.ToDelete.Should().BeEmpty();
    }

    [Fact]
    public void Zero_rows_in_flexi_and_empty_local_month_is_ok()
    {
        var plan = Plan(Set(), Set(), rowCount: 0, fetchedIdCount: 0);

        plan.Outcome.Should().Be(LedgerMonthPlanOutcome.InSync);
    }

    [Fact]
    public void Zero_rows_in_flexi_with_local_rows_is_a_guard_failure_never_a_delete()
    {
        var plan = Plan(Set(), Set(1, 2, 3), rowCount: 0, fetchedIdCount: 0);

        plan.Outcome.Should().Be(LedgerMonthPlanOutcome.FailedGuard);
        plan.ToDelete.Should().BeEmpty();
    }

    [Fact]
    public void Delete_share_above_the_limit_is_a_guard_failure()
    {
        var local = Enumerable.Range(1, 100).Select(i => (long)i).ToHashSet();
        var flexi = Enumerable.Range(12, 89).Select(i => (long)i).ToHashSet(); // 11 of 100 gone

        var plan = Plan(flexi, local, maxShare: 0.10);

        plan.Outcome.Should().Be(LedgerMonthPlanOutcome.FailedGuard);
        plan.ToDelete.Should().BeEmpty();
        plan.ToInsert.Should().BeEmpty();
    }

    [Fact]
    public void Delete_share_exactly_at_the_limit_is_allowed()
    {
        var local = Enumerable.Range(1, 100).Select(i => (long)i).ToHashSet();
        var flexi = Enumerable.Range(11, 90).Select(i => (long)i).ToHashSet(); // 10 of 100 gone

        var plan = Plan(flexi, local, maxShare: 0.10);

        plan.Outcome.Should().Be(LedgerMonthPlanOutcome.Repair);
        plan.ToDelete.Should().HaveCount(10);
    }

    [Fact]
    public void Guard_does_not_apply_when_nothing_is_deleted()
    {
        var plan = Plan(Set(1, 2, 3, 4), Set(1), maxShare: 0.0);

        plan.Outcome.Should().Be(LedgerMonthPlanOutcome.Repair);
        plan.ToInsert.Should().HaveCount(3);
    }
}
