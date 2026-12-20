using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P2VendorReconciliation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "vendor_reconciliations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    supplier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    from_date = table.Column<DateOnly>(type: "date", nullable: false),
                    to_date = table.Column<DateOnly>(type: "date", nullable: false),
                    statement_balance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vendor_reconciliations", x => x.id);
                    table.CheckConstraint("ck_vendor_reconciliations", "to_date >= from_date AND (status <> 'Completed' OR (completed_at IS NOT NULL AND completed_by IS NOT NULL))");
                    table.ForeignKey(
                        name: "fk_vendor_reconciliations_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vendor_reconciliations_suppliers_supplier_id",
                        column: x => x.supplier_id,
                        principalTable: "suppliers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vendor_statement_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reconciliation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    debit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    credit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    matched_journal_line_id = table.Column<Guid>(type: "uuid", nullable: true),
                    manual_match = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vendor_statement_lines", x => x.id);
                    table.CheckConstraint("ck_vendor_statement_lines", "debit >= 0 AND credit >= 0 AND (debit > 0) <> (credit > 0) AND (matched_journal_line_id IS NOT NULL OR NOT manual_match)");
                    table.ForeignKey(
                        name: "fk_vendor_statement_lines_journal_lines_matched_journal_line_id",
                        column: x => x.matched_journal_line_id,
                        principalTable: "journal_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vendor_statement_lines_vendor_reconciliations_reconciliatio",
                        column: x => x.reconciliation_id,
                        principalTable: "vendor_reconciliations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_vendor_reconciliations_company_id_idempotency_key",
                table: "vendor_reconciliations",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_vendor_reconciliations_company_id_number",
                table: "vendor_reconciliations",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_vendor_reconciliations_company_id_supplier_id_to_date",
                table: "vendor_reconciliations",
                columns: new[] { "company_id", "supplier_id", "to_date" });

            migrationBuilder.CreateIndex(
                name: "ix_vendor_reconciliations_supplier_id",
                table: "vendor_reconciliations",
                column: "supplier_id");

            migrationBuilder.CreateIndex(
                name: "ix_vendor_statement_lines_matched_journal_line_id",
                table: "vendor_statement_lines",
                column: "matched_journal_line_id");

            migrationBuilder.CreateIndex(
                name: "ix_vendor_statement_lines_reconciliation_id_line_no",
                table: "vendor_statement_lines",
                columns: new[] { "reconciliation_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_vendor_statement_lines_reconciliation_id_matched_journal_li",
                table: "vendor_statement_lines",
                columns: new[] { "reconciliation_id", "matched_journal_line_id" },
                unique: true,
                filter: "matched_journal_line_id IS NOT NULL");
            // Completed or cancelled reconciliations are frozen; statement lines change only while open.
            migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION rajex_guard_vendor_reconciliation() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        RAISE EXCEPTION 'ledger_integrity: supplier reconciliations cannot be deleted; cancel instead';
    END IF;
    IF OLD.status <> 'Open' THEN
        RAISE EXCEPTION 'ledger_integrity: supplier reconciliation % is % and cannot be changed', OLD.number, OLD.status;
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER trg_vendor_reconciliations_guard BEFORE UPDATE OR DELETE ON vendor_reconciliations
    FOR EACH ROW EXECUTE FUNCTION rajex_guard_vendor_reconciliation();

CREATE OR REPLACE FUNCTION rajex_guard_vendor_statement_line() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE v_status text;
BEGIN
    SELECT status INTO v_status FROM vendor_reconciliations WHERE id = COALESCE(NEW.reconciliation_id, OLD.reconciliation_id);
    IF v_status IS DISTINCT FROM 'Open' AND v_status IS NOT NULL THEN
        RAISE EXCEPTION 'ledger_integrity: supplier reconciliation is % and its statement lines cannot be changed', v_status;
    END IF;
    IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER trg_vendor_statement_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON vendor_statement_lines
    FOR EACH ROW EXECUTE FUNCTION rajex_guard_vendor_statement_line();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DROP TRIGGER IF EXISTS trg_vendor_statement_lines_guard ON vendor_statement_lines;
DROP TRIGGER IF EXISTS trg_vendor_reconciliations_guard ON vendor_reconciliations;
DROP FUNCTION IF EXISTS rajex_guard_vendor_statement_line();
DROP FUNCTION IF EXISTS rajex_guard_vendor_reconciliation();");
            migrationBuilder.DropTable(
                name: "vendor_statement_lines");

            migrationBuilder.DropTable(
                name: "vendor_reconciliations");
        }
    }
}
