using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TaxConfiguration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "deductee_type",
                table: "suppliers",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Other");

            migrationBuilder.AddColumn<string>(
                name: "gst_treatment",
                table: "suppliers",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Unregistered");

            migrationBuilder.AddColumn<Guid>(
                name: "tds_section_id",
                table: "suppliers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "gst_treatment",
                table: "customers",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Unregistered");

            migrationBuilder.AddColumn<decimal>(
                name: "b2cl_threshold",
                table: "companies",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "enforce_gst_rates",
                table: "companies",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "lut_number",
                table: "companies",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "lut_valid_from",
                table: "companies",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "lut_valid_to",
                table: "companies",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "min_hsn_digits",
                table: "companies",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "tds_round_to_rupee",
                table: "companies",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.CreateTable(
                name: "gst_rate_slabs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rate = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    effective_to = table.Column<DateOnly>(type: "date", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_gst_rate_slabs", x => x.id);
                    table.CheckConstraint("ck_gst_rate_slabs", "rate BETWEEN 0 AND 100 AND (effective_to IS NULL OR effective_to >= effective_from)");
                    table.ForeignKey(
                        name: "fk_gst_rate_slabs_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tds_challans",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    challan_date = table.Column<DateOnly>(type: "date", nullable: false),
                    paid_from_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    period_month = table.Column<DateOnly>(type: "date", nullable: false),
                    bsr_code = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: true),
                    challan_serial = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    submitted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tds_challans", x => x.id);
                    table.CheckConstraint("ck_tds_challans", "amount > 0 AND extract(day from period_month) = 1");
                    table.ForeignKey(
                        name: "fk_tds_challans_accounts_paid_from_account_id",
                        column: x => x.paid_from_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_tds_challans_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_tds_challans_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_tds_challans_journals_journal_id",
                        column: x => x.journal_id,
                        principalTable: "journals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tds_sections",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    threshold_mode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    payable_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tds_sections", x => x.id);
                    table.ForeignKey(
                        name: "fk_tds_sections_accounts_payable_account_id",
                        column: x => x.payable_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_tds_sections_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tds_challan_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    challan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    tds_section_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tds_challan_lines", x => x.id);
                    table.CheckConstraint("ck_tds_challan_lines", "amount > 0");
                    table.ForeignKey(
                        name: "fk_tds_challan_lines_tds_challans_challan_id",
                        column: x => x.challan_id,
                        principalTable: "tds_challans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_tds_challan_lines_tds_sections_tds_section_id",
                        column: x => x.tds_section_id,
                        principalTable: "tds_sections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tds_section_rates",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tds_section_id = table.Column<Guid>(type: "uuid", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    effective_to = table.Column<DateOnly>(type: "date", nullable: true),
                    rate_individual = table.Column<decimal>(type: "numeric(6,3)", precision: 6, scale: 3, nullable: false),
                    rate_other = table.Column<decimal>(type: "numeric(6,3)", precision: 6, scale: 3, nullable: false),
                    rate_no_pan = table.Column<decimal>(type: "numeric(6,3)", precision: 6, scale: 3, nullable: false),
                    single_threshold = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    aggregate_threshold = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tds_section_rates", x => x.id);
                    table.CheckConstraint("ck_tds_section_rates", "rate_individual BETWEEN 0 AND 100 AND rate_other BETWEEN 0 AND 100 AND rate_no_pan BETWEEN 0 AND 100 AND (single_threshold IS NULL OR single_threshold >= 0) AND (aggregate_threshold IS NULL OR aggregate_threshold >= 0) AND (effective_to IS NULL OR effective_to >= effective_from)");
                    table.ForeignKey(
                        name: "fk_tds_section_rates_tds_sections_tds_section_id",
                        column: x => x.tds_section_id,
                        principalTable: "tds_sections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_suppliers_tds_section_id",
                table: "suppliers",
                column: "tds_section_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_companies_b2cl",
                table: "companies",
                sql: "b2cl_threshold IS NULL OR b2cl_threshold > 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_companies_hsn_digits",
                table: "companies",
                sql: "min_hsn_digits IN (0, 4, 6, 8)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_companies_lut",
                table: "companies",
                sql: "lut_number IS NULL OR (lut_valid_from IS NOT NULL AND lut_valid_to IS NOT NULL AND lut_valid_to >= lut_valid_from)");

            migrationBuilder.CreateIndex(
                name: "ix_gst_rate_slabs_company_id_rate_effective_from",
                table: "gst_rate_slabs",
                columns: new[] { "company_id", "rate", "effective_from" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_tds_challan_lines_challan_id_line_no",
                table: "tds_challan_lines",
                columns: new[] { "challan_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_tds_challan_lines_tds_section_id",
                table: "tds_challan_lines",
                column: "tds_section_id");

            migrationBuilder.CreateIndex(
                name: "ix_tds_challans_branch_id",
                table: "tds_challans",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_tds_challans_company_id_idempotency_key",
                table: "tds_challans",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_tds_challans_company_id_number",
                table: "tds_challans",
                columns: new[] { "company_id", "number" },
                unique: true,
                filter: "number IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_tds_challans_journal_id",
                table: "tds_challans",
                column: "journal_id");

            migrationBuilder.CreateIndex(
                name: "ix_tds_challans_paid_from_account_id",
                table: "tds_challans",
                column: "paid_from_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_tds_section_rates_tds_section_id_effective_from",
                table: "tds_section_rates",
                columns: new[] { "tds_section_id", "effective_from" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_tds_sections_company_id_code",
                table: "tds_sections",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_tds_sections_payable_account_id",
                table: "tds_sections",
                column: "payable_account_id");

            migrationBuilder.AddForeignKey(
                name: "fk_suppliers_tds_sections_tds_section_id",
                table: "suppliers",
                column: "tds_section_id",
                principalTable: "tds_sections",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Existing parties: a GSTIN on file means registered, otherwise unregistered (review SEZ/overseas/composition by hand).
            // Existing companies: classify the untouched seeded TDS ledgers and grant the tax permissions to Administrator.
            // Additive only; no statutory rates or sections are inserted.
            migrationBuilder.Sql("""
                UPDATE customers SET gst_treatment = CASE WHEN gstin IS NULL OR gstin = '' THEN 'Unregistered' ELSE 'Registered' END;
                UPDATE suppliers SET gst_treatment = CASE WHEN gstin IS NULL OR gstin = '' THEN 'Unregistered' ELSE 'Registered' END;

                UPDATE accounts a SET subtype = 'TdsReceivable'
                WHERE a.code = '1170' AND a.is_system AND a.subtype = 'None' AND a.type = 'Asset' AND NOT a.is_group
                  AND NOT EXISTS (SELECT 1 FROM accounts b WHERE b.company_id = a.company_id AND b.subtype = 'TdsReceivable');
                UPDATE accounts a SET subtype = 'TdsPayable'
                WHERE a.code = '2130' AND a.is_system AND a.subtype = 'None' AND a.type = 'Liability' AND NOT a.is_group
                  AND NOT EXISTS (SELECT 1 FROM accounts b WHERE b.company_id = a.company_id AND b.subtype = 'TdsPayable');

                INSERT INTO role_permissions (role_id, permission)
                SELECT r.id, p.permission
                FROM roles r
                CROSS JOIN (VALUES ('tax.view'),('tax.manage'),('tds.deposit')) AS p(permission)
                WHERE r.is_system AND r.name = 'Administrator'
                ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_suppliers_tds_sections_tds_section_id",
                table: "suppliers");

            migrationBuilder.DropTable(
                name: "gst_rate_slabs");

            migrationBuilder.DropTable(
                name: "tds_challan_lines");

            migrationBuilder.DropTable(
                name: "tds_section_rates");

            migrationBuilder.DropTable(
                name: "tds_challans");

            migrationBuilder.DropTable(
                name: "tds_sections");

            migrationBuilder.DropIndex(
                name: "ix_suppliers_tds_section_id",
                table: "suppliers");

            migrationBuilder.DropCheckConstraint(
                name: "ck_companies_b2cl",
                table: "companies");

            migrationBuilder.DropCheckConstraint(
                name: "ck_companies_hsn_digits",
                table: "companies");

            migrationBuilder.DropCheckConstraint(
                name: "ck_companies_lut",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "deductee_type",
                table: "suppliers");

            migrationBuilder.DropColumn(
                name: "gst_treatment",
                table: "suppliers");

            migrationBuilder.DropColumn(
                name: "tds_section_id",
                table: "suppliers");

            migrationBuilder.DropColumn(
                name: "gst_treatment",
                table: "customers");

            migrationBuilder.DropColumn(
                name: "b2cl_threshold",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "enforce_gst_rates",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "lut_number",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "lut_valid_from",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "lut_valid_to",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "min_hsn_digits",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "tds_round_to_rupee",
                table: "companies");
        }
    }
}
