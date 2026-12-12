using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P9Inventory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_movements",
                table: "stock_movements");

            migrationBuilder.AddColumn<Guid>(
                name: "dispatch_journal_id",
                table: "stock_transfers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "mode",
                table: "stock_transfers",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "OneStep");

            migrationBuilder.AddColumn<Guid>(
                name: "shortage_account_id",
                table: "stock_transfers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "shortage_approved_at",
                table: "stock_transfers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "shortage_approved_by",
                table: "stock_transfers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "shortage_journal_id",
                table: "stock_transfers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "shortage_reason",
                table: "stock_transfers",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "shortage_value",
                table: "stock_transfers",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "received_quantity",
                table: "stock_transfer_lines",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "received_value",
                table: "stock_transfer_lines",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<List<string>>(
                name: "serial_nos",
                table: "stock_transfer_lines",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'::text[]");

            migrationBuilder.AddColumn<decimal>(
                name: "shortage_quantity",
                table: "stock_transfer_lines",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "shortage_value",
                table: "stock_transfer_lines",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<List<string>>(
                name: "serial_nos",
                table: "stock_adjustment_lines",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'::text[]");

            migrationBuilder.AddColumn<decimal>(
                name: "unit_factor",
                table: "sales_quotation_lines",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: false,
                defaultValue: 1m);

            migrationBuilder.AddColumn<decimal>(
                name: "reserved_quantity",
                table: "sales_order_lines",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "unit_factor",
                table: "sales_order_lines",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: false,
                defaultValue: 1m);

            migrationBuilder.AddColumn<decimal>(
                name: "unit_factor",
                table: "sales_invoice_lines",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: false,
                defaultValue: 1m);

            migrationBuilder.AddColumn<decimal>(
                name: "unit_factor",
                table: "purchase_order_lines",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: false,
                defaultValue: 1m);

            migrationBuilder.AddColumn<bool>(
                name: "track_serial",
                table: "items",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<List<string>>(
                name: "serial_nos",
                table: "goods_receipt_lines",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'::text[]");

            migrationBuilder.AddColumn<List<string>>(
                name: "serial_nos",
                table: "delivery_lines",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'::text[]");

            migrationBuilder.AddColumn<List<string>>(
                name: "serial_nos",
                table: "customer_note_lines",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'::text[]");

            migrationBuilder.AddColumn<bool>(
                name: "hard_stock_reservations",
                table: "companies",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "item_units",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    factor = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_item_units", x => x.id);
                    table.CheckConstraint("ck_item_units", "factor > 0");
                    table.ForeignKey(
                        name: "fk_item_units_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_item_units_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_item_units_units_unit_id",
                        column: x => x.unit_id,
                        principalTable: "units",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "landed_cost_vouchers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    voucher_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    basis = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    charge_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    supplier_invoice_id = table.Column<Guid>(type: "uuid", nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    total_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    capitalised_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    expensed_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    posted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_landed_cost_vouchers", x => x.id);
                    table.CheckConstraint("ck_landed_cost_vouchers", "total_amount >= 0 AND capitalised_amount >= 0 AND expensed_amount >= 0");
                    table.ForeignKey(
                        name: "fk_landed_cost_vouchers_accounts_charge_account_id",
                        column: x => x.charge_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_landed_cost_vouchers_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_landed_cost_vouchers_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_landed_cost_vouchers_journals_journal_id",
                        column: x => x.journal_id,
                        principalTable: "journals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_landed_cost_vouchers_supplier_invoices_supplier_invoice_id",
                        column: x => x.supplier_invoice_id,
                        principalTable: "supplier_invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "serial_numbers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    serial_no = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: true),
                    last_movement_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_serial_numbers", x => x.id);
                    table.ForeignKey(
                        name: "fk_serial_numbers_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_serial_numbers_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_serial_numbers_stock_movements_last_movement_id",
                        column: x => x.last_movement_id,
                        principalTable: "stock_movements",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_serial_numbers_warehouses_warehouse_id",
                        column: x => x.warehouse_id,
                        principalTable: "warehouses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_transfer_receipts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    transfer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    receipt_date = table.Column<DateOnly>(type: "date", nullable: false),
                    total_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_transfer_receipts", x => x.id);
                    table.ForeignKey(
                        name: "fk_stock_transfer_receipts_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_transfer_receipts_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_transfer_receipts_journals_journal_id",
                        column: x => x.journal_id,
                        principalTable: "journals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_transfer_receipts_stock_transfers_transfer_id",
                        column: x => x.transfer_id,
                        principalTable: "stock_transfers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "landed_cost_allocations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    voucher_id = table.Column<Guid>(type: "uuid", nullable: false),
                    goods_receipt_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    received_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    basis_amount = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    on_hand_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    capitalised_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    expensed_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    movement_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_landed_cost_allocations", x => x.id);
                    table.CheckConstraint("ck_landed_cost_allocations", "amount >= 0 AND capitalised_amount >= 0 AND expensed_amount >= 0 AND capitalised_amount + expensed_amount = amount AND on_hand_quantity >= 0 AND on_hand_quantity <= received_quantity");
                    table.ForeignKey(
                        name: "fk_landed_cost_allocations_goods_receipt_lines_goods_receipt_l",
                        column: x => x.goods_receipt_line_id,
                        principalTable: "goods_receipt_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_landed_cost_allocations_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_landed_cost_allocations_landed_cost_vouchers_voucher_id",
                        column: x => x.voucher_id,
                        principalTable: "landed_cost_vouchers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_landed_cost_allocations_stock_movements_movement_id",
                        column: x => x.movement_id,
                        principalTable: "stock_movements",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_landed_cost_allocations_warehouses_warehouse_id",
                        column: x => x.warehouse_id,
                        principalTable: "warehouses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "landed_cost_charges",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    voucher_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_landed_cost_charges", x => x.id);
                    table.CheckConstraint("ck_landed_cost_charges", "amount > 0");
                    table.ForeignKey(
                        name: "fk_landed_cost_charges_landed_cost_vouchers_voucher_id",
                        column: x => x.voucher_id,
                        principalTable: "landed_cost_vouchers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "landed_cost_receipts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    voucher_id = table.Column<Guid>(type: "uuid", nullable: false),
                    goods_receipt_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_landed_cost_receipts", x => x.id);
                    table.ForeignKey(
                        name: "fk_landed_cost_receipts_goods_receipts_goods_receipt_id",
                        column: x => x.goods_receipt_id,
                        principalTable: "goods_receipts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_landed_cost_receipts_landed_cost_vouchers_voucher_id",
                        column: x => x.voucher_id,
                        principalTable: "landed_cost_vouchers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "stock_movement_serials",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    movement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    serial_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_movement_serials", x => x.id);
                    table.ForeignKey(
                        name: "fk_stock_movement_serials_serial_numbers_serial_id",
                        column: x => x.serial_id,
                        principalTable: "serial_numbers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_movement_serials_stock_movements_movement_id",
                        column: x => x.movement_id,
                        principalTable: "stock_movements",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_transfer_receipt_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    receipt_id = table.Column<Guid>(type: "uuid", nullable: false),
                    transfer_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    serial_nos = table.Column<List<string>>(type: "text[]", nullable: false, defaultValueSql: "'{}'::text[]")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_transfer_receipt_lines", x => x.id);
                    table.CheckConstraint("ck_stock_transfer_receipt_lines", "quantity > 0 AND value >= 0");
                    table.ForeignKey(
                        name: "fk_stock_transfer_receipt_lines_stock_transfer_lines_transfer_",
                        column: x => x.transfer_line_id,
                        principalTable: "stock_transfer_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_transfer_receipt_lines_stock_transfer_receipts_receip",
                        column: x => x.receipt_id,
                        principalTable: "stock_transfer_receipts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_stock_transfers_dispatch_journal_id",
                table: "stock_transfers",
                column: "dispatch_journal_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_transfers_shortage_account_id",
                table: "stock_transfers",
                column: "shortage_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_transfers_shortage_journal_id",
                table: "stock_transfers",
                column: "shortage_journal_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_transfer_lines_transit",
                table: "stock_transfer_lines",
                sql: "received_quantity >= 0 AND shortage_quantity >= 0 AND received_quantity + shortage_quantity <= quantity AND received_value >= 0 AND shortage_value >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_movements",
                table: "stock_movements",
                sql: "(quantity <> 0 OR source_type = 'LandedCost') AND unit_cost >= 0 AND sign(value) * sign(quantity) >= 0 AND balance_quantity >= 0 AND balance_value >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_quotation_lines_unit_factor",
                table: "sales_quotation_lines",
                sql: "unit_factor > 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_order_lines_unit_factor",
                table: "sales_order_lines",
                sql: "unit_factor > 0 AND reserved_quantity >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_invoice_lines_unit_factor",
                table: "sales_invoice_lines",
                sql: "unit_factor > 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_po_lines_unit_factor",
                table: "purchase_order_lines",
                sql: "unit_factor > 0");

            migrationBuilder.CreateIndex(
                name: "ix_item_units_company_id",
                table: "item_units",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_item_units_item_id_unit_id",
                table: "item_units",
                columns: new[] { "item_id", "unit_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_item_units_unit_id",
                table: "item_units",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ix_landed_cost_allocations_goods_receipt_line_id",
                table: "landed_cost_allocations",
                column: "goods_receipt_line_id");

            migrationBuilder.CreateIndex(
                name: "ix_landed_cost_allocations_item_id",
                table: "landed_cost_allocations",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_landed_cost_allocations_movement_id",
                table: "landed_cost_allocations",
                column: "movement_id");

            migrationBuilder.CreateIndex(
                name: "ix_landed_cost_allocations_voucher_id",
                table: "landed_cost_allocations",
                column: "voucher_id");

            migrationBuilder.CreateIndex(
                name: "ix_landed_cost_allocations_warehouse_id",
                table: "landed_cost_allocations",
                column: "warehouse_id");

            migrationBuilder.CreateIndex(
                name: "ix_landed_cost_charges_voucher_id_line_no",
                table: "landed_cost_charges",
                columns: new[] { "voucher_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_landed_cost_receipts_goods_receipt_id",
                table: "landed_cost_receipts",
                column: "goods_receipt_id");

            migrationBuilder.CreateIndex(
                name: "ix_landed_cost_receipts_voucher_id_goods_receipt_id",
                table: "landed_cost_receipts",
                columns: new[] { "voucher_id", "goods_receipt_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_landed_cost_vouchers_branch_id",
                table: "landed_cost_vouchers",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_landed_cost_vouchers_charge_account_id",
                table: "landed_cost_vouchers",
                column: "charge_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_landed_cost_vouchers_company_id_idempotency_key",
                table: "landed_cost_vouchers",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_landed_cost_vouchers_company_id_number",
                table: "landed_cost_vouchers",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_landed_cost_vouchers_company_id_status",
                table: "landed_cost_vouchers",
                columns: new[] { "company_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_landed_cost_vouchers_journal_id",
                table: "landed_cost_vouchers",
                column: "journal_id");

            migrationBuilder.CreateIndex(
                name: "ix_landed_cost_vouchers_supplier_invoice_id",
                table: "landed_cost_vouchers",
                column: "supplier_invoice_id");

            migrationBuilder.CreateIndex(
                name: "ix_serial_numbers_company_id_item_id_serial_no",
                table: "serial_numbers",
                columns: new[] { "company_id", "item_id", "serial_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_serial_numbers_company_id_serial_no",
                table: "serial_numbers",
                columns: new[] { "company_id", "serial_no" });

            migrationBuilder.CreateIndex(
                name: "ix_serial_numbers_item_id_warehouse_id_status",
                table: "serial_numbers",
                columns: new[] { "item_id", "warehouse_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_serial_numbers_last_movement_id",
                table: "serial_numbers",
                column: "last_movement_id");

            migrationBuilder.CreateIndex(
                name: "ix_serial_numbers_warehouse_id",
                table: "serial_numbers",
                column: "warehouse_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movement_serials_movement_id_serial_id",
                table: "stock_movement_serials",
                columns: new[] { "movement_id", "serial_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_movement_serials_serial_id",
                table: "stock_movement_serials",
                column: "serial_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_transfer_receipt_lines_receipt_id",
                table: "stock_transfer_receipt_lines",
                column: "receipt_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_transfer_receipt_lines_transfer_line_id",
                table: "stock_transfer_receipt_lines",
                column: "transfer_line_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_transfer_receipts_branch_id",
                table: "stock_transfer_receipts",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_transfer_receipts_company_id_idempotency_key",
                table: "stock_transfer_receipts",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_transfer_receipts_journal_id",
                table: "stock_transfer_receipts",
                column: "journal_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_transfer_receipts_transfer_id",
                table: "stock_transfer_receipts",
                column: "transfer_id");

            migrationBuilder.AddForeignKey(
                name: "fk_stock_transfers_accounts_shortage_account_id",
                table: "stock_transfers",
                column: "shortage_account_id",
                principalTable: "accounts",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_stock_transfers_journals_dispatch_journal_id",
                table: "stock_transfers",
                column: "dispatch_journal_id",
                principalTable: "journals",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_stock_transfers_journals_shortage_journal_id",
                table: "stock_transfers",
                column: "shortage_journal_id",
                principalTable: "journals",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // P9-CUSTOM-SQL BEGIN
            // Runs after the schema changes above because the triggers reference the new tables and columns.
            migrationBuilder.Sql("""
                -- Ledgers for two-step transfers and landed costs, for companies created before this migration.
                INSERT INTO accounts (id, company_id, code, name, type, subtype, parent_id, is_group, is_system, is_active, created_at)
                SELECT gen_random_uuid(), c.id, '1145', 'Goods in Transit', 'Asset', 'GoodsInTransit', p.id, false, true, true, now()
                FROM companies c
                JOIN accounts p ON p.company_id = c.id AND p.code = '1100' AND p.is_group
                WHERE NOT EXISTS (SELECT 1 FROM accounts x WHERE x.company_id = c.id AND (x.code = '1145' OR x.subtype = 'GoodsInTransit'));

                INSERT INTO accounts (id, company_id, code, name, type, subtype, parent_id, is_group, is_system, is_active, created_at)
                SELECT gen_random_uuid(), c.id, '1146', 'Landed Cost Clearing', 'Asset', 'LandedCostClearing', p.id, false, true, true, now()
                FROM companies c
                JOIN accounts p ON p.company_id = c.id AND p.code = '1100' AND p.is_group
                WHERE NOT EXISTS (SELECT 1 FROM accounts x WHERE x.company_id = c.id AND (x.code = '1146' OR x.subtype = 'LandedCostClearing'));

                -- Items: serial tracking is frozen once stock has moved, like batch tracking.
                CREATE OR REPLACE FUNCTION rajex_guard_item_stock() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF (NEW.type <> OLD.type OR NEW.unit_id <> OLD.unit_id OR NEW.track_batch <> OLD.track_batch OR NEW.track_serial <> OLD.track_serial
                        OR NEW.inventory_account_id IS DISTINCT FROM OLD.inventory_account_id OR NEW.company_id <> OLD.company_id)
                       AND EXISTS (SELECT 1 FROM stock_movements m WHERE m.item_id = OLD.id) THEN
                        RAISE EXCEPTION 'ledger_integrity: type, unit, batch/serial tracking and inventory account of item % cannot change after stock has moved', OLD.code;
                    END IF;
                    RETURN NEW;
                END $$;

                -- Serials captured on stock documents cannot change once the stock has moved.
                CREATE OR REPLACE FUNCTION rajex_guard_grn_line_stock() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF (NEW.batch_no IS DISTINCT FROM OLD.batch_no OR NEW.expiry_date IS DISTINCT FROM OLD.expiry_date OR NEW.serial_nos IS DISTINCT FROM OLD.serial_nos)
                       AND EXISTS (SELECT 1 FROM goods_receipts g WHERE g.id = OLD.goods_receipt_id AND g.status <> 'Draft') THEN
                        RAISE EXCEPTION 'ledger_integrity: batch and serial details of a posted goods receipt are immutable';
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_delivery_line_stock() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF (OLD.cost_value <> 0 AND NEW.cost_value <> OLD.cost_value)
                       OR ((NEW.batch_no IS DISTINCT FROM OLD.batch_no OR NEW.serial_nos IS DISTINCT FROM OLD.serial_nos)
                           AND EXISTS (SELECT 1 FROM deliveries d WHERE d.id = OLD.delivery_id AND d.status <> 'Draft')) THEN
                        RAISE EXCEPTION 'ledger_integrity: cost, batch and serials of a dispatched delivery line are immutable';
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_stock_adjustment_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM stock_adjustments WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.adjustment_id ELSE NEW.adjustment_id END);
                    IF st IS NULL OR st IN ('Draft', 'PendingApproval') THEN RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END; END IF;
                    IF TG_OP <> 'UPDATE' THEN RAISE EXCEPTION 'ledger_integrity: lines of a % stock adjustment cannot be added or removed', st; END IF;
                    IF NEW.item_id <> OLD.item_id OR NEW.quantity <> OLD.quantity OR NEW.unit_cost IS DISTINCT FROM OLD.unit_cost
                       OR NEW.batch_no IS DISTINCT FROM OLD.batch_no OR NEW.serial_nos IS DISTINCT FROM OLD.serial_nos
                       OR ((OLD.posted_quantity <> 0 OR OLD.posted_value <> 0)
                           AND (NEW.posted_quantity <> OLD.posted_quantity OR NEW.posted_value <> OLD.posted_value
                                OR NEW.book_quantity IS DISTINCT FROM OLD.book_quantity)) THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of a % stock adjustment are immutable', st;
                    END IF;
                    RETURN NEW;
                END $$;

                -- Transfers: two-step statuses. Dispatched transfers keep their warehouses, date, mode, value and journals;
                -- InTransit can only become Received or Cancelled, Received only Cancelled.
                CREATE OR REPLACE FUNCTION rajex_guard_stock_transfer() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF OLD.status IN ('Posted', 'InTransit', 'Received') AND (NEW.from_warehouse_id <> OLD.from_warehouse_id OR NEW.to_warehouse_id <> OLD.to_warehouse_id
                        OR NEW.transfer_date <> OLD.transfer_date OR NEW.mode <> OLD.mode OR NEW.dispatch_journal_id IS DISTINCT FROM OLD.dispatch_journal_id) THEN
                        RAISE EXCEPTION 'ledger_integrity: posted stock transfer % is immutable', OLD.id;
                    END IF;
                    IF OLD.status IN ('InTransit', 'Received') AND (NEW.company_id <> OLD.company_id OR NEW.branch_id <> OLD.branch_id
                        OR NEW.number IS DISTINCT FROM OLD.number OR NEW.total_value <> OLD.total_value) THEN
                        RAISE EXCEPTION 'ledger_integrity: dispatched stock transfer % is immutable', OLD.id;
                    END IF;
                    IF (OLD.status = 'InTransit' AND NEW.status NOT IN ('InTransit', 'Received', 'Cancelled'))
                       OR (OLD.status = 'Received' AND NEW.status NOT IN ('Received', 'Cancelled')) THEN
                        RAISE EXCEPTION 'ledger_integrity: stock transfer % cannot go from % to %', OLD.id, OLD.status, NEW.status;
                    END IF;
                    IF OLD.shortage_journal_id IS NOT NULL AND (NEW.shortage_journal_id IS DISTINCT FROM OLD.shortage_journal_id OR NEW.shortage_value <> OLD.shortage_value) THEN
                        RAISE EXCEPTION 'ledger_integrity: the shortage write-off of stock transfer % is final', OLD.id;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_stock_transfer_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM stock_transfers WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.transfer_id ELSE NEW.transfer_id END);
                    IF st IS NULL OR st = 'Draft' THEN RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END; END IF;
                    IF TG_OP <> 'UPDATE' THEN RAISE EXCEPTION 'ledger_integrity: lines of a % stock transfer cannot be added or removed', st; END IF;
                    IF NEW.item_id <> OLD.item_id OR NEW.quantity <> OLD.quantity OR NEW.batch_no IS DISTINCT FROM OLD.batch_no
                       OR NEW.serial_nos IS DISTINCT FROM OLD.serial_nos
                       OR (OLD.posted_value <> 0 AND NEW.posted_value <> OLD.posted_value)
                       OR NEW.received_quantity < OLD.received_quantity OR NEW.shortage_quantity < OLD.shortage_quantity
                       OR NEW.received_value < OLD.received_value OR NEW.shortage_value < OLD.shortage_value THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of a % stock transfer are immutable', st;
                    END IF;
                    RETURN NEW;
                END $$;

                -- Landed-cost vouchers: posted ones can only be cancelled; charges and receipts change only while draft.
                CREATE OR REPLACE FUNCTION rajex_guard_landed_cost() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        IF OLD.status <> 'Draft' THEN RAISE EXCEPTION 'ledger_integrity: landed cost voucher % in status % cannot be deleted', OLD.id, OLD.status; END IF;
                        RETURN OLD;
                    END IF;
                    IF OLD.status = 'Cancelled' THEN RAISE EXCEPTION 'ledger_integrity: cancelled landed cost voucher % is final', OLD.id; END IF;
                    IF OLD.status = 'Posted' AND (NEW.status NOT IN ('Posted', 'Cancelled') OR NEW.company_id <> OLD.company_id OR NEW.branch_id <> OLD.branch_id
                        OR NEW.number IS DISTINCT FROM OLD.number OR NEW.voucher_date <> OLD.voucher_date OR NEW.basis <> OLD.basis
                        OR NEW.charge_account_id <> OLD.charge_account_id OR NEW.total_amount <> OLD.total_amount
                        OR NEW.capitalised_amount <> OLD.capitalised_amount OR NEW.expensed_amount <> OLD.expensed_amount
                        OR NEW.journal_id IS DISTINCT FROM OLD.journal_id) THEN
                        RAISE EXCEPTION 'ledger_integrity: posted landed cost voucher % is immutable', OLD.id;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_landed_cost_child() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM landed_cost_vouchers WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.voucher_id ELSE NEW.voucher_id END);
                    IF st IS NOT NULL AND st <> 'Draft' THEN
                        RAISE EXCEPTION 'ledger_integrity: % of a % landed cost voucher cannot change', TG_TABLE_NAME, st;
                    END IF;
                    RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END;
                END $$;

                CREATE TRIGGER trg_landed_cost_vouchers_guard BEFORE UPDATE OR DELETE ON landed_cost_vouchers FOR EACH ROW EXECUTE FUNCTION rajex_guard_landed_cost();
                CREATE TRIGGER trg_landed_cost_charges_guard BEFORE INSERT OR UPDATE OR DELETE ON landed_cost_charges FOR EACH ROW EXECUTE FUNCTION rajex_guard_landed_cost_child();
                CREATE TRIGGER trg_landed_cost_receipts_guard BEFORE INSERT OR UPDATE OR DELETE ON landed_cost_receipts FOR EACH ROW EXECUTE FUNCTION rajex_guard_landed_cost_child();
                CREATE TRIGGER trg_landed_cost_allocations_append_only BEFORE UPDATE OR DELETE ON landed_cost_allocations FOR EACH ROW EXECUTE FUNCTION rajex_guard_append_only();
                CREATE TRIGGER trg_stock_movement_serials_append_only BEFORE UPDATE OR DELETE ON stock_movement_serials FOR EACH ROW EXECUTE FUNCTION rajex_guard_append_only();
                CREATE TRIGGER trg_stock_transfer_receipts_append_only BEFORE UPDATE OR DELETE ON stock_transfer_receipts FOR EACH ROW EXECUTE FUNCTION rajex_guard_append_only();
                CREATE TRIGGER trg_stock_transfer_receipt_lines_append_only BEFORE UPDATE OR DELETE ON stock_transfer_receipt_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_append_only();
                """);
            // P9-CUSTOM-SQL END
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // P9-CUSTOM-SQL BEGIN (down): restore the guard functions as they were before this migration.
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_landed_cost_vouchers_guard ON landed_cost_vouchers;
                DROP TRIGGER IF EXISTS trg_landed_cost_charges_guard ON landed_cost_charges;
                DROP TRIGGER IF EXISTS trg_landed_cost_receipts_guard ON landed_cost_receipts;
                DROP TRIGGER IF EXISTS trg_landed_cost_allocations_append_only ON landed_cost_allocations;
                DROP TRIGGER IF EXISTS trg_stock_movement_serials_append_only ON stock_movement_serials;
                DROP TRIGGER IF EXISTS trg_stock_transfer_receipts_append_only ON stock_transfer_receipts;
                DROP TRIGGER IF EXISTS trg_stock_transfer_receipt_lines_append_only ON stock_transfer_receipt_lines;
                DROP FUNCTION IF EXISTS rajex_guard_landed_cost();
                DROP FUNCTION IF EXISTS rajex_guard_landed_cost_child();

                CREATE OR REPLACE FUNCTION rajex_guard_item_stock() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF (NEW.type <> OLD.type OR NEW.unit_id <> OLD.unit_id OR NEW.track_batch <> OLD.track_batch
                        OR NEW.inventory_account_id IS DISTINCT FROM OLD.inventory_account_id OR NEW.company_id <> OLD.company_id)
                       AND EXISTS (SELECT 1 FROM stock_movements m WHERE m.item_id = OLD.id) THEN
                        RAISE EXCEPTION 'ledger_integrity: type, unit, batch tracking and inventory account of item % cannot change after stock has moved', OLD.code;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_grn_line_stock() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF (NEW.batch_no IS DISTINCT FROM OLD.batch_no OR NEW.expiry_date IS DISTINCT FROM OLD.expiry_date)
                       AND EXISTS (SELECT 1 FROM goods_receipts g WHERE g.id = OLD.goods_receipt_id AND g.status <> 'Draft') THEN
                        RAISE EXCEPTION 'ledger_integrity: batch details of a posted goods receipt are immutable';
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_delivery_line_stock() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF (OLD.cost_value <> 0 AND NEW.cost_value <> OLD.cost_value)
                       OR (NEW.batch_no IS DISTINCT FROM OLD.batch_no AND EXISTS (SELECT 1 FROM deliveries d WHERE d.id = OLD.delivery_id AND d.status <> 'Draft')) THEN
                        RAISE EXCEPTION 'ledger_integrity: cost and batch of a dispatched delivery line are immutable';
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_stock_adjustment_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM stock_adjustments WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.adjustment_id ELSE NEW.adjustment_id END);
                    IF st IS NULL OR st IN ('Draft', 'PendingApproval') THEN RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END; END IF;
                    IF TG_OP <> 'UPDATE' THEN RAISE EXCEPTION 'ledger_integrity: lines of a % stock adjustment cannot be added or removed', st; END IF;
                    IF NEW.item_id <> OLD.item_id OR NEW.quantity <> OLD.quantity OR NEW.unit_cost IS DISTINCT FROM OLD.unit_cost
                       OR NEW.batch_no IS DISTINCT FROM OLD.batch_no
                       OR ((OLD.posted_quantity <> 0 OR OLD.posted_value <> 0)
                           AND (NEW.posted_quantity <> OLD.posted_quantity OR NEW.posted_value <> OLD.posted_value
                                OR NEW.book_quantity IS DISTINCT FROM OLD.book_quantity)) THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of a % stock adjustment are immutable', st;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_stock_transfer() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF OLD.status = 'Posted' AND (NEW.from_warehouse_id <> OLD.from_warehouse_id OR NEW.to_warehouse_id <> OLD.to_warehouse_id
                        OR NEW.transfer_date <> OLD.transfer_date) THEN
                        RAISE EXCEPTION 'ledger_integrity: posted stock transfer % is immutable', OLD.id;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_stock_transfer_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM stock_transfers WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.transfer_id ELSE NEW.transfer_id END);
                    IF st IS NULL OR st = 'Draft' THEN RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END; END IF;
                    IF TG_OP <> 'UPDATE' THEN RAISE EXCEPTION 'ledger_integrity: lines of a % stock transfer cannot be added or removed', st; END IF;
                    IF NEW.item_id <> OLD.item_id OR NEW.quantity <> OLD.quantity OR NEW.batch_no IS DISTINCT FROM OLD.batch_no
                       OR (OLD.posted_value <> 0 AND NEW.posted_value <> OLD.posted_value) THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of a % stock transfer are immutable', st;
                    END IF;
                    RETURN NEW;
                END $$;
                """);
            // P9-CUSTOM-SQL END (down)
            migrationBuilder.DropForeignKey(
                name: "fk_stock_transfers_accounts_shortage_account_id",
                table: "stock_transfers");

            migrationBuilder.DropForeignKey(
                name: "fk_stock_transfers_journals_dispatch_journal_id",
                table: "stock_transfers");

            migrationBuilder.DropForeignKey(
                name: "fk_stock_transfers_journals_shortage_journal_id",
                table: "stock_transfers");

            migrationBuilder.DropTable(
                name: "item_units");

            migrationBuilder.DropTable(
                name: "landed_cost_allocations");

            migrationBuilder.DropTable(
                name: "landed_cost_charges");

            migrationBuilder.DropTable(
                name: "landed_cost_receipts");

            migrationBuilder.DropTable(
                name: "stock_movement_serials");

            migrationBuilder.DropTable(
                name: "stock_transfer_receipt_lines");

            migrationBuilder.DropTable(
                name: "landed_cost_vouchers");

            migrationBuilder.DropTable(
                name: "serial_numbers");

            migrationBuilder.DropTable(
                name: "stock_transfer_receipts");

            migrationBuilder.DropIndex(
                name: "ix_stock_transfers_dispatch_journal_id",
                table: "stock_transfers");

            migrationBuilder.DropIndex(
                name: "ix_stock_transfers_shortage_account_id",
                table: "stock_transfers");

            migrationBuilder.DropIndex(
                name: "ix_stock_transfers_shortage_journal_id",
                table: "stock_transfers");

            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_transfer_lines_transit",
                table: "stock_transfer_lines");

            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_movements",
                table: "stock_movements");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_quotation_lines_unit_factor",
                table: "sales_quotation_lines");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_order_lines_unit_factor",
                table: "sales_order_lines");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_invoice_lines_unit_factor",
                table: "sales_invoice_lines");

            migrationBuilder.DropCheckConstraint(
                name: "ck_po_lines_unit_factor",
                table: "purchase_order_lines");

            migrationBuilder.DropColumn(
                name: "dispatch_journal_id",
                table: "stock_transfers");

            migrationBuilder.DropColumn(
                name: "mode",
                table: "stock_transfers");

            migrationBuilder.DropColumn(
                name: "shortage_account_id",
                table: "stock_transfers");

            migrationBuilder.DropColumn(
                name: "shortage_approved_at",
                table: "stock_transfers");

            migrationBuilder.DropColumn(
                name: "shortage_approved_by",
                table: "stock_transfers");

            migrationBuilder.DropColumn(
                name: "shortage_journal_id",
                table: "stock_transfers");

            migrationBuilder.DropColumn(
                name: "shortage_reason",
                table: "stock_transfers");

            migrationBuilder.DropColumn(
                name: "shortage_value",
                table: "stock_transfers");

            migrationBuilder.DropColumn(
                name: "received_quantity",
                table: "stock_transfer_lines");

            migrationBuilder.DropColumn(
                name: "received_value",
                table: "stock_transfer_lines");

            migrationBuilder.DropColumn(
                name: "serial_nos",
                table: "stock_transfer_lines");

            migrationBuilder.DropColumn(
                name: "shortage_quantity",
                table: "stock_transfer_lines");

            migrationBuilder.DropColumn(
                name: "shortage_value",
                table: "stock_transfer_lines");

            migrationBuilder.DropColumn(
                name: "serial_nos",
                table: "stock_adjustment_lines");

            migrationBuilder.DropColumn(
                name: "unit_factor",
                table: "sales_quotation_lines");

            migrationBuilder.DropColumn(
                name: "reserved_quantity",
                table: "sales_order_lines");

            migrationBuilder.DropColumn(
                name: "unit_factor",
                table: "sales_order_lines");

            migrationBuilder.DropColumn(
                name: "unit_factor",
                table: "sales_invoice_lines");

            migrationBuilder.DropColumn(
                name: "unit_factor",
                table: "purchase_order_lines");

            migrationBuilder.DropColumn(
                name: "track_serial",
                table: "items");

            migrationBuilder.DropColumn(
                name: "serial_nos",
                table: "goods_receipt_lines");

            migrationBuilder.DropColumn(
                name: "serial_nos",
                table: "delivery_lines");

            migrationBuilder.DropColumn(
                name: "serial_nos",
                table: "customer_note_lines");

            migrationBuilder.DropColumn(
                name: "hard_stock_reservations",
                table: "companies");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_movements",
                table: "stock_movements",
                sql: "quantity <> 0 AND unit_cost >= 0 AND sign(value) * sign(quantity) >= 0 AND balance_quantity >= 0 AND balance_value >= 0");
        }
    }
}
