using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class G5MaintenanceSpares : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "maintenance_work_order_id",
                table: "stock_adjustments",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_adjustments_maintenance_work_order_id",
                table: "stock_adjustments",
                column: "maintenance_work_order_id",
                filter: "maintenance_work_order_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_adjustments_work_order",
                table: "stock_adjustments",
                sql: "maintenance_work_order_id IS NULL OR kind IN ('Issue', 'Receipt')");

            migrationBuilder.AddForeignKey(
                name: "fk_stock_adjustments_maintenance_work_orders_maintenance_work_",
                table: "stock_adjustments",
                column: "maintenance_work_order_id",
                principalTable: "maintenance_work_orders",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_stock_adjustments_maintenance_work_orders_maintenance_work_",
                table: "stock_adjustments");

            migrationBuilder.DropIndex(
                name: "ix_stock_adjustments_maintenance_work_order_id",
                table: "stock_adjustments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_adjustments_work_order",
                table: "stock_adjustments");

            migrationBuilder.DropColumn(
                name: "maintenance_work_order_id",
                table: "stock_adjustments");
        }
    }
}
