using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class G4SupplierAdvances : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "supplier_advance_adjustments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    supplier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    supplier_invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    adjustment_date = table.Column<DateOnly>(type: "date", nullable: false),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reversed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    reversed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reversal_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_supplier_advance_adjustments", x => x.id);
                    table.CheckConstraint("ck_supplier_advance_adjustments", "amount > 0 AND (status = 'Active' OR (reversed_at IS NOT NULL AND length(btrim(coalesce(reversal_reason, ''))) > 0))");
                    table.ForeignKey(
                        name: "fk_supplier_advance_adjustments_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_supplier_advance_adjustments_supplier_invoices_supplier_inv",
                        column: x => x.supplier_invoice_id,
                        principalTable: "supplier_invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_supplier_advance_adjustments_supplier_payments_payment_id",
                        column: x => x.payment_id,
                        principalTable: "supplier_payments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_supplier_advance_adjustments_suppliers_supplier_id",
                        column: x => x.supplier_id,
                        principalTable: "suppliers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_supplier_advance_adjustments_company_id_idempotency_key",
                table: "supplier_advance_adjustments",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_supplier_advance_adjustments_company_id_supplier_id_adjustm",
                table: "supplier_advance_adjustments",
                columns: new[] { "company_id", "supplier_id", "adjustment_date" });

            migrationBuilder.CreateIndex(
                name: "ix_supplier_advance_adjustments_payment_id",
                table: "supplier_advance_adjustments",
                column: "payment_id");

            migrationBuilder.CreateIndex(
                name: "ix_supplier_advance_adjustments_supplier_id",
                table: "supplier_advance_adjustments",
                column: "supplier_id");

            migrationBuilder.CreateIndex(
                name: "ix_supplier_advance_adjustments_supplier_invoice_id",
                table: "supplier_advance_adjustments",
                column: "supplier_invoice_id");

            // Adjustments are never deleted; only Active -> Reversed (with who, when and why) may change, once.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION rajex_guard_supplier_advance_adjustment() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        RAISE EXCEPTION 'ledger_integrity: advance adjustments cannot be deleted; reverse them';
                    END IF;
                    IF NEW.company_id <> OLD.company_id OR NEW.supplier_id <> OLD.supplier_id OR NEW.payment_id <> OLD.payment_id
                       OR NEW.supplier_invoice_id <> OLD.supplier_invoice_id OR NEW.amount <> OLD.amount OR NEW.adjustment_date <> OLD.adjustment_date
                       OR NEW.created_at <> OLD.created_at OR NEW.created_by IS DISTINCT FROM OLD.created_by THEN
                        RAISE EXCEPTION 'ledger_integrity: advance adjustments are immutable; reverse and re-adjust';
                    END IF;
                    IF OLD.status = 'Reversed' AND (NEW.status <> 'Reversed' OR NEW.reversed_at IS DISTINCT FROM OLD.reversed_at
                       OR NEW.reversed_by IS DISTINCT FROM OLD.reversed_by OR NEW.reversal_reason IS DISTINCT FROM OLD.reversal_reason) THEN
                        RAISE EXCEPTION 'ledger_integrity: a reversed advance adjustment is final';
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_supplier_advance_adjustments_guard BEFORE UPDATE OR DELETE ON supplier_advance_adjustments
                    FOR EACH ROW EXECUTE FUNCTION rajex_guard_supplier_advance_adjustment();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_supplier_advance_adjustments_guard ON supplier_advance_adjustments;
                DROP FUNCTION IF EXISTS rajex_guard_supplier_advance_adjustment();
                """);
            migrationBuilder.DropTable(
                name: "supplier_advance_adjustments");
        }
    }
}
