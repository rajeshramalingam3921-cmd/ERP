using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P3Controlling : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "internal_order_id",
                table: "journal_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "profit_centre_id",
                table: "cost_centres",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "internal_orders",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    order_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    cost_centre_id = table.Column<Guid>(type: "uuid", nullable: true),
                    budget = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: true),
                    end_date = table.Column<DateOnly>(type: "date", nullable: true),
                    status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    released_by = table.Column<Guid>(type: "uuid", nullable: true),
                    released_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    closed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_internal_orders", x => x.id);
                    table.CheckConstraint("ck_internal_orders", "budget >= 0 AND (end_date IS NULL OR start_date IS NULL OR end_date >= start_date)");
                    table.ForeignKey(
                        name: "fk_internal_orders_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_internal_orders_cost_centres_cost_centre_id",
                        column: x => x.cost_centre_id,
                        principalTable: "cost_centres",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "profit_centres",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    responsible_person = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_profit_centres", x => x.id);
                    table.ForeignKey(
                        name: "fk_profit_centres_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_journal_lines_internal_order_id",
                table: "journal_lines",
                column: "internal_order_id");

            migrationBuilder.CreateIndex(
                name: "ix_cost_centres_profit_centre_id",
                table: "cost_centres",
                column: "profit_centre_id");

            migrationBuilder.CreateIndex(
                name: "ix_internal_orders_company_id_code",
                table: "internal_orders",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_internal_orders_company_id_status",
                table: "internal_orders",
                columns: new[] { "company_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_internal_orders_cost_centre_id",
                table: "internal_orders",
                column: "cost_centre_id");

            migrationBuilder.CreateIndex(
                name: "ix_profit_centres_company_id_code",
                table: "profit_centres",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_cost_centres_profit_centres_profit_centre_id",
                table: "cost_centres",
                column: "profit_centre_id",
                principalTable: "profit_centres",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_journal_lines_internal_orders_internal_order_id",
                table: "journal_lines",
                column: "internal_order_id",
                principalTable: "internal_orders",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_cost_centres_profit_centres_profit_centre_id",
                table: "cost_centres");

            migrationBuilder.DropForeignKey(
                name: "fk_journal_lines_internal_orders_internal_order_id",
                table: "journal_lines");

            migrationBuilder.DropTable(
                name: "internal_orders");

            migrationBuilder.DropTable(
                name: "profit_centres");

            migrationBuilder.DropIndex(
                name: "ix_journal_lines_internal_order_id",
                table: "journal_lines");

            migrationBuilder.DropIndex(
                name: "ix_cost_centres_profit_centre_id",
                table: "cost_centres");

            migrationBuilder.DropColumn(
                name: "internal_order_id",
                table: "journal_lines");

            migrationBuilder.DropColumn(
                name: "profit_centre_id",
                table: "cost_centres");
        }
    }
}
