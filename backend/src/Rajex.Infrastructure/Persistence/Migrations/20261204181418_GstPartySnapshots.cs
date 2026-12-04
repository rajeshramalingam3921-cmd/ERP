using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GstPartySnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "supplier_gstin",
                table: "supplier_invoices",
                type: "character varying(15)",
                maxLength: 15,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "buyer_gst_treatment",
                table: "sales_invoices",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Unregistered");

            migrationBuilder.AddColumn<string>(
                name: "buyer_gstin",
                table: "sales_invoices",
                type: "character varying(15)",
                maxLength: 15,
                nullable: true);

            // Existing invoices: take the party's current GSTIN and treatment (the best record available before snapshots existed).
            migrationBuilder.Sql("""
                UPDATE sales_invoices i SET buyer_gstin = c.gstin, buyer_gst_treatment = c.gst_treatment FROM customers c WHERE c.id = i.customer_id;
                UPDATE supplier_invoices i SET supplier_gstin = s.gstin FROM suppliers s WHERE s.id = i.supplier_id;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "supplier_gstin",
                table: "supplier_invoices");

            migrationBuilder.DropColumn(
                name: "buyer_gst_treatment",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "buyer_gstin",
                table: "sales_invoices");
        }
    }
}
