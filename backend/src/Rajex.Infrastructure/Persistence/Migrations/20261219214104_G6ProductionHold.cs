using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class G6ProductionHold : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "held_at",
                table: "production_orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "held_by",
                table: "production_orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "hold_reason",
                table: "production_orders",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "on_hold",
                table: "production_orders",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "reschedule_count",
                table: "production_orders",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddCheckConstraint(
                name: "ck_production_orders_hold",
                table: "production_orders",
                sql: "NOT on_hold OR (status IN ('Released', 'InProgress') AND hold_reason IS NOT NULL AND held_at IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_production_orders_hold",
                table: "production_orders");

            migrationBuilder.DropColumn(
                name: "held_at",
                table: "production_orders");

            migrationBuilder.DropColumn(
                name: "held_by",
                table: "production_orders");

            migrationBuilder.DropColumn(
                name: "hold_reason",
                table: "production_orders");

            migrationBuilder.DropColumn(
                name: "on_hold",
                table: "production_orders");

            migrationBuilder.DropColumn(
                name: "reschedule_count",
                table: "production_orders");
        }
    }
}
