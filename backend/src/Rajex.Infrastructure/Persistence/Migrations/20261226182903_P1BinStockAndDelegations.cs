using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P1BinStockAndDelegations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "approval_delegations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    delegator_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    delegate_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    valid_from = table.Column<DateOnly>(type: "date", nullable: false),
                    valid_to = table.Column<DateOnly>(type: "date", nullable: false),
                    reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revoked_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_approval_delegations", x => x.id);
                    table.CheckConstraint("ck_approval_delegations", "delegator_user_id <> delegate_user_id AND valid_to >= valid_from");
                    table.ForeignKey(
                        name: "fk_approval_delegations_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_approval_delegations_users_delegate_user_id",
                        column: x => x.delegate_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_approval_delegations_users_delegator_user_id",
                        column: x => x.delegator_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "bin_stock_balances",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bin_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bin_stock_balances", x => x.id);
                    table.CheckConstraint("ck_bin_stock_balances", "quantity >= 0");
                    table.ForeignKey(
                        name: "fk_bin_stock_balances_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bin_stock_balances_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bin_stock_balances_warehouse_bins_bin_id",
                        column: x => x.bin_id,
                        principalTable: "warehouse_bins",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bin_stock_balances_warehouses_warehouse_id",
                        column: x => x.warehouse_id,
                        principalTable: "warehouses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "bin_stock_movements",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_bin_id = table.Column<Guid>(type: "uuid", nullable: true),
                    to_bin_id = table.Column<Guid>(type: "uuid", nullable: true),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    movement_date = table.Column<DateOnly>(type: "date", nullable: false),
                    reference = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    notes = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bin_stock_movements", x => x.id);
                    table.CheckConstraint("ck_bin_stock_movements", "quantity > 0");
                    table.ForeignKey(
                        name: "fk_bin_stock_movements_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bin_stock_movements_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bin_stock_movements_warehouse_bins_from_bin_id",
                        column: x => x.from_bin_id,
                        principalTable: "warehouse_bins",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bin_stock_movements_warehouse_bins_to_bin_id",
                        column: x => x.to_bin_id,
                        principalTable: "warehouse_bins",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bin_stock_movements_warehouses_warehouse_id",
                        column: x => x.warehouse_id,
                        principalTable: "warehouses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_approval_delegations_company_id_delegate_user_id_is_active",
                table: "approval_delegations",
                columns: new[] { "company_id", "delegate_user_id", "is_active" });

            migrationBuilder.CreateIndex(
                name: "ix_approval_delegations_company_id_delegator_user_id_is_active",
                table: "approval_delegations",
                columns: new[] { "company_id", "delegator_user_id", "is_active" });

            migrationBuilder.CreateIndex(
                name: "ix_approval_delegations_delegate_user_id",
                table: "approval_delegations",
                column: "delegate_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_approval_delegations_delegator_user_id",
                table: "approval_delegations",
                column: "delegator_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_bin_stock_balances_bin_id",
                table: "bin_stock_balances",
                column: "bin_id");

            migrationBuilder.CreateIndex(
                name: "ix_bin_stock_balances_company_id_bin_id_item_id",
                table: "bin_stock_balances",
                columns: new[] { "company_id", "bin_id", "item_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bin_stock_balances_company_id_warehouse_id_item_id",
                table: "bin_stock_balances",
                columns: new[] { "company_id", "warehouse_id", "item_id" });

            migrationBuilder.CreateIndex(
                name: "ix_bin_stock_balances_item_id",
                table: "bin_stock_balances",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_bin_stock_balances_warehouse_id",
                table: "bin_stock_balances",
                column: "warehouse_id");

            migrationBuilder.CreateIndex(
                name: "ix_bin_stock_movements_company_id_item_id",
                table: "bin_stock_movements",
                columns: new[] { "company_id", "item_id" });

            migrationBuilder.CreateIndex(
                name: "ix_bin_stock_movements_company_id_warehouse_id_movement_date",
                table: "bin_stock_movements",
                columns: new[] { "company_id", "warehouse_id", "movement_date" });

            migrationBuilder.CreateIndex(
                name: "ix_bin_stock_movements_from_bin_id",
                table: "bin_stock_movements",
                column: "from_bin_id");

            migrationBuilder.CreateIndex(
                name: "ix_bin_stock_movements_item_id",
                table: "bin_stock_movements",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_bin_stock_movements_to_bin_id",
                table: "bin_stock_movements",
                column: "to_bin_id");

            migrationBuilder.CreateIndex(
                name: "ix_bin_stock_movements_warehouse_id",
                table: "bin_stock_movements",
                column: "warehouse_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "approval_delegations");

            migrationBuilder.DropTable(
                name: "bin_stock_balances");

            migrationBuilder.DropTable(
                name: "bin_stock_movements");
        }
    }
}
