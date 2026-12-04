using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TaxInclusivePricing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "price_includes_tax",
                table: "sales_quotation_lines",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "price_includes_tax",
                table: "sales_order_lines",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "price_includes_tax",
                table: "sales_invoice_lines",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "price_includes_tax",
                table: "customer_note_lines",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "price_includes_tax",
                table: "sales_quotation_lines");

            migrationBuilder.DropColumn(
                name: "price_includes_tax",
                table: "sales_order_lines");

            migrationBuilder.DropColumn(
                name: "price_includes_tax",
                table: "sales_invoice_lines");

            migrationBuilder.DropColumn(
                name: "price_includes_tax",
                table: "customer_note_lines");
        }
    }
}
