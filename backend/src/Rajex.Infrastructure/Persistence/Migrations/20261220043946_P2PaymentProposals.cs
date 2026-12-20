using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P2PaymentProposals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "payment_proposals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    proposal_date = table.Column<DateOnly>(type: "date", nullable: false),
                    payment_date = table.Column<DateOnly>(type: "date", nullable: false),
                    due_on_or_before = table.Column<DateOnly>(type: "date", nullable: false),
                    paid_from_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    executed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    executed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    submitted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payment_proposals", x => x.id);
                    table.CheckConstraint("ck_payment_proposals_state", "(status <> 'Executed' OR (executed_at IS NOT NULL AND approved_by IS NOT NULL)) AND (status <> 'Cancelled' OR cancelled_at IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_payment_proposals_accounts_paid_from_account_id",
                        column: x => x.paid_from_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payment_proposals_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payment_proposals_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payment_proposal_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    proposal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    supplier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    supplier_invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    payment_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payment_proposal_lines", x => x.id);
                    table.CheckConstraint("ck_payment_proposal_lines_amount", "amount > 0");
                    table.ForeignKey(
                        name: "fk_payment_proposal_lines_payment_proposals_proposal_id",
                        column: x => x.proposal_id,
                        principalTable: "payment_proposals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_payment_proposal_lines_supplier_invoices_supplier_invoice_id",
                        column: x => x.supplier_invoice_id,
                        principalTable: "supplier_invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payment_proposal_lines_supplier_payments_payment_id",
                        column: x => x.payment_id,
                        principalTable: "supplier_payments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payment_proposal_lines_suppliers_supplier_id",
                        column: x => x.supplier_id,
                        principalTable: "suppliers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_payment_proposal_lines_payment_id",
                table: "payment_proposal_lines",
                column: "payment_id");

            migrationBuilder.CreateIndex(
                name: "ix_payment_proposal_lines_proposal_id_supplier_invoice_id",
                table: "payment_proposal_lines",
                columns: new[] { "proposal_id", "supplier_invoice_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payment_proposal_lines_supplier_id",
                table: "payment_proposal_lines",
                column: "supplier_id");

            migrationBuilder.CreateIndex(
                name: "ix_payment_proposal_lines_supplier_invoice_id",
                table: "payment_proposal_lines",
                column: "supplier_invoice_id");

            migrationBuilder.CreateIndex(
                name: "ix_payment_proposals_branch_id",
                table: "payment_proposals",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_payment_proposals_company_id_idempotency_key",
                table: "payment_proposals",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payment_proposals_company_id_number",
                table: "payment_proposals",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payment_proposals_company_id_status",
                table: "payment_proposals",
                columns: new[] { "company_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_payment_proposals_paid_from_account_id",
                table: "payment_proposals",
                column: "paid_from_account_id");

            // Executed and cancelled proposals are final; an executed proposal's bills and amounts cannot change or disappear.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION rajex_guard_payment_proposal() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        RAISE EXCEPTION 'ledger_integrity: payment proposals cannot be deleted; cancel them';
                    END IF;
                    IF OLD.status IN ('Executed', 'Cancelled') AND (NEW.status <> OLD.status OR NEW.executed_at IS DISTINCT FROM OLD.executed_at
                       OR NEW.payment_date <> OLD.payment_date OR NEW.paid_from_account_id <> OLD.paid_from_account_id) THEN
                        RAISE EXCEPTION 'ledger_integrity: an executed or cancelled payment proposal is final';
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_payment_proposals_guard BEFORE UPDATE OR DELETE ON payment_proposals
                    FOR EACH ROW EXECUTE FUNCTION rajex_guard_payment_proposal();

                CREATE OR REPLACE FUNCTION rajex_guard_payment_proposal_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM payment_proposals WHERE id = OLD.proposal_id;
                    IF st = 'Executed' AND (TG_OP = 'DELETE' OR NEW.amount <> OLD.amount OR NEW.supplier_invoice_id <> OLD.supplier_invoice_id
                       OR NEW.payment_id IS DISTINCT FROM OLD.payment_id) THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of an executed payment proposal cannot change';
                    END IF;
                    IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_payment_proposal_lines_guard BEFORE UPDATE OR DELETE ON payment_proposal_lines
                    FOR EACH ROW EXECUTE FUNCTION rajex_guard_payment_proposal_line();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_payment_proposal_lines_guard ON payment_proposal_lines;
                DROP FUNCTION IF EXISTS rajex_guard_payment_proposal_line();
                DROP TRIGGER IF EXISTS trg_payment_proposals_guard ON payment_proposals;
                DROP FUNCTION IF EXISTS rajex_guard_payment_proposal();
                """);
            migrationBuilder.DropTable(
                name: "payment_proposal_lines");

            migrationBuilder.DropTable(
                name: "payment_proposals");
        }
    }
}
