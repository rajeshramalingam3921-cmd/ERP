using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P2Dunning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "collection_notes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sales_invoice_id = table.Column<Guid>(type: "uuid", nullable: true),
                    note_date = table.Column<DateOnly>(type: "date", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    promise_date = table.Column<DateOnly>(type: "date", nullable: true),
                    promise_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_collection_notes", x => x.id);
                    table.CheckConstraint("ck_collection_notes", "length(btrim(note)) > 0 AND (kind <> 'Promise' OR (promise_date IS NOT NULL AND promise_amount > 0)) AND (promise_amount IS NULL OR promise_amount > 0)");
                    table.ForeignKey(
                        name: "fk_collection_notes_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_collection_notes_customers_customer_id",
                        column: x => x.customer_id,
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_collection_notes_sales_invoices_sales_invoice_id",
                        column: x => x.sales_invoice_id,
                        principalTable: "sales_invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "dunning_notices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    notice_date = table.Column<DateOnly>(type: "date", nullable: false),
                    level = table.Column<int>(type: "integer", nullable: false),
                    total_overdue = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancelled_by = table.Column<Guid>(type: "uuid", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(140)", maxLength: 140, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dunning_notices", x => x.id);
                    table.CheckConstraint("ck_dunning_notices", "level BETWEEN 1 AND 3 AND total_overdue > 0 AND (status = 'Issued' OR (cancelled_at IS NOT NULL AND length(btrim(coalesce(cancel_reason, ''))) > 0))");
                    table.ForeignKey(
                        name: "fk_dunning_notices_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_dunning_notices_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_dunning_notices_customers_customer_id",
                        column: x => x.customer_id,
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "dunning_notice_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    notice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sales_invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoice_number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    invoice_date = table.Column<DateOnly>(type: "date", nullable: false),
                    due_date = table.Column<DateOnly>(type: "date", nullable: false),
                    days_overdue = table.Column<int>(type: "integer", nullable: false),
                    outstanding = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dunning_notice_lines", x => x.id);
                    table.CheckConstraint("ck_dunning_notice_lines", "outstanding > 0 AND days_overdue > 0");
                    table.ForeignKey(
                        name: "fk_dunning_notice_lines_dunning_notices_notice_id",
                        column: x => x.notice_id,
                        principalTable: "dunning_notices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_dunning_notice_lines_sales_invoices_sales_invoice_id",
                        column: x => x.sales_invoice_id,
                        principalTable: "sales_invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_collection_notes_company_id_customer_id_note_date",
                table: "collection_notes",
                columns: new[] { "company_id", "customer_id", "note_date" });

            migrationBuilder.CreateIndex(
                name: "ix_collection_notes_customer_id",
                table: "collection_notes",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "ix_collection_notes_sales_invoice_id",
                table: "collection_notes",
                column: "sales_invoice_id");

            migrationBuilder.CreateIndex(
                name: "ix_dunning_notice_lines_notice_id",
                table: "dunning_notice_lines",
                column: "notice_id");

            migrationBuilder.CreateIndex(
                name: "ix_dunning_notice_lines_sales_invoice_id",
                table: "dunning_notice_lines",
                column: "sales_invoice_id");

            migrationBuilder.CreateIndex(
                name: "ix_dunning_notices_branch_id",
                table: "dunning_notices",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_dunning_notices_company_id_idempotency_key",
                table: "dunning_notices",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_dunning_notices_company_id_number",
                table: "dunning_notices",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_dunning_notices_customer_id_notice_date",
                table: "dunning_notices",
                columns: new[] { "customer_id", "notice_date" },
                unique: true,
                filter: "status = 'Issued'");

            // Notices are never deleted, a cancelled notice is final and what a notice said cannot change; follow-up notes are append-only.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION rajex_guard_dunning_notice() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        RAISE EXCEPTION 'ledger_integrity: reminders cannot be deleted; cancel them with a reason';
                    END IF;
                    IF NEW.customer_id <> OLD.customer_id OR NEW.number <> OLD.number OR NEW.notice_date <> OLD.notice_date OR NEW.level <> OLD.level
                       OR NEW.total_overdue <> OLD.total_overdue OR NEW.company_id <> OLD.company_id THEN
                        RAISE EXCEPTION 'ledger_integrity: an issued reminder cannot be changed';
                    END IF;
                    IF OLD.status = 'Cancelled' AND (NEW.status <> 'Cancelled' OR NEW.cancel_reason IS DISTINCT FROM OLD.cancel_reason) THEN
                        RAISE EXCEPTION 'ledger_integrity: a cancelled reminder is final';
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_dunning_notices_guard BEFORE UPDATE OR DELETE ON dunning_notices
                    FOR EACH ROW EXECUTE FUNCTION rajex_guard_dunning_notice();

                CREATE OR REPLACE FUNCTION rajex_guard_collection_append_only() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'ledger_integrity: % rows cannot be changed or deleted', TG_TABLE_NAME;
                END $$;
                CREATE TRIGGER trg_dunning_notice_lines_guard BEFORE UPDATE OR DELETE ON dunning_notice_lines
                    FOR EACH ROW EXECUTE FUNCTION rajex_guard_collection_append_only();
                CREATE TRIGGER trg_collection_notes_guard BEFORE UPDATE OR DELETE ON collection_notes
                    FOR EACH ROW EXECUTE FUNCTION rajex_guard_collection_append_only();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_collection_notes_guard ON collection_notes;
                DROP TRIGGER IF EXISTS trg_dunning_notice_lines_guard ON dunning_notice_lines;
                DROP TRIGGER IF EXISTS trg_dunning_notices_guard ON dunning_notices;
                DROP FUNCTION IF EXISTS rajex_guard_collection_append_only();
                DROP FUNCTION IF EXISTS rajex_guard_dunning_notice();
                """);
            migrationBuilder.DropTable(
                name: "collection_notes");

            migrationBuilder.DropTable(
                name: "dunning_notice_lines");

            migrationBuilder.DropTable(
                name: "dunning_notices");
        }
    }
}
