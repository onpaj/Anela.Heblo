using Anela.Heblo.Application.Features.Reporting.Catalog;
using Anela.Heblo.Application.Features.Reporting.Data;
using Anela.Heblo.Application.Features.Reporting.Query;
using Anela.Heblo.Tests.Common;
using FluentAssertions;
using Npgsql;
using Xunit;

namespace Anela.Heblo.Tests.Features.Reporting.Integration;

[Collection("PostgresIntegration")]
[Trait("Category", "Integration")]
public class NpgsqlReportingDataReaderIntegrationTests
{
    private readonly PostgresSharedContainerFixture _fixture;

    public NpgsqlReportingDataReaderIntegrationTests(PostgresSharedContainerFixture fixture) => _fixture = fixture;

    // A stand-in for shoptet_raw.v_order_monthly with the same schema/view names and three months.
    private const string Seed = """
        CREATE SCHEMA shoptet_raw;
        CREATE TABLE shoptet_raw.t (order_month date, channel text, orders bigint, customers bigint,
            revenue_with_vat_czk numeric, revenue_without_vat_czk numeric, product_revenue_with_vat_czk numeric,
            shipping_charged_with_vat_czk numeric, payment_fee_with_vat_czk numeric, discount_with_vat_czk numeric,
            units numeric, avg_order_value_with_vat_czk numeric, avg_basket_units numeric);
        INSERT INTO shoptet_raw.t VALUES
            ('2026-07-01','eshop_mo',10,9,1000.50,826.86,900,50,0,0,30,100.05,3),
            ('2026-08-01','eshop_mo',20,18,2000,1652.89,1800,100,0,0,60,100,3),
            ('2026-09-01','eshop_vo',5,2,NULL,NULL,NULL,NULL,NULL,NULL,NULL,NULL,NULL);
        CREATE VIEW shoptet_raw.v_order_monthly AS SELECT * FROM shoptet_raw.t;
        CREATE TABLE shoptet_raw.sync_state (entity_name text, last_run_finished_at timestamptz, last_run_status text);
        INSERT INTO shoptet_raw.sync_state VALUES ('order', '2026-10-12 23:32:41+00', 'OK'), ('order_backfill', '2026-09-22 21:22:42+00', 'OK');
        CREATE SCHEMA flexi_raw;
        CREATE TABLE flexi_raw.sync_state (entity_name text, last_run_finished_at timestamptz, last_run_status text);
        INSERT INTO flexi_raw.sync_state VALUES ('ledger_entry', '2026-10-13 01:00:21+00', 'OK'), ('contact', '2026-10-13 01:00:22+00', 'FAILED');
        """;

    private async Task<NpgsqlDataSource> CreateAsync(string hint)
    {
        var cs = await _fixture.CreateDatabaseAsync(hint);
        var ds = NpgsqlDataSource.Create(cs);
        await using var cmd = ds.CreateCommand(Seed);
        await cmd.ExecuteNonQueryAsync();
        return ds;
    }

    private static readonly ReportDataset Orders = ReportDatasetCatalog.Find("shoptet.orders_monthly")!;

    [Fact]
    public async Task Returns_typed_rows_and_detects_a_further_page()
    {
        await using var ds = await CreateAsync("rep_rows");
        var command = ReportSqlBuilder.Build(Orders, new ReportQuery
        {
            Columns = ["order_month", "orders", "revenue_with_vat_czk", "channel"],
            Filters = [new ReportFilter { Column = "order_month", Op = "gte", Value = "2026-07" }],
            Limit = 2,
        });

        var result = await new NpgsqlReportingDataReader(ds).QueryAsync(command, default);

        result.HasMore.Should().BeTrue();
        result.Rows.Should().HaveCount(2);
        result.Rows[0].Should().Equal(new DateOnly(2026, 9, 1), 5L, null, "eshop_vo");
        result.Rows[1].Should().Equal(new DateOnly(2026, 8, 1), 20L, 2000m, "eshop_mo");
    }

    [Fact]
    public async Task Last_page_reports_no_more_rows()
    {
        await using var ds = await CreateAsync("rep_last");
        var command = ReportSqlBuilder.Build(Orders, new ReportQuery { Limit = 2, Offset = 2 });

        var result = await new NpgsqlReportingDataReader(ds).QueryAsync(command, default);

        result.HasMore.Should().BeFalse();
        result.Rows.Should().ContainSingle();
    }

