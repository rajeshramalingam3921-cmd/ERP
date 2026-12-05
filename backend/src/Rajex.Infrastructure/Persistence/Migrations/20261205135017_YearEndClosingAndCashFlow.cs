using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class YearEndClosingAndCashFlow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "cash_flow_category",
                table: "accounts",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "year_end_closings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    financial_year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    retained_earnings_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    reversal_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    reversed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_year_end_closings", x => x.id);
                    table.CheckConstraint("ck_year_end_closings", "(status IN ('Posted', 'Reversed')) = (posted_at IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_year_end_closings_accounts_retained_earnings_account_id",
                        column: x => x.retained_earnings_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_year_end_closings_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_year_end_closings_financial_years_financial_year_id",
                        column: x => x.financial_year_id,
                        principalTable: "financial_years",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_accounts_cash_flow",
                table: "accounts",
                sql: "cash_flow_category IS NULL OR type IN ('Asset', 'Liability', 'Equity')");

            migrationBuilder.CreateIndex(
                name: "ix_year_end_closings_company_id_financial_year_id",
                table: "year_end_closings",
                columns: new[] { "company_id", "financial_year_id" });

            migrationBuilder.CreateIndex(
                name: "ix_year_end_closings_company_id_idempotency_key",
                table: "year_end_closings",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_year_end_closings_retained_earnings_account_id",
                table: "year_end_closings",
                column: "retained_earnings_account_id");

            migrationBuilder.CreateIndex(
                name: "ux_year_end_closings_pending",
                table: "year_end_closings",
                column: "financial_year_id",
                unique: true,
                filter: "status = 'PendingApproval'");

            // Cash-flow sections for the standard ledgers of existing companies, matched on both code and the default name so a
            // ledger the company has renamed or repurposed keeps the default rule.
            migrationBuilder.Sql("""
                UPDATE accounts SET cash_flow_category = v.category
                FROM (VALUES ('1210', 'Property, Plant and Equipment', 'Investing'),
                             ('1220', 'Accumulated Depreciation', 'Operating'),
                             ('2210', 'Long-term Borrowings', 'Financing')) AS v(code, name, category)
                WHERE accounts.code = v.code AND accounts.name = v.name AND accounts.is_group = false AND accounts.cash_flow_category IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "year_end_closings");

            migrationBuilder.DropCheckConstraint(
                name: "ck_accounts_cash_flow",
                table: "accounts");

            migrationBuilder.DropColumn(
                name: "cash_flow_category",
                table: "accounts");
        }
    }
}
