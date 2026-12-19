using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P4ShopFloor : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "work_centres",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    cost_rate_per_hour = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    capacity_hours_per_day = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_work_centres", x => x.id);
                    table.CheckConstraint("ck_work_centres", "cost_rate_per_hour >= 0 AND capacity_hours_per_day > 0 AND capacity_hours_per_day <= 24");
                    table.ForeignKey(
                        name: "fk_work_centres_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_work_centres_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "routing_operations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bom_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    work_centre_id = table.Column<Guid>(type: "uuid", nullable: false),
                    description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    setup_minutes = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    run_minutes_per_unit = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_routing_operations", x => x.id);
                    table.CheckConstraint("ck_routing_operations", "sequence > 0 AND setup_minutes >= 0 AND run_minutes_per_unit >= 0");
                    table.ForeignKey(
                        name: "fk_routing_operations_boms_bom_id",
                        column: x => x.bom_id,
                        principalTable: "boms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_routing_operations_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_routing_operations_work_centres_work_centre_id",
                        column: x => x.work_centre_id,
                        principalTable: "work_centres",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "production_confirmations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    production_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    routing_operation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    operation_sequence = table.Column<int>(type: "integer", nullable: true),
                    work_centre_id = table.Column<Guid>(type: "uuid", nullable: false),
                    confirmation_date = table.Column<DateOnly>(type: "date", nullable: false),
                    shift = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    @operator = table.Column<string>(name: "operator", type: "character varying(100)", maxLength: 100, nullable: true),
                    good_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    scrap_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    rework_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    setup_minutes = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    run_minutes = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    downtime_minutes = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    downtime_reason = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    is_cancelled = table.Column<bool>(type: "boolean", nullable: false),
                    cancel_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_production_confirmations", x => x.id);
                    table.CheckConstraint("ck_production_confirmations", "good_quantity >= 0 AND scrap_quantity >= 0 AND rework_quantity >= 0 AND setup_minutes >= 0 AND run_minutes >= 0 AND downtime_minutes >= 0 AND (downtime_minutes = 0 OR downtime_reason IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_production_confirmations_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_production_confirmations_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_production_confirmations_production_orders_production_order",
                        column: x => x.production_order_id,
                        principalTable: "production_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_production_confirmations_routing_operations_routing_operati",
                        column: x => x.routing_operation_id,
                        principalTable: "routing_operations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_production_confirmations_work_centres_work_centre_id",
                        column: x => x.work_centre_id,
                        principalTable: "work_centres",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_production_confirmations_branch_id",
                table: "production_confirmations",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_production_confirmations_company_id_idempotency_key",
                table: "production_confirmations",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_production_confirmations_company_id_work_centre_id_confirma",
                table: "production_confirmations",
                columns: new[] { "company_id", "work_centre_id", "confirmation_date" });

            migrationBuilder.CreateIndex(
                name: "ix_production_confirmations_production_order_id",
                table: "production_confirmations",
                column: "production_order_id");

            migrationBuilder.CreateIndex(
                name: "ix_production_confirmations_routing_operation_id",
                table: "production_confirmations",
                column: "routing_operation_id");

            migrationBuilder.CreateIndex(
                name: "ix_production_confirmations_work_centre_id",
                table: "production_confirmations",
                column: "work_centre_id");

            migrationBuilder.CreateIndex(
                name: "ix_routing_operations_bom_id_sequence",
                table: "routing_operations",
                columns: new[] { "bom_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_routing_operations_company_id",
                table: "routing_operations",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_routing_operations_work_centre_id",
                table: "routing_operations",
                column: "work_centre_id");

            migrationBuilder.CreateIndex(
                name: "ix_work_centres_branch_id",
                table: "work_centres",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_work_centres_company_id_code",
                table: "work_centres",
                columns: new[] { "company_id", "code" },
                unique: true);
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION rajex_guard_production_confirmation() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'ledger_integrity: production confirmations cannot be deleted; cancel them instead'; END IF;
                    IF OLD.is_cancelled AND NOT NEW.is_cancelled THEN RAISE EXCEPTION 'ledger_integrity: a cancelled confirmation cannot be restored'; END IF;
                    IF NEW.production_order_id <> OLD.production_order_id OR NEW.work_centre_id <> OLD.work_centre_id OR NEW.confirmation_date <> OLD.confirmation_date
                       OR NEW.good_quantity <> OLD.good_quantity OR NEW.scrap_quantity <> OLD.scrap_quantity OR NEW.rework_quantity <> OLD.rework_quantity
                       OR NEW.setup_minutes <> OLD.setup_minutes OR NEW.run_minutes <> OLD.run_minutes OR NEW.downtime_minutes <> OLD.downtime_minutes
                       OR NEW.downtime_reason IS DISTINCT FROM OLD.downtime_reason OR NEW.operation_sequence IS DISTINCT FROM OLD.operation_sequence THEN
                        RAISE EXCEPTION 'ledger_integrity: production confirmations are immutable; cancel and re-enter instead';
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_production_confirmations_guard BEFORE UPDATE OR DELETE ON production_confirmations
                    FOR EACH ROW EXECUTE FUNCTION rajex_guard_production_confirmation();

                INSERT INTO role_permissions (role_id, permission)
                SELECT r.id, p.permission
                FROM roles r
                CROSS JOIN (VALUES ('shopfloor.manage'),('quality.view'),('quality.manage'),('maintenance.view'),('maintenance.manage')) AS p(permission)
                WHERE r.is_system AND r.name = 'Administrator'
                ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM role_permissions WHERE permission IN ('shopfloor.manage','quality.view','quality.manage','maintenance.view','maintenance.manage');
                DROP TRIGGER IF EXISTS trg_production_confirmations_guard ON production_confirmations;
                DROP FUNCTION IF EXISTS rajex_guard_production_confirmation();
                """);

            migrationBuilder.DropTable(
                name: "production_confirmations");

            migrationBuilder.DropTable(
                name: "routing_operations");

            migrationBuilder.DropTable(
                name: "work_centres");
        }
    }
}