    [Fact]
    public async Task In_and_contains_filters_bind_against_a_real_server()
    {
        await using var ds = await CreateAsync("rep_filters");
        var command = ReportSqlBuilder.Build(Orders, new ReportQuery
        {
            Columns = ["channel"],
            Filters =
            [
                new ReportFilter { Column = "channel", Op = "in", Values = ["eshop_mo", "prodejna"] },
                new ReportFilter { Column = "channel", Op = "contains", Value = "SHOP_m" },
            ],
        });

        var result = await new NpgsqlReportingDataReader(ds).QueryAsync(command, default);

        result.Rows.Should().HaveCount(2).And.OnlyContain(r => (string)r[0]! == "eshop_mo");
    }

    [Fact]
    public async Task Runs_in_a_read_only_transaction()
    {
        await using var ds = await CreateAsync("rep_readonly");
        var command = new ReportSqlCommand
        {
            Sql = "INSERT INTO shoptet_raw.t (channel) VALUES ('x') RETURNING channel",
            Parameters = [],
            OutputColumns = [ReportColumn.Text("channel", "c")],
            Limit = 1,
        };

        var act = () => new NpgsqlReportingDataReader(ds).QueryAsync(command, default);

        (await act.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("25006"); // read_only_sql_transaction
    }

    [Fact]
    public async Task Statement_timeout_raises_ReportQueryTimeoutException()
    {
        await using var ds = await CreateAsync("rep_timeout");
        var command = new ReportSqlCommand
        {
            Sql = "SELECT pg_sleep(5)::text AS x",
            Parameters = [],
            OutputColumns = [ReportColumn.Text("x", "x")],
            Limit = 1,
        };

        var act = () => new NpgsqlReportingDataReader(ds, TimeSpan.FromSeconds(1)).QueryAsync(command, default);

        await act.Should().ThrowAsync<ReportQueryTimeoutException>();
    }

    [Fact]
    public async Task Maps_every_column_type_from_non_native_server_types()
    {
        await using var ds = await CreateAsync("rep_types");
        // Integer from int4, Decimal from float8, Text from an int: exercises the Convert/ToString branches
        // rather than the server type already matching the CLR type.
        var command = new ReportSqlCommand
        {
            Sql = "SELECT DATE '2026-07-15', 42::int4, 12.5::float8, true, 7::int4",
            Parameters = [],
            OutputColumns =
            [
                ReportColumn.Date("d", "d"),
                ReportColumn.Int("i", "i"),
                ReportColumn.Dec("m", "m"),
                ReportColumn.Bool("b", "b"),
                ReportColumn.Text("t", "t"),
            ],
            Limit = 1,
        };

        var result = await new NpgsqlReportingDataReader(ds).QueryAsync(command, default);

        var row = result.Rows.Should().ContainSingle().Subject;
        row.Should().Equal(new DateOnly(2026, 7, 15), 42L, 12.5m, true, "7");
        row[0].Should().BeOfType<DateOnly>();
        row[1].Should().BeOfType<long>();
        row[2].Should().BeOfType<decimal>();
        row[3].Should().BeOfType<bool>();
        row[4].Should().BeOfType<string>();
    }

    [Fact]
    public async Task Maps_sql_null_to_null_for_every_column_type()
    {
        await using var ds = await CreateAsync("rep_nulls");
        var command = new ReportSqlCommand
        {
            Sql = "SELECT NULL::date, NULL::bigint, NULL::numeric, NULL::boolean, NULL::text",
            Parameters = [],
            OutputColumns =
            [
                ReportColumn.Date("d", "d"),
                ReportColumn.Int("i", "i"),
                ReportColumn.Dec("m", "m"),
                ReportColumn.Bool("b", "b"),
                ReportColumn.Text("t", "t"),
            ],
            Limit = 1,
        };

        var result = await new NpgsqlReportingDataReader(ds).QueryAsync(command, default);

        result.Rows.Should().ContainSingle().Which.Should().OnlyContain(v => v == null);
    }

    [Fact]
    public async Task Statement_timeout_wraps_the_query_canceled_server_error()
    {
        await using var ds = await CreateAsync("rep_timeout_inner");
        var command = new ReportSqlCommand
        {
            Sql = "SELECT pg_sleep(5)::text AS x",
            Parameters = [],
            OutputColumns = [ReportColumn.Text("x", "x")],
            Limit = 1,
        };

        var act = () => new NpgsqlReportingDataReader(ds, TimeSpan.FromSeconds(1)).QueryAsync(command, default);

        (await act.Should().ThrowAsync<ReportQueryTimeoutException>())
            .WithInnerException<PostgresException>()
            .Which.SqlState.Should().Be("57014"); // query_canceled
    }

    [Fact]
    public async Task Non_timeout_server_errors_propagate_unwrapped()
    {
        await using var ds = await CreateAsync("rep_err_raw");
        // 42P01 is swallowed by GetFreshnessAsync, but QueryAsync must only translate 57014.
        var command = new ReportSqlCommand
        {
            Sql = "SELECT x FROM shoptet_raw.does_not_exist",
            Parameters = [],
            OutputColumns = [ReportColumn.Text("x", "x")],
            Limit = 1,
        };

        var act = () => new NpgsqlReportingDataReader(ds).QueryAsync(command, default);

        // ThrowAsync<PostgresException> fails if the error was wrapped in ReportQueryTimeoutException.
        (await act.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("42P01"); // undefined_table
    }

    [Fact]
    public async Task Integer_column_over_a_fractional_numeric_rounds_to_the_nearest_whole_number()
    {
        await using var ds = await CreateAsync("rep_int_round");
        var command = new ReportSqlCommand
        {
            Sql = "SELECT 12.7::numeric, 12.5::numeric, 13.5::numeric",
            Parameters = [],
            OutputColumns = [ReportColumn.Int("a", "a"), ReportColumn.Int("b", "b"), ReportColumn.Int("c", "c")],
            Limit = 1,
        };

        var result = await new NpgsqlReportingDataReader(ds).QueryAsync(command, default);

        // Convert.ToInt64(decimal) rounds half to even; it does not truncate.
        result.Rows.Should().ContainSingle().Which.Should().Equal(13L, 12L, 14L);
    }

    [Fact]
    public async Task Integer_column_over_a_numeric_beyond_int64_throws_overflow()
    {
        await using var ds = await CreateAsync("rep_int_overflow");
        var command = new ReportSqlCommand
        {
            Sql = "SELECT 100000000000000000000::numeric",
            Parameters = [],
            OutputColumns = [ReportColumn.Int("i", "i")],
            Limit = 1,
        };

        var act = () => new NpgsqlReportingDataReader(ds).QueryAsync(command, default);

        await act.Should().ThrowAsync<OverflowException>();
    }

    [Fact]
    public async Task Integer_column_over_non_numeric_text_throws_format_exception()
    {
        await using var ds = await CreateAsync("rep_int_text");
        var command = new ReportSqlCommand
        {
            Sql = "SELECT 'eshop_mo'::text",
            Parameters = [],
            OutputColumns = [ReportColumn.Int("i", "i")],
            Limit = 1,
        };

        var act = () => new NpgsqlReportingDataReader(ds).QueryAsync(command, default);

        await act.Should().ThrowAsync<FormatException>();
    }

    [Fact]
    public async Task Decimal_column_over_non_numeric_text_throws_format_exception()
    {
        await using var ds = await CreateAsync("rep_dec_text");
        var command = new ReportSqlCommand
        {
            Sql = "SELECT 'eshop_mo'::text",
            Parameters = [],
            OutputColumns = [ReportColumn.Dec("m", "m")],
            Limit = 1,
        };

        var act = () => new NpgsqlReportingDataReader(ds).QueryAsync(command, default);

        await act.Should().ThrowAsync<FormatException>();
    }

    [Fact]
    public async Task Date_column_over_a_text_server_type_throws_invalid_cast()
    {
        await using var ds = await CreateAsync("rep_date_text");
        var command = new ReportSqlCommand
        {
            Sql = "SELECT '2026-07-01'::text",
            Parameters = [],
            OutputColumns = [ReportColumn.Date("d", "d")],
            Limit = 1,
        };

        var act = () => new NpgsqlReportingDataReader(ds).QueryAsync(command, default);

        await act.Should().ThrowAsync<InvalidCastException>();
    }

    [Fact]
    public async Task Boolean_column_over_an_integer_server_type_throws_invalid_cast()
    {
        await using var ds = await CreateAsync("rep_bool_int");
        var command = new ReportSqlCommand
        {
            Sql = "SELECT 1::int4",
            Parameters = [],
            OutputColumns = [ReportColumn.Bool("b", "b")],
            Limit = 1,
        };

        var act = () => new NpgsqlReportingDataReader(ds).QueryAsync(command, default);

        await act.Should().ThrowAsync<InvalidCastException>();
    }

    [Fact]
    public async Task Freshness_propagates_unrecognised_server_errors()
    {
        await using var ds = await CreateAsync("rep_fresh_bad_column");
        await using (var cmd = ds.CreateCommand("ALTER TABLE shoptet_raw.sync_state DROP COLUMN last_run_status"))
            await cmd.ExecuteNonQueryAsync();

        var act = () => new NpgsqlReportingDataReader(ds).GetFreshnessAsync(ReportSource.Eshop, default);

        (await act.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("42703"); // undefined_column
    }

    [Fact]
    public async Task Freshness_is_unknown_when_the_source_has_no_sync_state_rows()
    {
        await using var ds = await CreateAsync("rep_fresh_empty");
        await using (var cmd = ds.CreateCommand("DELETE FROM shoptet_raw.sync_state WHERE entity_name = 'order'"))
            await cmd.ExecuteNonQueryAsync();

        var shoptet = await new NpgsqlReportingDataReader(ds).GetFreshnessAsync(ReportSource.Eshop, default);

        shoptet.Status.Should().Be(ReportFreshness.Unknown);
        shoptet.LastSyncAt.Should().BeNull();
    }

    [Fact]
    public async Task Freshness_keeps_the_status_when_no_run_has_finished_yet()
    {
        await using var ds = await CreateAsync("rep_fresh_no_finish");
        await using (var cmd = ds.CreateCommand("UPDATE shoptet_raw.sync_state SET last_run_finished_at = NULL WHERE entity_name = 'order'"))
            await cmd.ExecuteNonQueryAsync();

        var shoptet = await new NpgsqlReportingDataReader(ds).GetFreshnessAsync(ReportSource.Eshop, default);

        shoptet.Status.Should().Be(ReportFreshness.Ok);
        shoptet.LastSyncAt.Should().BeNull();
    }

    [Fact]
    public async Task Freshness_is_unknown_when_the_sync_state_table_is_missing()
    {
        await using var ds = await CreateAsync("rep_fresh_no_table");
        await using (var cmd = ds.CreateCommand("DROP TABLE flexi_raw.sync_state"))
            await cmd.ExecuteNonQueryAsync();

        var flexi = await new NpgsqlReportingDataReader(ds).GetFreshnessAsync(ReportSource.Accounting, default);

        flexi.Status.Should().Be(ReportFreshness.Unknown);
        flexi.LastSyncAt.Should().BeNull();
    }

    [Fact]
    public async Task Freshness_reads_the_source_sync_state()
    {
        await using var ds = await CreateAsync("rep_fresh");
        var reader = new NpgsqlReportingDataReader(ds);

        var shoptet = await reader.GetFreshnessAsync(ReportSource.Eshop, default);
        var flexi = await reader.GetFreshnessAsync(ReportSource.Accounting, default);

        shoptet.Status.Should().Be("OK");
        shoptet.LastSyncAt.Should().Be(new DateTimeOffset(2026, 10, 12, 23, 32, 41, TimeSpan.Zero));
        flexi.Status.Should().Be("FAILED");
    }

    [Fact]
    public async Task Freshness_is_unknown_when_the_schema_is_missing()
    {
        await using var ds = await CreateAsync("rep_fresh_missing");

        var ga4 = await new NpgsqlReportingDataReader(ds).GetFreshnessAsync(ReportSource.WebAnalytics, default);

        ga4.Status.Should().Be("UNKNOWN");
        ga4.LastSyncAt.Should().BeNull();
    }
}
