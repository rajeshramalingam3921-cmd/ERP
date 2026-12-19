using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class G2QualityStock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_inspection_lots",
                table: "inspection_lots");

            migrationBuilder.AddColumn<string>(
                name: "use",
                table: "stock_movements",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Unrestricted");

            migrationBuilder.AddColumn<decimal>(
                name: "blocked_quantity",
                table: "stock_balances",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "quality_quantity",
                table: "stock_balances",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "from_blocked",
                table: "stock_adjustment_lines",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "inspection_required",
                table: "items",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "automatic",
                table: "inspection_lots",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "blocked_quantity",
                table: "inspection_lots",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "held_quantity",
                table: "inspection_lots",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "released_from_blocked",
                table: "inspection_lots",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "warehouse_id",
                table: "inspection_lots",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_balances_stock_types",
                table: "stock_balances",
                sql: "quality_quantity >= 0 AND blocked_quantity >= 0 AND quality_quantity + blocked_quantity <= quantity");

            migrationBuilder.CreateIndex(
                name: "ix_inspection_lots_company_id_item_id_warehouse_id_status",
                table: "inspection_lots",
                columns: new[] { "company_id", "item_id", "warehouse_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_inspection_lots_warehouse_id",
                table: "inspection_lots",
                column: "warehouse_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_inspection_lots",
                table: "inspection_lots",
                sql: "quantity > 0 AND sample_size > 0 AND sample_size <= quantity AND accepted_quantity >= 0 AND rejected_quantity >= 0 AND (status IN ('Open', 'Cancelled') OR accepted_quantity + rejected_quantity = quantity)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_inspection_lots_stock",
                table: "inspection_lots",
                sql: "held_quantity >= 0 AND held_quantity <= quantity AND blocked_quantity >= 0 AND blocked_quantity <= rejected_quantity AND released_from_blocked >= 0 AND released_from_blocked <= blocked_quantity");

            migrationBuilder.AddForeignKey(
                name: "fk_inspection_lots_warehouses_warehouse_id",
                table: "inspection_lots",
                column: "warehouse_id",
                principalTable: "warehouses",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_inspection_lots_warehouses_warehouse_id",
                table: "inspection_lots");

            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_balances_stock_types",
                table: "stock_balances");

            migrationBuilder.DropIndex(
                name: "ix_inspection_lots_company_id_item_id_warehouse_id_status",
                table: "inspection_lots");

            migrationBuilder.DropIndex(
                name: "ix_inspection_lots_warehouse_id",
                table: "inspection_lots");

            migrationBuilder.DropCheckConstraint(
                name: "ck_inspection_lots",
                table: "inspection_lots");

            migrationBuilder.DropCheckConstraint(
                name: "ck_inspection_lots_stock",
                table: "inspection_lots");

            migrationBuilder.DropColumn(
                name: "use",
                table: "stock_movements");

            migrationBuilder.DropColumn(
                name: "blocked_quantity",
                table: "stock_balances");

            migrationBuilder.DropColumn(
                name: "quality_quantity",
                table: "stock_balances");

            migrationBuilder.DropColumn(
                name: "from_blocked",
                table: "stock_adjustment_lines");

            migrationBuilder.DropColumn(
                name: "inspection_required",
                table: "items");

            migrationBuilder.DropColumn(
                name: "automatic",
                table: "inspection_lots");

            migrationBuilder.DropColumn(
                name: "blocked_quantity",
                table: "inspection_lots");

            migrationBuilder.DropColumn(
                name: "held_quantity",
                table: "inspection_lots");

            migrationBuilder.DropColumn(
                name: "released_from_blocked",
                table: "inspection_lots");

            migrationBuilder.DropColumn(
                name: "warehouse_id",
                table: "inspection_lots");

            // Rollback: lots cancelled while this version ran stay as they are (they cannot be edited or deleted), so the old rule is
            // restored for new rows only (NOT VALID). Quality and blocked quantities are dropped: their stock stays on hand as free stock.
            migrationBuilder.Sql("""
                ALTER TABLE inspection_lots ADD CONSTRAINT ck_inspection_lots CHECK (quantity > 0 AND sample_size > 0 AND sample_size <= quantity
                    AND accepted_quantity >= 0 AND rejected_quantity >= 0 AND (status = 'Open' OR accepted_quantity + rejected_quantity = quantity)) NOT VALID;
                """);
        }
    }
}
