using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P2StandardCost : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "standard_costs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bom_id = table.Column<Guid>(type: "uuid", nullable: true),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    lot_size = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    material_cost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    conversion_cost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    overhead_cost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    total_cost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    released_by = table.Column<Guid>(type: "uuid", nullable: true),
                    released_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_standard_costs", x => x.id);
                    table.CheckConstraint("ck_standard_costs", "lot_size > 0 AND material_cost >= 0 AND conversion_cost >= 0 AND overhead_cost >= 0 AND total_cost >= 0 AND (status <> 'Released' OR (released_at IS NOT NULL AND released_by IS NOT NULL))");
                    table.ForeignKey(
                        name: "fk_standard_costs_boms_bom_id",
                        column: x => x.bom_id,
                        principalTable: "boms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_standard_costs_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_standard_costs_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "standard_cost_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    standard_cost_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    component_item_id = table.Column<Guid>(type: "uuid", nullable: true),
                    work_centre_id = table.Column<Guid>(type: "uuid", nullable: true),
                    description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    unit_cost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    cost_source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_standard_cost_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_standard_cost_lines_items_component_item_id",
                        column: x => x.component_item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_standard_cost_lines_standard_costs_standard_cost_id",
                        column: x => x.standard_cost_id,
                        principalTable: "standard_costs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_standard_cost_lines_work_centres_work_centre_id",
                        column: x => x.work_centre_id,
                        principalTable: "work_centres",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_standard_cost_lines_component_item_id",
                table: "standard_cost_lines",
                column: "component_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_standard_cost_lines_standard_cost_id_line_no",
                table: "standard_cost_lines",
                columns: new[] { "standard_cost_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_standard_cost_lines_work_centre_id",
                table: "standard_cost_lines",
                column: "work_centre_id");

            migrationBuilder.CreateIndex(
                name: "ix_standard_costs_bom_id",
                table: "standard_costs",
                column: "bom_id");

            migrationBuilder.CreateIndex(
                name: "ix_standard_costs_company_id_item_id_effective_from",
                table: "standard_costs",
                columns: new[] { "company_id", "item_id", "effective_from" });

            migrationBuilder.CreateIndex(
                name: "ux_standard_costs_released",
                table: "standard_costs",
                columns: new[] { "item_id", "effective_from" },
                unique: true,
                filter: "status = 'Released'");

            // Only a draft can change; a released or cancelled standard is frozen, and lines change only while the standard is a draft.
            migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION rajex_guard_standard_cost() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        RAISE EXCEPTION 'ledger_integrity: standard costs cannot be deleted; cancel a draft instead';
    END IF;
    IF OLD.status <> 'Draft' THEN
        RAISE EXCEPTION 'ledger_integrity: standard cost is % and cannot be changed', OLD.status;
    END IF;
    IF NEW.item_id <> OLD.item_id OR NEW.company_id <> OLD.company_id THEN
        RAISE EXCEPTION 'ledger_integrity: a standard cost cannot be moved to another item';
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER trg_standard_costs_guard BEFORE UPDATE OR DELETE ON standard_costs
    FOR EACH ROW EXECUTE FUNCTION rajex_guard_standard_cost();

CREATE OR REPLACE FUNCTION rajex_guard_standard_cost_line() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE v_status text;
BEGIN
    SELECT status INTO v_status FROM standard_costs WHERE id = COALESCE(NEW.standard_cost_id, OLD.standard_cost_id);
    IF v_status IS DISTINCT FROM 'Draft' THEN
        RAISE EXCEPTION 'ledger_integrity: standard cost is % and its lines cannot be changed', v_status;
    END IF;
    RETURN COALESCE(NEW, OLD);
END $$;
CREATE TRIGGER trg_standard_cost_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON standard_cost_lines
    FOR EACH ROW EXECUTE FUNCTION rajex_guard_standard_cost_line();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DROP TRIGGER IF EXISTS trg_standard_cost_lines_guard ON standard_cost_lines;
DROP TRIGGER IF EXISTS trg_standard_costs_guard ON standard_costs;
DROP FUNCTION IF EXISTS rajex_guard_standard_cost_line();
DROP FUNCTION IF EXISTS rajex_guard_standard_cost();");

            migrationBuilder.DropTable(
                name: "standard_cost_lines");

            migrationBuilder.DropTable(
                name: "standard_costs");
        }
    }
}
