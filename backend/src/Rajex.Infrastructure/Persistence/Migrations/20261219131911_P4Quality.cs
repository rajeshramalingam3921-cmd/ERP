using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P4Quality : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "gauges",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    location = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    interval_days = table.Column<int>(type: "integer", nullable: false),
                    last_calibrated = table.Column<DateOnly>(type: "date", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_gauges", x => x.id);
                    table.CheckConstraint("ck_gauges_interval", "interval_days BETWEEN 1 AND 3650");
                    table.ForeignKey(
                        name: "fk_gauges_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "inspection_lots",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    origin = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    goods_receipt_id = table.Column<Guid>(type: "uuid", nullable: true),
                    production_order_id = table.Column<Guid>(type: "uuid", nullable: true),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    sample_size = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    inspection_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    accepted_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    rejected_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    decision_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_inspection_lots", x => x.id);
                    table.CheckConstraint("ck_inspection_lots", "quantity > 0 AND sample_size > 0 AND sample_size <= quantity AND accepted_quantity >= 0 AND rejected_quantity >= 0 AND (status = 'Open' OR accepted_quantity + rejected_quantity = quantity)");
                    table.ForeignKey(
                        name: "fk_inspection_lots_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_inspection_lots_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_inspection_lots_goods_receipts_goods_receipt_id",
                        column: x => x.goods_receipt_id,
                        principalTable: "goods_receipts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_inspection_lots_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_inspection_lots_production_orders_production_order_id",
                        column: x => x.production_order_id,
                        principalTable: "production_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "inspection_plan_characteristics",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    lower_limit = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    upper_limit = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    unit = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_inspection_plan_characteristics", x => x.id);
                    table.ForeignKey(
                        name: "fk_inspection_plan_characteristics_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_inspection_plan_characteristics_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "calibration_records",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    gauge_id = table.Column<Guid>(type: "uuid", nullable: false),
                    calibration_date = table.Column<DateOnly>(type: "date", nullable: false),
                    passed = table.Column<bool>(type: "boolean", nullable: false),
                    certificate_no = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    performed_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_calibration_records", x => x.id);
                    table.ForeignKey(
                        name: "fk_calibration_records_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_calibration_records_gauges_gauge_id",
                        column: x => x.gauge_id,
                        principalTable: "gauges",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "inspection_characteristics",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    lot_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    lower_limit = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    upper_limit = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    unit = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    measured_value = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    passed = table.Column<bool>(type: "boolean", nullable: true),
                    result = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    remarks = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_inspection_characteristics", x => x.id);
                    table.ForeignKey(
                        name: "fk_inspection_characteristics_inspection_lots_lot_id",
                        column: x => x.lot_id,
                        principalTable: "inspection_lots",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "non_conformances",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    inspection_lot_id = table.Column<Guid>(type: "uuid", nullable: true),
                    item_id = table.Column<Guid>(type: "uuid", nullable: true),
                    supplier_id = table.Column<Guid>(type: "uuid", nullable: true),
                    quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                    reported_date = table.Column<DateOnly>(type: "date", nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    severity = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    disposition = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    root_cause = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    closure_note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    closed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_non_conformances", x => x.id);
                    table.ForeignKey(
                        name: "fk_non_conformances_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_non_conformances_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_non_conformances_inspection_lots_inspection_lot_id",
                        column: x => x.inspection_lot_id,
                        principalTable: "inspection_lots",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_non_conformances_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_non_conformances_suppliers_supplier_id",
                        column: x => x.supplier_id,
                        principalTable: "suppliers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "capa_actions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    ncr_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    owner = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    due_date = table.Column<DateOnly>(type: "date", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    outcome = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    completed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_capa_actions", x => x.id);
                    table.ForeignKey(
                        name: "fk_capa_actions_non_conformances_ncr_id",
                        column: x => x.ncr_id,
                        principalTable: "non_conformances",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_calibration_records_company_id",
                table: "calibration_records",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_calibration_records_gauge_id_calibration_date",
                table: "calibration_records",
                columns: new[] { "gauge_id", "calibration_date" });

            migrationBuilder.CreateIndex(
                name: "ix_capa_actions_ncr_id_line_no",
                table: "capa_actions",
                columns: new[] { "ncr_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_gauges_company_id_code",
                table: "gauges",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_inspection_characteristics_lot_id_line_no",
                table: "inspection_characteristics",
                columns: new[] { "lot_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_inspection_lots_branch_id",
                table: "inspection_lots",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_inspection_lots_company_id_idempotency_key",
                table: "inspection_lots",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_inspection_lots_company_id_number",
                table: "inspection_lots",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_inspection_lots_company_id_status",
                table: "inspection_lots",
                columns: new[] { "company_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_inspection_lots_goods_receipt_id",
                table: "inspection_lots",
                column: "goods_receipt_id");

            migrationBuilder.CreateIndex(
                name: "ix_inspection_lots_item_id",
                table: "inspection_lots",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_inspection_lots_production_order_id",
                table: "inspection_lots",
                column: "production_order_id");

            migrationBuilder.CreateIndex(
                name: "ix_inspection_plan_characteristics_company_id",
                table: "inspection_plan_characteristics",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_inspection_plan_characteristics_item_id_sequence",
                table: "inspection_plan_characteristics",
                columns: new[] { "item_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_non_conformances_branch_id",
                table: "non_conformances",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_non_conformances_company_id_number",
                table: "non_conformances",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_non_conformances_company_id_status",
                table: "non_conformances",
                columns: new[] { "company_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_non_conformances_inspection_lot_id",
                table: "non_conformances",
                column: "inspection_lot_id");

            migrationBuilder.CreateIndex(
                name: "ix_non_conformances_item_id",
                table: "non_conformances",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_non_conformances_supplier_id",
                table: "non_conformances",
                column: "supplier_id");
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION rajex_guard_inspection_lot() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'ledger_integrity: inspection lots cannot be deleted'; END IF;
                    IF OLD.status <> 'Open' AND (NEW.status <> OLD.status OR NEW.accepted_quantity <> OLD.accepted_quantity OR NEW.rejected_quantity <> OLD.rejected_quantity
                        OR NEW.quantity <> OLD.quantity OR NEW.item_id <> OLD.item_id OR NEW.decision_note IS DISTINCT FROM OLD.decision_note) THEN
                        RAISE EXCEPTION 'ledger_integrity: the usage decision of an inspection lot is final';
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_inspection_lots_guard BEFORE UPDATE OR DELETE ON inspection_lots FOR EACH ROW EXECUTE FUNCTION rajex_guard_inspection_lot();

                CREATE OR REPLACE FUNCTION rajex_guard_inspection_characteristic() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM inspection_lots WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.lot_id ELSE NEW.lot_id END);
                    IF st IS NULL OR st = 'Open' THEN RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END; END IF;
                    RAISE EXCEPTION 'ledger_integrity: results of a decided inspection lot cannot change';
                END $$;
                CREATE TRIGGER trg_inspection_characteristics_guard BEFORE INSERT OR UPDATE OR DELETE ON inspection_characteristics
                    FOR EACH ROW EXECUTE FUNCTION rajex_guard_inspection_characteristic();

                CREATE OR REPLACE FUNCTION rajex_guard_non_conformance() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'ledger_integrity: non-conformance reports cannot be deleted; cancel them instead'; END IF;
                    IF OLD.status <> 'Open' THEN RAISE EXCEPTION 'ledger_integrity: a % non-conformance report is final', OLD.status; END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_non_conformances_guard BEFORE UPDATE OR DELETE ON non_conformances FOR EACH ROW EXECUTE FUNCTION rajex_guard_non_conformance();

                CREATE OR REPLACE FUNCTION rajex_guard_capa_action() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'ledger_integrity: CAPA actions cannot be deleted'; END IF;
                    SELECT status INTO st FROM non_conformances WHERE id = NEW.ncr_id;
                    IF st IS NOT NULL AND st <> 'Open' THEN RAISE EXCEPTION 'ledger_integrity: actions of a % non-conformance report cannot change', st; END IF;
                    IF TG_OP = 'UPDATE' AND OLD.status = 'Done' THEN RAISE EXCEPTION 'ledger_integrity: a completed CAPA action cannot change'; END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_capa_actions_guard BEFORE INSERT OR UPDATE OR DELETE ON capa_actions FOR EACH ROW EXECUTE FUNCTION rajex_guard_capa_action();

                CREATE OR REPLACE FUNCTION rajex_guard_calibration_record() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'ledger_integrity: calibration records cannot be changed or deleted';
                END $$;
                CREATE TRIGGER trg_calibration_records_guard BEFORE UPDATE OR DELETE ON calibration_records FOR EACH ROW EXECUTE FUNCTION rajex_guard_calibration_record();

                INSERT INTO role_permissions (role_id, permission)
                SELECT r.id, p.permission
                FROM roles r
                CROSS JOIN (VALUES ('quality.view'),('maintenance.view')) AS p(permission)
                WHERE r.is_system AND r.name = 'Viewer'
                ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM role_permissions rp USING roles r
                WHERE rp.role_id = r.id AND r.is_system AND r.name = 'Viewer' AND rp.permission IN ('quality.view', 'maintenance.view');
                DROP TRIGGER IF EXISTS trg_calibration_records_guard ON calibration_records;
                DROP TRIGGER IF EXISTS trg_capa_actions_guard ON capa_actions;
                DROP TRIGGER IF EXISTS trg_non_conformances_guard ON non_conformances;
                DROP TRIGGER IF EXISTS trg_inspection_characteristics_guard ON inspection_characteristics;
                DROP TRIGGER IF EXISTS trg_inspection_lots_guard ON inspection_lots;
                DROP FUNCTION IF EXISTS rajex_guard_calibration_record();
                DROP FUNCTION IF EXISTS rajex_guard_capa_action();
                DROP FUNCTION IF EXISTS rajex_guard_non_conformance();
                DROP FUNCTION IF EXISTS rajex_guard_inspection_characteristic();
                DROP FUNCTION IF EXISTS rajex_guard_inspection_lot();
                """);

            migrationBuilder.DropTable(
                name: "calibration_records");

            migrationBuilder.DropTable(
                name: "capa_actions");

            migrationBuilder.DropTable(
                name: "inspection_characteristics");

            migrationBuilder.DropTable(
                name: "inspection_plan_characteristics");

            migrationBuilder.DropTable(
                name: "gauges");

            migrationBuilder.DropTable(
                name: "non_conformances");

            migrationBuilder.DropTable(
                name: "inspection_lots");
        }
    }
}
