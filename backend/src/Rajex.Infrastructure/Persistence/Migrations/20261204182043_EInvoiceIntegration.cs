using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EInvoiceIntegration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "e_invoice_status",
                table: "sales_invoices",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "None");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "eway_bill_date",
                table: "sales_invoices",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "eway_bill_number",
                table: "sales_invoices",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "eway_bill_status",
                table: "sales_invoices",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "None");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "eway_bill_valid_until",
                table: "sales_invoices",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "irn",
                table: "sales_invoices",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "irn_ack_date",
                table: "sales_invoices",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "irn_ack_number",
                table: "sales_invoices",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "irn_cancelled_at",
                table: "sales_invoices",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "signed_qr_code",
                table: "sales_invoices",
                type: "character varying(8000)",
                maxLength: 8000,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "gst_portal_requests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sales_invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    operation = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    provider = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    reference = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    error_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    duration_ms = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_gst_portal_requests", x => x.id);
                    table.ForeignKey(
                        name: "fk_gst_portal_requests_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_gst_portal_requests_sales_invoices_sales_invoice_id",
                        column: x => x.sales_invoice_id,
                        principalTable: "sales_invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_sales_invoices_company_id_irn",
                table: "sales_invoices",
                columns: new[] { "company_id", "irn" },
                unique: true,
                filter: "irn IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_gst_portal_requests_company_id_sales_invoice_id_created_at",
                table: "gst_portal_requests",
                columns: new[] { "company_id", "sales_invoice_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_gst_portal_requests_sales_invoice_id",
                table: "gst_portal_requests",
                column: "sales_invoice_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "gst_portal_requests");

            migrationBuilder.DropIndex(
                name: "ix_sales_invoices_company_id_irn",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "e_invoice_status",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "eway_bill_date",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "eway_bill_number",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "eway_bill_status",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "eway_bill_valid_until",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "irn",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "irn_ack_date",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "irn_ack_number",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "irn_cancelled_at",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "signed_qr_code",
                table: "sales_invoices");
        }
    }
}
