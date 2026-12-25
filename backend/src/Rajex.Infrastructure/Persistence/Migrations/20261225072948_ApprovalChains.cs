using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ApprovalChains : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "approved_at",
                table: "production_orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "approved_by",
                table: "production_orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "planned_cost",
                table: "production_orders",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "rejection_reason",
                table: "production_orders",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "submitted_at",
                table: "production_orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "submitted_by",
                table: "production_orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "label",
                table: "document_approval_records",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The earlier version does not know a production order that waits for approval: it goes back to its preparer.
            migrationBuilder.Sql("UPDATE production_orders SET status = 'Draft' WHERE status = 'PendingApproval';");

            migrationBuilder.DropColumn(
                name: "approved_at",
                table: "production_orders");

            migrationBuilder.DropColumn(
                name: "approved_by",
                table: "production_orders");

            migrationBuilder.DropColumn(
                name: "planned_cost",
                table: "production_orders");

            migrationBuilder.DropColumn(
                name: "rejection_reason",
                table: "production_orders");

            migrationBuilder.DropColumn(
                name: "submitted_at",
                table: "production_orders");

            migrationBuilder.DropColumn(
                name: "submitted_by",
                table: "production_orders");

            migrationBuilder.DropColumn(
                name: "label",
                table: "document_approval_records");
        }
    }
}
