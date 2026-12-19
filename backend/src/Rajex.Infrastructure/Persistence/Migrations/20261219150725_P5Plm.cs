using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P5Plm : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "change_controlled",
                table: "boms",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "revision",
                table: "boms",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateTable(
                name: "engineering_changes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    bom_id = table.Column<Guid>(type: "uuid", nullable: false),
                    base_revision = table.Column<int>(type: "integer", nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    priority = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    effective_date = table.Column<DateOnly>(type: "date", nullable: false),
                    proposed_output_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    submitted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decision_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    implemented_by = table.Column<Guid>(type: "uuid", nullable: true),
                    implemented_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    resulting_revision = table.Column<int>(type: "integer", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_engineering_changes", x => x.id);
                    table.CheckConstraint("ck_engineering_changes_output", "proposed_output_quantity > 0");
                    table.ForeignKey(
                        name: "fk_engineering_changes_boms_bom_id",
                        column: x => x.bom_id,
                        principalTable: "boms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_engineering_changes_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_engineering_changes_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "bom_revisions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bom_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    output_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    superseded_by = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    engineering_change_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bom_revisions", x => x.id);
                    table.ForeignKey(
                        name: "fk_bom_revisions_boms_bom_id",
                        column: x => x.bom_id,
                        principalTable: "boms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bom_revisions_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bom_revisions_engineering_changes_engineering_change_id",
                        column: x => x.engineering_change_id,
                        principalTable: "engineering_changes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "engineering_change_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    engineering_change_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    component_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    scrap_percent = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false),
                    notes = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_engineering_change_lines", x => x.id);
                    table.CheckConstraint("ck_engineering_change_lines", "quantity > 0 AND scrap_percent >= 0 AND scrap_percent < 100");
                    table.ForeignKey(
                        name: "fk_engineering_change_lines_engineering_changes_engineering_ch",
                        column: x => x.engineering_change_id,
                        principalTable: "engineering_changes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_engineering_change_lines_items_component_item_id",
                        column: x => x.component_item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "bom_revision_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    bom_revision_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    component_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    scrap_percent = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bom_revision_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_bom_revision_lines_bom_revisions_bom_revision_id",
                        column: x => x.bom_revision_id,
                        principalTable: "bom_revisions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bom_revision_lines_items_component_item_id",
                        column: x => x.component_item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_bom_revision_lines_bom_revision_id",
                table: "bom_revision_lines",
                column: "bom_revision_id");

            migrationBuilder.CreateIndex(
                name: "ix_bom_revision_lines_component_item_id",
                table: "bom_revision_lines",
                column: "component_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_bom_revisions_bom_id_revision",
                table: "bom_revisions",
                columns: new[] { "bom_id", "revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bom_revisions_company_id",
                table: "bom_revisions",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_bom_revisions_engineering_change_id",
                table: "bom_revisions",
                column: "engineering_change_id");

            migrationBuilder.CreateIndex(
                name: "ix_engineering_change_lines_component_item_id",
                table: "engineering_change_lines",
                column: "component_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_engineering_change_lines_engineering_change_id",
                table: "engineering_change_lines",
                column: "engineering_change_id");

            migrationBuilder.CreateIndex(
                name: "ix_engineering_changes_bom_id_status",
                table: "engineering_changes",
                columns: new[] { "bom_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_engineering_changes_branch_id",
                table: "engineering_changes",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_engineering_changes_company_id_number",
                table: "engineering_changes",
                columns: new[] { "company_id", "number" },
                unique: true);

            // BOM revisions are history; decided engineering changes are final; proposals change only in Draft. Admins get the new permissions.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION rajex_guard_bom_revision() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN RAISE EXCEPTION 'ledger_integrity: BOM revisions cannot be changed or deleted'; END $$;
                CREATE TRIGGER trg_bom_revisions_guard BEFORE UPDATE OR DELETE ON bom_revisions FOR EACH ROW EXECUTE FUNCTION rajex_guard_bom_revision();
                CREATE TRIGGER trg_bom_revision_lines_guard BEFORE UPDATE OR DELETE ON bom_revision_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_bom_revision();

                CREATE OR REPLACE FUNCTION rajex_guard_engineering_change() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'ledger_integrity: engineering changes cannot be deleted; cancel them'; END IF;
                    IF OLD.status IN ('Implemented', 'Rejected', 'Cancelled') THEN RAISE EXCEPTION 'ledger_integrity: a % engineering change is final', OLD.status; END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_engineering_changes_guard BEFORE UPDATE OR DELETE ON engineering_changes FOR EACH ROW EXECUTE FUNCTION rajex_guard_engineering_change();

                CREATE OR REPLACE FUNCTION rajex_guard_engineering_change_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM engineering_changes WHERE id = COALESCE(NEW.engineering_change_id, OLD.engineering_change_id);
                    IF st IS NOT NULL AND st <> 'Draft' THEN RAISE EXCEPTION 'ledger_integrity: the proposal of a % engineering change cannot change', st; END IF;
                    IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_engineering_change_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON engineering_change_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_engineering_change_line();

                INSERT INTO role_permissions (role_id, permission)
                SELECT r.id, p.permission FROM roles r CROSS JOIN (VALUES ('plm.manage'), ('plm.approve')) AS p(permission)
                WHERE r.is_system AND r.name = 'Administrator' ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM role_permissions WHERE permission IN ('plm.manage', 'plm.approve');
                DROP TRIGGER IF EXISTS trg_engineering_change_lines_guard ON engineering_change_lines;
                DROP TRIGGER IF EXISTS trg_engineering_changes_guard ON engineering_changes;
                DROP TRIGGER IF EXISTS trg_bom_revision_lines_guard ON bom_revision_lines;
                DROP TRIGGER IF EXISTS trg_bom_revisions_guard ON bom_revisions;
                DROP FUNCTION IF EXISTS rajex_guard_engineering_change_line();
                DROP FUNCTION IF EXISTS rajex_guard_engineering_change();
                DROP FUNCTION IF EXISTS rajex_guard_bom_revision();
                """);

            migrationBuilder.DropTable(
                name: "bom_revision_lines");

            migrationBuilder.DropTable(
                name: "engineering_change_lines");

            migrationBuilder.DropTable(
                name: "bom_revisions");

            migrationBuilder.DropTable(
                name: "engineering_changes");

            migrationBuilder.DropColumn(
                name: "change_controlled",
                table: "boms");

            migrationBuilder.DropColumn(
                name: "revision",
                table: "boms");
        }
    }
}
