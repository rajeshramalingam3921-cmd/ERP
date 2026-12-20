using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P2AssetVerification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "asset_verifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    verification_date = table.Column<DateOnly>(type: "date", nullable: false),
                    location = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_by = table.Column<Guid>(type: "uuid", nullable: true),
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
                    table.PrimaryKey("pk_asset_verifications", x => x.id);
                    table.CheckConstraint("ck_asset_verifications", "(status <> 'Completed' OR (completed_at IS NOT NULL AND completed_by IS NOT NULL)) AND (status <> 'Cancelled' OR cancelled_at IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_asset_verifications_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_verifications_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "asset_verification_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    verification_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    expected_location = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    expected_custodian_id = table.Column<Guid>(type: "uuid", nullable: true),
                    net_book_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    result = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    condition = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    found_location = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    remarks = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    checked_by = table.Column<Guid>(type: "uuid", nullable: true),
                    checked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_asset_verification_lines", x => x.id);
                    table.CheckConstraint("ck_asset_verification_lines", "(result = 'Pending') = (checked_at IS NULL) AND (result = 'Found') = (condition IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_asset_verification_lines_asset_verifications_verification_id",
                        column: x => x.verification_id,
                        principalTable: "asset_verifications",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_verification_lines_fixed_assets_asset_id",
                        column: x => x.asset_id,
                        principalTable: "fixed_assets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_asset_verification_lines_asset_id",
                table: "asset_verification_lines",
                column: "asset_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_verification_lines_verification_id_asset_id",
                table: "asset_verification_lines",
                columns: new[] { "verification_id", "asset_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_asset_verification_lines_verification_id_line_no",
                table: "asset_verification_lines",
                columns: new[] { "verification_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_asset_verifications_company_id_idempotency_key",
                table: "asset_verifications",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_asset_verifications_company_id_number",
                table: "asset_verifications",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_asset_verifications_open",
                table: "asset_verifications",
                column: "branch_id",
                unique: true,
                filter: "status = 'Open'");

            // A completed or cancelled count sheet is frozen; its lines change only while it is open.
            migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION rajex_guard_asset_verification() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        RAISE EXCEPTION 'ledger_integrity: asset verifications cannot be deleted; cancel instead';
    END IF;
    IF OLD.status <> 'Open' THEN
        RAISE EXCEPTION 'ledger_integrity: asset verification % is % and cannot be changed', OLD.number, OLD.status;
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER trg_asset_verifications_guard BEFORE UPDATE OR DELETE ON asset_verifications
    FOR EACH ROW EXECUTE FUNCTION rajex_guard_asset_verification();

CREATE OR REPLACE FUNCTION rajex_guard_asset_verification_line() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE v_status text;
BEGIN
    SELECT status INTO v_status FROM asset_verifications WHERE id = COALESCE(NEW.verification_id, OLD.verification_id);
    IF TG_OP = 'DELETE' OR (TG_OP = 'UPDATE' AND (NEW.asset_id <> OLD.asset_id OR NEW.verification_id <> OLD.verification_id
        OR NEW.net_book_value <> OLD.net_book_value OR NEW.expected_location IS DISTINCT FROM OLD.expected_location)) THEN
        RAISE EXCEPTION 'ledger_integrity: asset verification lines are a snapshot and cannot be deleted or re-pointed';
    END IF;
    IF TG_OP = 'UPDATE' AND v_status IS DISTINCT FROM 'Open' THEN
        RAISE EXCEPTION 'ledger_integrity: asset verification is % and its results cannot be changed', v_status;
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER trg_asset_verification_lines_guard BEFORE UPDATE OR DELETE ON asset_verification_lines
    FOR EACH ROW EXECUTE FUNCTION rajex_guard_asset_verification_line();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DROP TRIGGER IF EXISTS trg_asset_verification_lines_guard ON asset_verification_lines;
DROP TRIGGER IF EXISTS trg_asset_verifications_guard ON asset_verifications;
DROP FUNCTION IF EXISTS rajex_guard_asset_verification_line();
DROP FUNCTION IF EXISTS rajex_guard_asset_verification();");

            migrationBuilder.DropTable(
                name: "asset_verification_lines");

            migrationBuilder.DropTable(
                name: "asset_verifications");
        }
    }
}
