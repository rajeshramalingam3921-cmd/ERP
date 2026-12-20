using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P2PickPack : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "delivery_packages",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    delivery_id = table.Column<Guid>(type: "uuid", nullable: false),
                    package_no = table.Column<int>(type: "integer", nullable: false),
                    package_type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    gross_weight_kg = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    net_weight_kg = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                    dimensions = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    marks = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_delivery_packages", x => x.id);
                    table.CheckConstraint("ck_delivery_packages", "package_no > 0 AND length(btrim(package_type)) > 0 AND gross_weight_kg > 0 AND (net_weight_kg IS NULL OR (net_weight_kg > 0 AND net_weight_kg <= gross_weight_kg))");
                    table.ForeignKey(
                        name: "fk_delivery_packages_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_delivery_packages_deliveries_delivery_id",
                        column: x => x.delivery_id,
                        principalTable: "deliveries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pick_lists",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    delivery_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    picked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    picked_by = table.Column<Guid>(type: "uuid", nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancelled_by = table.Column<Guid>(type: "uuid", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pick_lists", x => x.id);
                    table.CheckConstraint("ck_pick_lists", "(status <> 'Picked' OR (picked_at IS NOT NULL AND picked_by IS NOT NULL)) AND (status <> 'Cancelled' OR cancelled_at IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_pick_lists_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pick_lists_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pick_lists_deliveries_delivery_id",
                        column: x => x.delivery_id,
                        principalTable: "deliveries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pick_lists_warehouses_warehouse_id",
                        column: x => x.warehouse_id,
                        principalTable: "warehouses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "delivery_package_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    package_id = table.Column<Guid>(type: "uuid", nullable: false),
                    delivery_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_delivery_package_lines", x => x.id);
                    table.CheckConstraint("ck_delivery_package_lines", "quantity > 0");
                    table.ForeignKey(
                        name: "fk_delivery_package_lines_delivery_lines_delivery_line_id",
                        column: x => x.delivery_line_id,
                        principalTable: "delivery_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_delivery_package_lines_delivery_packages_package_id",
                        column: x => x.package_id,
                        principalTable: "delivery_packages",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "pick_list_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pick_list_id = table.Column<Guid>(type: "uuid", nullable: false),
                    delivery_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bin_id = table.Column<Guid>(type: "uuid", nullable: true),
                    batch_no = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    required_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    picked_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pick_list_lines", x => x.id);
                    table.CheckConstraint("ck_pick_list_lines", "required_quantity > 0 AND picked_quantity >= 0 AND picked_quantity <= required_quantity");
                    table.ForeignKey(
                        name: "fk_pick_list_lines_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pick_list_lines_pick_lists_pick_list_id",
                        column: x => x.pick_list_id,
                        principalTable: "pick_lists",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pick_list_lines_warehouse_bins_bin_id",
                        column: x => x.bin_id,
                        principalTable: "warehouse_bins",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_delivery_package_lines_delivery_line_id",
                table: "delivery_package_lines",
                column: "delivery_line_id");

            migrationBuilder.CreateIndex(
                name: "ix_delivery_package_lines_package_id_delivery_line_id",
                table: "delivery_package_lines",
                columns: new[] { "package_id", "delivery_line_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_delivery_packages_company_id",
                table: "delivery_packages",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_delivery_packages_delivery_id_package_no",
                table: "delivery_packages",
                columns: new[] { "delivery_id", "package_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pick_list_lines_bin_id",
                table: "pick_list_lines",
                column: "bin_id");

            migrationBuilder.CreateIndex(
                name: "ix_pick_list_lines_delivery_line_id",
                table: "pick_list_lines",
                column: "delivery_line_id");

            migrationBuilder.CreateIndex(
                name: "ix_pick_list_lines_item_id",
                table: "pick_list_lines",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_pick_list_lines_pick_list_id_line_no",
                table: "pick_list_lines",
                columns: new[] { "pick_list_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pick_lists_branch_id",
                table: "pick_lists",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_pick_lists_company_id_idempotency_key",
                table: "pick_lists",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_pick_lists_company_id_number",
                table: "pick_lists",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pick_lists_warehouse_id",
                table: "pick_lists",
                column: "warehouse_id");

            migrationBuilder.CreateIndex(
                name: "ux_pick_lists_live",
                table: "pick_lists",
                column: "delivery_id",
                unique: true,
                filter: "status <> 'Cancelled'");

            // Pick lists are never deleted; picked lines cannot change and a cancelled pick list is final. Packages change only while the
            // delivery is a draft, so a dispatched challan's packing list stays as it was shipped.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION rajex_guard_pick_list() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        RAISE EXCEPTION 'ledger_integrity: pick lists cannot be deleted; cancel them';
                    END IF;
                    IF NEW.delivery_id <> OLD.delivery_id OR NEW.warehouse_id <> OLD.warehouse_id OR NEW.number <> OLD.number
                       OR NEW.company_id <> OLD.company_id OR NEW.branch_id <> OLD.branch_id THEN
                        RAISE EXCEPTION 'ledger_integrity: a pick list cannot be moved or renumbered';
                    END IF;
                    IF OLD.status = 'Cancelled' AND (NEW.status <> 'Cancelled' OR NEW.cancel_reason IS DISTINCT FROM OLD.cancel_reason) THEN
                        RAISE EXCEPTION 'ledger_integrity: a cancelled pick list is final';
                    END IF;
                    IF OLD.status = 'Picked' AND NEW.status NOT IN ('Picked', 'Cancelled') THEN
                        RAISE EXCEPTION 'ledger_integrity: a picked pick list can only be cancelled';
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_pick_lists_guard BEFORE UPDATE OR DELETE ON pick_lists
                    FOR EACH ROW EXECUTE FUNCTION rajex_guard_pick_list();

                CREATE OR REPLACE FUNCTION rajex_guard_pick_list_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE s text;
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        RAISE EXCEPTION 'ledger_integrity: pick list lines cannot be deleted';
                    END IF;
                    SELECT status INTO s FROM pick_lists WHERE id = NEW.pick_list_id;
                    IF s IS DISTINCT FROM 'Open' THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of a % pick list cannot change', coalesce(s, 'missing');
                    END IF;
                    IF TG_OP = 'UPDATE' AND (NEW.pick_list_id <> OLD.pick_list_id OR NEW.delivery_line_id <> OLD.delivery_line_id
                       OR NEW.item_id <> OLD.item_id OR NEW.required_quantity <> OLD.required_quantity OR NEW.line_no <> OLD.line_no) THEN
                        RAISE EXCEPTION 'ledger_integrity: only the bin and the quantity picked can change on a pick list line';
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_pick_list_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON pick_list_lines
                    FOR EACH ROW EXECUTE FUNCTION rajex_guard_pick_list_line();

                CREATE OR REPLACE FUNCTION rajex_guard_delivery_package() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE s text; did uuid;
                BEGIN
                    IF TG_TABLE_NAME = 'delivery_packages' THEN
                        did := CASE WHEN TG_OP = 'DELETE' THEN OLD.delivery_id ELSE NEW.delivery_id END;
                        IF TG_OP = 'UPDATE' AND NEW.delivery_id <> OLD.delivery_id THEN
                            RAISE EXCEPTION 'ledger_integrity: a package cannot move to another delivery';
                        END IF;
                    ELSE
                        SELECT delivery_id INTO did FROM delivery_packages
                            WHERE id = CASE WHEN TG_OP = 'DELETE' THEN OLD.package_id ELSE NEW.package_id END;
                        -- A cascade from a package delete: the package row (already checked) is gone.
                        IF did IS NULL AND TG_OP = 'DELETE' THEN RETURN OLD; END IF;
                    END IF;
                    SELECT status INTO s FROM deliveries WHERE id = did;
                    IF s IS DISTINCT FROM 'Draft' THEN
                        RAISE EXCEPTION 'ledger_integrity: packages of a % delivery cannot change', coalesce(s, 'missing');
                    END IF;
                    RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END;
                END $$;
                CREATE TRIGGER trg_delivery_packages_guard BEFORE INSERT OR UPDATE OR DELETE ON delivery_packages
                    FOR EACH ROW EXECUTE FUNCTION rajex_guard_delivery_package();
                CREATE TRIGGER trg_delivery_package_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON delivery_package_lines
                    FOR EACH ROW EXECUTE FUNCTION rajex_guard_delivery_package();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_delivery_package_lines_guard ON delivery_package_lines;
                DROP TRIGGER IF EXISTS trg_delivery_packages_guard ON delivery_packages;
                DROP TRIGGER IF EXISTS trg_pick_list_lines_guard ON pick_list_lines;
                DROP TRIGGER IF EXISTS trg_pick_lists_guard ON pick_lists;
                DROP FUNCTION IF EXISTS rajex_guard_delivery_package();
                DROP FUNCTION IF EXISTS rajex_guard_pick_list_line();
                DROP FUNCTION IF EXISTS rajex_guard_pick_list();
                """);
            migrationBuilder.DropTable(
                name: "delivery_package_lines");

            migrationBuilder.DropTable(
                name: "pick_list_lines");

            migrationBuilder.DropTable(
                name: "delivery_packages");

            migrationBuilder.DropTable(
                name: "pick_lists");
        }
    }
}
