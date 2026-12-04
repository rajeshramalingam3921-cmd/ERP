using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TdsAccounting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_customer_receipts_amount",
                table: "customer_receipts");

            migrationBuilder.AddColumn<decimal>(
                name: "tds_amount",
                table: "supplier_invoices",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "tds_base",
                table: "supplier_invoices",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "tds_note",
                table: "supplier_invoices",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "tds_rate",
                table: "supplier_invoices",
                type: "numeric(6,3)",
                precision: 6,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "tds_section_id",
                table: "supplier_invoices",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "tds_waiver_reason",
                table: "supplier_invoices",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "tds_amount",
                table: "customer_receipts",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "tds_section",
                table: "customer_receipts",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_supplier_invoices_company_id_tds_section_id_posting_date",
                table: "supplier_invoices",
                columns: new[] { "company_id", "tds_section_id", "posting_date" });

            migrationBuilder.CreateIndex(
                name: "ix_supplier_invoices_tds_section_id",
                table: "supplier_invoices",
                column: "tds_section_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_supplier_invoices_tds",
                table: "supplier_invoices",
                sql: "tds_amount >= 0 AND tds_base >= 0 AND tds_amount <= total_amount AND (tds_amount = 0 OR tds_section_id IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_customer_receipts_amount",
                table: "customer_receipts",
                sql: "amount > 0 AND tds_amount >= 0");

            migrationBuilder.AddForeignKey(
                name: "fk_supplier_invoices_tds_sections_tds_section_id",
                table: "supplier_invoices",
                column: "tds_section_id",
                principalTable: "tds_sections",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_supplier_invoices_tds_sections_tds_section_id",
                table: "supplier_invoices");

            migrationBuilder.DropIndex(
                name: "ix_supplier_invoices_company_id_tds_section_id_posting_date",
                table: "supplier_invoices");

            migrationBuilder.DropIndex(
                name: "ix_supplier_invoices_tds_section_id",
                table: "supplier_invoices");

            migrationBuilder.DropCheckConstraint(
                name: "ck_supplier_invoices_tds",
                table: "supplier_invoices");

            migrationBuilder.DropCheckConstraint(
                name: "ck_customer_receipts_amount",
                table: "customer_receipts");

            migrationBuilder.DropColumn(
                name: "tds_amount",
                table: "supplier_invoices");

            migrationBuilder.DropColumn(
                name: "tds_base",
                table: "supplier_invoices");

            migrationBuilder.DropColumn(
                name: "tds_note",
                table: "supplier_invoices");

            migrationBuilder.DropColumn(
                name: "tds_rate",
                table: "supplier_invoices");

            migrationBuilder.DropColumn(
                name: "tds_section_id",
                table: "supplier_invoices");

            migrationBuilder.DropColumn(
                name: "tds_waiver_reason",
                table: "supplier_invoices");

            migrationBuilder.DropColumn(
                name: "tds_amount",
                table: "customer_receipts");

            migrationBuilder.DropColumn(
                name: "tds_section",
                table: "customer_receipts");

            migrationBuilder.AddCheckConstraint(
                name: "ck_customer_receipts_amount",
                table: "customer_receipts",
                sql: "amount > 0");
        }
    }
}
