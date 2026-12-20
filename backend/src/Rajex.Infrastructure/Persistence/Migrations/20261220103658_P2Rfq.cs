using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P2Rfq : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "rfqs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requisition_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    rfq_date = table.Column<DateOnly>(type: "date", nullable: false),
                    response_due_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    technical_weight = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    minimum_technical_score = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    terms = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    issued_by = table.Column<Guid>(type: "uuid", nullable: true),
                    issued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    awarded_quotation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    awarded_by = table.Column<Guid>(type: "uuid", nullable: true),
                    awarded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    award_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rfqs", x => x.id);
                    table.CheckConstraint("ck_rfqs", "response_due_date >= rfq_date AND technical_weight BETWEEN 0 AND 100 AND minimum_technical_score BETWEEN 0 AND 100 AND (status = 'Draft' OR status = 'Cancelled' OR (number IS NOT NULL AND issued_at IS NOT NULL)) AND (status <> 'Awarded' OR (awarded_quotation_id IS NOT NULL AND awarded_at IS NOT NULL))");
                    table.ForeignKey(
                        name: "fk_rfqs_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_rfqs_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_rfqs_purchase_requisitions_requisition_id",
                        column: x => x.requisition_id,
                        principalTable: "purchase_requisitions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_rfqs_supplier_quotations_awarded_quotation_id",
                        column: x => x.awarded_quotation_id,
                        principalTable: "supplier_quotations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "rfq_suppliers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    rfq_id = table.Column<Guid>(type: "uuid", nullable: false),
                    supplier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    technical_score = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    evaluation_notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    declined = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rfq_suppliers", x => x.id);
                    table.CheckConstraint("ck_rfq_suppliers", "technical_score IS NULL OR technical_score BETWEEN 0 AND 100");
                    table.ForeignKey(
                        name: "fk_rfq_suppliers_rfqs_rfq_id",
                        column: x => x.rfq_id,
                        principalTable: "rfqs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_rfq_suppliers_suppliers_supplier_id",
                        column: x => x.supplier_id,
                        principalTable: "suppliers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_rfq_suppliers_rfq_id_supplier_id",
                table: "rfq_suppliers",
                columns: new[] { "rfq_id", "supplier_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_rfq_suppliers_supplier_id",
                table: "rfq_suppliers",
                column: "supplier_id");

            migrationBuilder.CreateIndex(
                name: "ix_rfqs_awarded_quotation_id",
                table: "rfqs",
                column: "awarded_quotation_id");

            migrationBuilder.CreateIndex(
                name: "ix_rfqs_branch_id",
                table: "rfqs",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_rfqs_company_id_idempotency_key",
                table: "rfqs",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_rfqs_company_id_number",
                table: "rfqs",
                columns: new[] { "company_id", "number" },
                unique: true,
                filter: "number IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_rfqs_live_per_requisition",
                table: "rfqs",
                column: "requisition_id",
                unique: true,
                filter: "status IN ('Draft', 'Issued')");

            // An awarded or cancelled RFQ is frozen and none is deleted. Invited suppliers change only on a draft; scores only while issued.
            migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION rajex_guard_rfq() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        RAISE EXCEPTION 'ledger_integrity: RFQs cannot be deleted; cancel instead';
    END IF;
    IF OLD.status IN ('Awarded', 'Cancelled') THEN
        RAISE EXCEPTION 'ledger_integrity: RFQ % is % and cannot be changed', COALESCE(OLD.number, '(draft)'), OLD.status;
    END IF;
    IF OLD.status = 'Issued' AND (NEW.requisition_id <> OLD.requisition_id OR NEW.number IS DISTINCT FROM OLD.number
        OR NEW.technical_weight <> OLD.technical_weight OR NEW.minimum_technical_score <> OLD.minimum_technical_score
        OR NEW.response_due_date <> OLD.response_due_date OR NEW.rfq_date <> OLD.rfq_date) THEN
        RAISE EXCEPTION 'ledger_integrity: an issued RFQ keeps its terms and weights';
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER trg_rfqs_guard BEFORE UPDATE OR DELETE ON rfqs
    FOR EACH ROW EXECUTE FUNCTION rajex_guard_rfq();

CREATE OR REPLACE FUNCTION rajex_guard_rfq_supplier() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE v_status text;
BEGIN
    SELECT status INTO v_status FROM rfqs WHERE id = COALESCE(NEW.rfq_id, OLD.rfq_id);
    IF v_status IS NULL THEN RETURN COALESCE(NEW, OLD); END IF; -- no parent: the foreign key refuses the row
    IF TG_OP IN ('INSERT', 'DELETE') AND v_status <> 'Draft' THEN
        RAISE EXCEPTION 'ledger_integrity: suppliers are invited or removed only while the RFQ is a draft';
    END IF;
    IF TG_OP = 'UPDATE' AND (v_status NOT IN ('Draft', 'Issued') OR NEW.supplier_id <> OLD.supplier_id OR NEW.rfq_id <> OLD.rfq_id) THEN
        RAISE EXCEPTION 'ledger_integrity: RFQ % supplier scores cannot be changed', v_status;
    END IF;
    RETURN COALESCE(NEW, OLD);
END $$;
CREATE TRIGGER trg_rfq_suppliers_guard BEFORE INSERT OR UPDATE OR DELETE ON rfq_suppliers
    FOR EACH ROW EXECUTE FUNCTION rajex_guard_rfq_supplier();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DROP TRIGGER IF EXISTS trg_rfq_suppliers_guard ON rfq_suppliers;
DROP TRIGGER IF EXISTS trg_rfqs_guard ON rfqs;
DROP FUNCTION IF EXISTS rajex_guard_rfq_supplier();
DROP FUNCTION IF EXISTS rajex_guard_rfq();");

            migrationBuilder.DropTable(
                name: "rfq_suppliers");

            migrationBuilder.DropTable(
                name: "rfqs");
        }
    }
}
