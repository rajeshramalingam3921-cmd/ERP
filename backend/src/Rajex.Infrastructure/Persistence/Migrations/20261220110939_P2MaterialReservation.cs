using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P2MaterialReservation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "material_reservations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    required_date = table.Column<DateOnly>(type: "date", nullable: true),
                    requested_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    issued_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    close_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_material_reservations", x => x.id);
                    table.CheckConstraint("ck_material_reservations", "quantity >= 0 AND issued_quantity >= 0 AND requested_quantity >= 0 AND issued_quantity <= quantity AND (status = 'Open' OR closed_at IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_material_reservations_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_material_reservations_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_material_reservations_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_material_reservations_branch_id",
                table: "material_reservations",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_material_reservations_item_id",
                table: "material_reservations",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_material_reservations_open",
                table: "material_reservations",
                columns: new[] { "company_id", "branch_id", "item_id" },
                filter: "status = 'Open'");

            migrationBuilder.CreateIndex(
                name: "ix_material_reservations_source_id_item_id",
                table: "material_reservations",
                columns: new[] { "source_id", "item_id" },
                unique: true);

            migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION rajex_guard_material_reservation() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        RAISE EXCEPTION 'ledger_integrity: material reservations cannot be deleted; release them instead';
    END IF;
    IF OLD.status = 'Closed' AND NEW.status = 'Closed' THEN
        RAISE EXCEPTION 'ledger_integrity: a closed material reservation cannot be changed';
    END IF;
    IF NEW.source_id <> OLD.source_id OR NEW.item_id <> OLD.item_id OR NEW.branch_id <> OLD.branch_id OR NEW.issued_quantity < OLD.issued_quantity THEN
        RAISE EXCEPTION 'ledger_integrity: a material reservation keeps its order, item and branch, and issued quantity only grows';
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER trg_material_reservations_guard BEFORE UPDATE OR DELETE ON material_reservations
    FOR EACH ROW EXECUTE FUNCTION rajex_guard_material_reservation();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DROP TRIGGER IF EXISTS trg_material_reservations_guard ON material_reservations;
DROP FUNCTION IF EXISTS rajex_guard_material_reservation();");

            migrationBuilder.DropTable(
                name: "material_reservations");
        }
    }
}
