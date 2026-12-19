using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P3CycleCounting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "cycle_count_plans",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    days_a = table.Column<int>(type: "integer", nullable: false),
                    days_b = table.Column<int>(type: "integer", nullable: false),
                    days_c = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cycle_count_plans", x => x.id);
                    table.CheckConstraint("ck_cycle_count_plans_days", "days_a BETWEEN 1 AND 3650 AND days_b BETWEEN days_a AND 3650 AND days_c BETWEEN days_b AND 3650");
                    table.ForeignKey(
                        name: "fk_cycle_count_plans_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cycle_count_plans_warehouses_warehouse_id",
                        column: x => x.warehouse_id,
                        principalTable: "warehouses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cycle_counts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    count_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    blind = table.Column<bool>(type: "boolean", nullable: false),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    adjustment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cycle_counts", x => x.id);
                    table.ForeignKey(
                        name: "fk_cycle_counts_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cycle_counts_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cycle_counts_stock_adjustments_adjustment_id",
                        column: x => x.adjustment_id,
                        principalTable: "stock_adjustments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cycle_counts_warehouses_warehouse_id",
                        column: x => x.warehouse_id,
                        principalTable: "warehouses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cycle_count_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    count_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    abc_class = table.Column<string>(type: "character varying(1)", maxLength: 1, nullable: false),
                    book_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    counted_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                    unit_cost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    note = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cycle_count_lines", x => x.id);
                    table.CheckConstraint("ck_cycle_count_lines", "(counted_quantity IS NULL OR counted_quantity >= 0) AND (unit_cost IS NULL OR unit_cost >= 0)");
                    table.ForeignKey(
                        name: "fk_cycle_count_lines_cycle_counts_count_id",
                        column: x => x.count_id,
                        principalTable: "cycle_counts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_cycle_count_lines_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_cycle_count_lines_count_id_item_id",
                table: "cycle_count_lines",
                columns: new[] { "count_id", "item_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cycle_count_lines_count_id_line_no",
                table: "cycle_count_lines",
                columns: new[] { "count_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cycle_count_lines_item_id",
                table: "cycle_count_lines",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_cycle_count_plans_company_id_warehouse_id",
                table: "cycle_count_plans",
                columns: new[] { "company_id", "warehouse_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cycle_count_plans_warehouse_id",
                table: "cycle_count_plans",
                column: "warehouse_id");

            migrationBuilder.CreateIndex(
                name: "ix_cycle_counts_adjustment_id",
                table: "cycle_counts",
                column: "adjustment_id");

            migrationBuilder.CreateIndex(
                name: "ix_cycle_counts_branch_id",
                table: "cycle_counts",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_cycle_counts_company_id_idempotency_key",
                table: "cycle_counts",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cycle_counts_company_id_number",
                table: "cycle_counts",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cycle_counts_company_id_warehouse_id_status",
                table: "cycle_counts",
                columns: new[] { "company_id", "warehouse_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_cycle_counts_warehouse_id",
                table: "cycle_counts",
                column: "warehouse_id");
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION rajex_guard_cycle_count() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        RAISE EXCEPTION 'ledger_integrity: cycle counts cannot be deleted; cancel them instead';
                    END IF;
                    IF OLD.status <> 'Open' AND (NEW.status <> OLD.status OR NEW.adjustment_id IS DISTINCT FROM OLD.adjustment_id
                        OR NEW.count_date <> OLD.count_date OR NEW.warehouse_id <> OLD.warehouse_id) THEN
                        RAISE EXCEPTION 'ledger_integrity: a % cycle count is immutable', OLD.status;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_cycle_count_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM cycle_counts WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.count_id ELSE NEW.count_id END);
                    IF st IS NULL OR st = 'Open' THEN
                        IF TG_OP = 'UPDATE' AND (NEW.item_id <> OLD.item_id OR NEW.book_quantity <> OLD.book_quantity) THEN
                            RAISE EXCEPTION 'ledger_integrity: the item and book quantity of a count line are fixed when the sheet is made';
                        END IF;
                        RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END;
                    END IF;
                    RAISE EXCEPTION 'ledger_integrity: lines of a % cycle count cannot change', st;
                END $$;

                CREATE TRIGGER trg_cycle_counts_guard BEFORE UPDATE OR DELETE ON cycle_counts FOR EACH ROW EXECUTE FUNCTION rajex_guard_cycle_count();
                CREATE TRIGGER trg_cycle_count_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON cycle_count_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_cycle_count_line();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_cycle_count_lines_guard ON cycle_count_lines;
                DROP TRIGGER IF EXISTS trg_cycle_counts_guard ON cycle_counts;
                DROP FUNCTION IF EXISTS rajex_guard_cycle_count_line();
                DROP FUNCTION IF EXISTS rajex_guard_cycle_count();
                """);

            migrationBuilder.DropTable(
                name: "cycle_count_lines");

            migrationBuilder.DropTable(
                name: "cycle_count_plans");

            migrationBuilder.DropTable(
                name: "cycle_counts");
        }
    }
}
