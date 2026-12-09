using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Budgets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "budgets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    financial_year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    supersedes_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    submitted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    superseded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_budgets", x => x.id);
                    table.CheckConstraint("ck_budgets", "revision >= 1 AND ((status = 'Approved' OR status = 'Superseded') = (approved_at IS NOT NULL))");
                    table.ForeignKey(
                        name: "fk_budgets_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_budgets_budgets_supersedes_id",
                        column: x => x.supersedes_id,
                        principalTable: "budgets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_budgets_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_budgets_financial_years_financial_year_id",
                        column: x => x.financial_year_id,
                        principalTable: "financial_years",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "budget_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    budget_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    month = table.Column<DateOnly>(type: "date", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_budget_lines", x => x.id);
                    table.CheckConstraint("ck_budget_lines", "extract(day from month) = 1 AND amount <> 0");
                    table.ForeignKey(
                        name: "fk_budget_lines_accounts_account_id",
                        column: x => x.account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_budget_lines_budgets_budget_id",
                        column: x => x.budget_id,
                        principalTable: "budgets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_budget_lines_account_id",
                table: "budget_lines",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ix_budget_lines_budget_id_account_id_month",
                table: "budget_lines",
                columns: new[] { "budget_id", "account_id", "month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_budgets_branch_id",
                table: "budgets",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_budgets_company_id_financial_year_id_branch_id_status",
                table: "budgets",
                columns: new[] { "company_id", "financial_year_id", "branch_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_budgets_financial_year_id",
                table: "budgets",
                column: "financial_year_id");

            migrationBuilder.CreateIndex(
                name: "ix_budgets_supersedes_id",
                table: "budgets",
                column: "supersedes_id");

            migrationBuilder.CreateIndex(
                name: "ux_budgets_open_scope",
                table: "budgets",
                columns: new[] { "company_id", "financial_year_id", "branch_id" },
                unique: true,
                filter: "status IN ('Draft', 'PendingApproval')")
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.Sql("""
                CREATE UNIQUE INDEX ux_budgets_approved_scope ON budgets (company_id, financial_year_id, branch_id) NULLS NOT DISTINCT
                    WHERE status = 'Approved';

                -- Submitted and approved budgets are frozen: lines change only while the budget is a draft; an approved budget may only be
                -- marked superseded, and a superseded one never changes again.
                CREATE OR REPLACE FUNCTION rajex_guard_budget_lines() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE b uuid;
                BEGIN
                    b := CASE WHEN TG_OP = 'INSERT' THEN NEW.budget_id ELSE OLD.budget_id END;
                    IF EXISTS (SELECT 1 FROM budgets WHERE id = b AND status <> 'Draft') THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of a submitted or approved budget cannot be changed';
                    END IF;
                    IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_budget_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON budget_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_budget_lines();

                CREATE OR REPLACE FUNCTION rajex_guard_budgets() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        IF OLD.status <> 'Draft' THEN RAISE EXCEPTION 'ledger_integrity: only draft budgets can be deleted'; END IF;
                        RETURN OLD;
                    END IF;
                    IF OLD.status = 'Superseded' THEN RAISE EXCEPTION 'ledger_integrity: a superseded budget cannot be changed'; END IF;
                    IF OLD.status = 'Approved' AND (NEW.status <> 'Superseded' OR NEW.financial_year_id <> OLD.financial_year_id
                        OR NEW.branch_id IS DISTINCT FROM OLD.branch_id OR NEW.revision <> OLD.revision OR NEW.approved_by IS DISTINCT FROM OLD.approved_by) THEN
                        RAISE EXCEPTION 'ledger_integrity: an approved budget can only be superseded by an approved revision';
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_budgets_guard BEFORE UPDATE OR DELETE ON budgets FOR EACH ROW EXECUTE FUNCTION rajex_guard_budgets();

                INSERT INTO role_permissions (role_id, permission)
                SELECT r.id, p.permission
                FROM roles r
                CROSS JOIN (VALUES ('budget.view'),('budget.manage'),('budget.approve')) AS p(permission)
                WHERE r.is_system AND r.name = 'Administrator'
                ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM role_permissions WHERE permission IN ('budget.view', 'budget.manage', 'budget.approve');");
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_budgets_guard ON budgets; DROP FUNCTION IF EXISTS rajex_guard_budgets();
                DROP TRIGGER IF EXISTS trg_budget_lines_guard ON budget_lines; DROP FUNCTION IF EXISTS rajex_guard_budget_lines();
                DROP INDEX IF EXISTS ux_budgets_approved_scope;
                """);
            migrationBuilder.DropTable(
                name: "budget_lines");

            migrationBuilder.DropTable(
                name: "budgets");
        }
    }
}
