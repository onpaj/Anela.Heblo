using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Anela.Heblo.Persistence.Analytics.Migrations
{
    /// <inheritdoc />
    public partial class AddLedgerMonthCheck : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ledger_month_check",
                schema: "flexi_raw",
                columns: table => new
                {
                    month = table.Column<DateOnly>(type: "date", nullable: false),
                    checked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    flexi_rows = table.Column<int>(type: "integer", nullable: true),
                    local_rows_before = table.Column<int>(type: "integer", nullable: false),
                    local_rows_after = table.Column<int>(type: "integer", nullable: false),
                    rows_deleted = table.Column<int>(type: "integer", nullable: false),
                    rows_inserted = table.Column<int>(type: "integer", nullable: false),
                    error_message = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ledger_month_check", x => x.month);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ledger_month_check",
                schema: "flexi_raw");
        }
    }
}
