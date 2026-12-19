using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P5Transport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "carriers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                    phone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_carriers", x => x.id);
                    table.ForeignKey(
                        name: "fk_carriers_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "shipments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    carrier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    planned_date = table.Column<DateOnly>(type: "date", nullable: false),
                    expected_delivery_date = table.Column<DateOnly>(type: "date", nullable: false),
                    vehicle_number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    driver_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    driver_phone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    lr_number = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    freight_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    freight_terms = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    dispatched_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    delivered_on = table.Column<DateOnly>(type: "date", nullable: true),
                    pod_received_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    pod_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_shipments", x => x.id);
                    table.CheckConstraint("ck_shipments", "freight_amount >= 0 AND expected_delivery_date >= planned_date");
                    table.ForeignKey(
                        name: "fk_shipments_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_shipments_carriers_carrier_id",
                        column: x => x.carrier_id,
                        principalTable: "carriers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_shipments_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "shipment_deliveries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    shipment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    delivery_id = table.Column<Guid>(type: "uuid", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_shipment_deliveries", x => x.id);
                    table.ForeignKey(
                        name: "fk_shipment_deliveries_deliveries_delivery_id",
                        column: x => x.delivery_id,
                        principalTable: "deliveries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_shipment_deliveries_shipments_shipment_id",
                        column: x => x.shipment_id,
                        principalTable: "shipments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_carriers_company_id_code",
                table: "carriers",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_shipment_deliveries_delivery_id",
                table: "shipment_deliveries",
                column: "delivery_id",
                unique: true,
                filter: "active");

            migrationBuilder.CreateIndex(
                name: "ix_shipment_deliveries_shipment_id",
                table: "shipment_deliveries",
                column: "shipment_id");

            migrationBuilder.CreateIndex(
                name: "ix_shipments_branch_id",
                table: "shipments",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_shipments_carrier_id",
                table: "shipments",
                column: "carrier_id");

            migrationBuilder.CreateIndex(
                name: "ix_shipments_company_id_idempotency_key",
                table: "shipments",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_shipments_company_id_number",
                table: "shipments",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_shipments_company_id_status",
                table: "shipments",
                columns: new[] { "company_id", "status" });

            // Delivered and cancelled shipments are final; a moving shipment keeps its carrier, branch, number and deliveries.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION rajex_guard_shipment() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'ledger_integrity: shipments cannot be deleted; cancel them'; END IF;
                    IF OLD.status IN ('Delivered', 'Cancelled') THEN RAISE EXCEPTION 'ledger_integrity: a % shipment is final', OLD.status; END IF;
                    IF OLD.status = 'InTransit' THEN
                        IF NEW.status NOT IN ('InTransit', 'Delivered', 'Cancelled') THEN RAISE EXCEPTION 'ledger_integrity: a shipment in transit cannot return to %', NEW.status; END IF;
                        IF NEW.carrier_id <> OLD.carrier_id OR NEW.branch_id <> OLD.branch_id OR NEW.number IS DISTINCT FROM OLD.number OR NEW.planned_date <> OLD.planned_date THEN
                            RAISE EXCEPTION 'ledger_integrity: a shipment in transit keeps its carrier, branch, number and date';
                        END IF;
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_shipments_guard BEFORE UPDATE OR DELETE ON shipments FOR EACH ROW EXECUTE FUNCTION rajex_guard_shipment();

                CREATE OR REPLACE FUNCTION rajex_guard_shipment_delivery() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM shipments WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.shipment_id ELSE NEW.shipment_id END);
                    IF TG_OP = 'UPDATE' THEN
                        IF NEW.delivery_id <> OLD.delivery_id OR NEW.shipment_id <> OLD.shipment_id OR (NEW.active AND NOT OLD.active) THEN
                            RAISE EXCEPTION 'ledger_integrity: a shipment line can only be released';
                        END IF;
                        RETURN NEW;
                    END IF;
                    IF st IS NOT NULL AND st <> 'Planned' THEN RAISE EXCEPTION 'ledger_integrity: deliveries of a % shipment cannot change', st; END IF;
                    RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END;
                END $$;
                CREATE TRIGGER trg_shipment_deliveries_guard BEFORE INSERT OR UPDATE OR DELETE ON shipment_deliveries FOR EACH ROW EXECUTE FUNCTION rajex_guard_shipment_delivery();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_shipment_deliveries_guard ON shipment_deliveries;
                DROP FUNCTION IF EXISTS rajex_guard_shipment_delivery();
                DROP TRIGGER IF EXISTS trg_shipments_guard ON shipments;
                DROP FUNCTION IF EXISTS rajex_guard_shipment();
                """);

            migrationBuilder.DropTable(
                name: "shipment_deliveries");

            migrationBuilder.DropTable(
                name: "shipments");

            migrationBuilder.DropTable(
                name: "carriers");
        }
    }
}
