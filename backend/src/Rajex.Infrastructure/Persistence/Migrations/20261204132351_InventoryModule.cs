using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InventoryModule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_delivery_lines_qty",
                table: "delivery_lines");

            migrationBuilder.AddColumn<Guid>(
                name: "item_id",
                table: "sales_quotation_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "item_id",
                table: "sales_order_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "item_id",
                table: "sales_invoice_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "item_id",
                table: "purchase_order_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "warehouse_id",
                table: "goods_receipts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "batch_no",
                table: "goods_receipt_lines",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "expiry_date",
                table: "goods_receipt_lines",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "batch_no",
                table: "delivery_lines",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "cost_value",
                table: "delivery_lines",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "journal_id",
                table: "deliveries",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "warehouse_id",
                table: "deliveries",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "warehouse_id",
                table: "customer_notes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "cost_value",
                table: "customer_note_lines",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "item_id",
                table: "customer_note_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "inventory_valuation_method",
                table: "companies",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "WeightedAverage");

            migrationBuilder.AddColumn<bool>(
                name: "require_stock_adjustment_approval",
                table: "companies",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.CreateTable(
                name: "item_categories",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_item_categories", x => x.id);
                    table.ForeignKey(
                        name: "fk_item_categories_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "units",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    allows_fraction = table.Column<bool>(type: "boolean", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_units", x => x.id);
                    table.ForeignKey(
                        name: "fk_units_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "warehouses",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    address = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_warehouses", x => x.id);
                    table.ForeignKey(
                        name: "fk_warehouses_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_warehouses_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    barcode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    category_id = table.Column<Guid>(type: "uuid", nullable: true),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    hsn_code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    gst_rate = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    sales_rate = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    purchase_rate = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    track_batch = table.Column<bool>(type: "boolean", nullable: false),
                    track_expiry = table.Column<bool>(type: "boolean", nullable: false),
                    reorder_level = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    reorder_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    inventory_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cogs_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    income_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    expense_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_items", x => x.id);
                    table.CheckConstraint("ck_items", "gst_rate BETWEEN 0 AND 100 AND reorder_level >= 0 AND reorder_quantity >= 0 AND (sales_rate IS NULL OR sales_rate >= 0) AND (purchase_rate IS NULL OR purchase_rate >= 0) AND (NOT track_expiry OR track_batch) AND (type <> 'Stock' OR (inventory_account_id IS NOT NULL AND cogs_account_id IS NOT NULL)) AND (type <> 'Service' OR (NOT track_batch AND inventory_account_id IS NULL AND cogs_account_id IS NULL))");
                    table.ForeignKey(
                        name: "fk_items_accounts_cogs_account_id",
                        column: x => x.cogs_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_items_accounts_expense_account_id",
                        column: x => x.expense_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_items_accounts_income_account_id",
                        column: x => x.income_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_items_accounts_inventory_account_id",
                        column: x => x.inventory_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_items_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_items_item_categories_category_id",
                        column: x => x.category_id,
                        principalTable: "item_categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_items_units_unit_id",
                        column: x => x.unit_id,
                        principalTable: "units",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_adjustments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    adjustment_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    offset_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    total_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    submitted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_adjustments", x => x.id);
                    table.ForeignKey(
                        name: "fk_stock_adjustments_accounts_offset_account_id",
                        column: x => x.offset_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_adjustments_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_adjustments_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_adjustments_journals_journal_id",
                        column: x => x.journal_id,
                        principalTable: "journals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_adjustments_warehouses_warehouse_id",
                        column: x => x.warehouse_id,
                        principalTable: "warehouses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_transfers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    transfer_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    total_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    posted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_transfers", x => x.id);
                    table.CheckConstraint("ck_stock_transfers_warehouses", "from_warehouse_id <> to_warehouse_id");
                    table.ForeignKey(
                        name: "fk_stock_transfers_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_transfers_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_transfers_warehouses_from_warehouse_id",
                        column: x => x.from_warehouse_id,
                        principalTable: "warehouses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_transfers_warehouses_to_warehouse_id",
                        column: x => x.to_warehouse_id,
                        principalTable: "warehouses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_balances",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_balances", x => x.id);
                    table.CheckConstraint("ck_stock_balances", "quantity >= 0 AND value >= 0 AND (quantity <> 0 OR value = 0)");
                    table.ForeignKey(
                        name: "fk_stock_balances_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_balances_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_balances_warehouses_warehouse_id",
                        column: x => x.warehouse_id,
                        principalTable: "warehouses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_batches",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    batch_no = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    expiry_date = table.Column<DateOnly>(type: "date", nullable: true),
                    quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_batches", x => x.id);
                    table.CheckConstraint("ck_stock_batches", "quantity >= 0");
                    table.ForeignKey(
                        name: "fk_stock_batches_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_batches_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_batches_warehouses_warehouse_id",
                        column: x => x.warehouse_id,
                        principalTable: "warehouses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_movements",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    movement_date = table.Column<DateOnly>(type: "date", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    unit_cost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    batch_no = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    expiry_date = table.Column<DateOnly>(type: "date", nullable: true),
                    source_type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_line_id = table.Column<Guid>(type: "uuid", nullable: true),
                    source_number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    related_line_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reversal_of_id = table.Column<Guid>(type: "uuid", nullable: true),
                    balance_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    balance_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_movements", x => x.id);
                    table.CheckConstraint("ck_stock_movements", "quantity <> 0 AND unit_cost >= 0 AND sign(value) * sign(quantity) >= 0 AND balance_quantity >= 0 AND balance_value >= 0");
                    table.ForeignKey(
                        name: "fk_stock_movements_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_movements_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_movements_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_movements_stock_movements_reversal_of_id",
                        column: x => x.reversal_of_id,
                        principalTable: "stock_movements",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_movements_warehouses_warehouse_id",
                        column: x => x.warehouse_id,
                        principalTable: "warehouses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_adjustment_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    adjustment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    unit_cost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    batch_no = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    expiry_date = table.Column<DateOnly>(type: "date", nullable: true),
                    book_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                    posted_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    posted_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_adjustment_lines", x => x.id);
                    table.CheckConstraint("ck_stock_adjustment_lines", "quantity >= 0 AND (unit_cost IS NULL OR unit_cost >= 0)");
                    table.ForeignKey(
                        name: "fk_stock_adjustment_lines_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_adjustment_lines_stock_adjustments_adjustment_id",
                        column: x => x.adjustment_id,
                        principalTable: "stock_adjustments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "stock_transfer_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    transfer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    batch_no = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    posted_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_transfer_lines", x => x.id);
                    table.CheckConstraint("ck_stock_transfer_lines", "quantity > 0");
                    table.ForeignKey(
                        name: "fk_stock_transfer_lines_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_transfer_lines_stock_transfers_transfer_id",
                        column: x => x.transfer_id,
                        principalTable: "stock_transfers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "stock_layers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    movement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    layer_date = table.Column<DateOnly>(type: "date", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    remaining_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    remaining_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_layers", x => x.id);
                    table.CheckConstraint("ck_stock_layers", "quantity > 0 AND remaining_quantity >= 0 AND remaining_quantity <= quantity AND remaining_value >= 0 AND (remaining_quantity <> 0 OR remaining_value = 0)");
                    table.ForeignKey(
                        name: "fk_stock_layers_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_layers_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_layers_stock_movements_movement_id",
                        column: x => x.movement_id,
                        principalTable: "stock_movements",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_layers_warehouses_warehouse_id",
                        column: x => x.warehouse_id,
                        principalTable: "warehouses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_layer_consumptions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    movement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    layer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_layer_consumptions", x => x.id);
                    table.CheckConstraint("ck_stock_layer_consumptions", "quantity > 0 AND value >= 0");
                    table.ForeignKey(
                        name: "fk_stock_layer_consumptions_stock_layers_layer_id",
                        column: x => x.layer_id,
                        principalTable: "stock_layers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_layer_consumptions_stock_movements_movement_id",
                        column: x => x.movement_id,
                        principalTable: "stock_movements",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_sales_quotation_lines_item_id",
                table: "sales_quotation_lines",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_sales_order_lines_item_id",
                table: "sales_order_lines",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_sales_invoice_lines_item_id",
                table: "sales_invoice_lines",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_order_lines_item_id",
                table: "purchase_order_lines",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_goods_receipts_warehouse_id",
                table: "goods_receipts",
                column: "warehouse_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_delivery_lines_qty",
                table: "delivery_lines",
                sql: "quantity > 0 AND invoiced_quantity >= 0 AND invoiced_quantity <= quantity AND cost_value >= 0");

            migrationBuilder.CreateIndex(
                name: "ix_deliveries_journal_id",
                table: "deliveries",
                column: "journal_id");

            migrationBuilder.CreateIndex(
                name: "ix_deliveries_warehouse_id",
                table: "deliveries",
                column: "warehouse_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_notes_warehouse_id",
                table: "customer_notes",
                column: "warehouse_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_note_lines_item_id",
                table: "customer_note_lines",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_item_categories_company_id_code",
                table: "item_categories",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_items_category_id",
                table: "items",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "ix_items_cogs_account_id",
                table: "items",
                column: "cogs_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_items_company_id_barcode",
                table: "items",
                columns: new[] { "company_id", "barcode" },
                unique: true,
                filter: "barcode IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_items_company_id_code",
                table: "items",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_items_company_id_name",
                table: "items",
                columns: new[] { "company_id", "name" });

            migrationBuilder.CreateIndex(
                name: "ix_items_expense_account_id",
                table: "items",
                column: "expense_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_items_income_account_id",
                table: "items",
                column: "income_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_items_inventory_account_id",
                table: "items",
                column: "inventory_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_items_unit_id",
                table: "items",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_adjustment_lines_adjustment_id_line_no",
                table: "stock_adjustment_lines",
                columns: new[] { "adjustment_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_adjustment_lines_item_id",
                table: "stock_adjustment_lines",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_adjustments_branch_id",
                table: "stock_adjustments",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_adjustments_company_id_idempotency_key",
                table: "stock_adjustments",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_adjustments_company_id_number",
                table: "stock_adjustments",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_adjustments_company_id_status",
                table: "stock_adjustments",
                columns: new[] { "company_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_adjustments_journal_id",
                table: "stock_adjustments",
                column: "journal_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_adjustments_offset_account_id",
                table: "stock_adjustments",
                column: "offset_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_adjustments_warehouse_id",
                table: "stock_adjustments",
                column: "warehouse_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_balances_company_id_warehouse_id",
                table: "stock_balances",
                columns: new[] { "company_id", "warehouse_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_balances_item_id_warehouse_id",
                table: "stock_balances",
                columns: new[] { "item_id", "warehouse_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_balances_warehouse_id",
                table: "stock_balances",
                column: "warehouse_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_batches_company_id_expiry_date",
                table: "stock_batches",
                columns: new[] { "company_id", "expiry_date" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_batches_item_id_warehouse_id_batch_no",
                table: "stock_batches",
                columns: new[] { "item_id", "warehouse_id", "batch_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_batches_warehouse_id",
                table: "stock_batches",
                column: "warehouse_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_layer_consumptions_layer_id",
                table: "stock_layer_consumptions",
                column: "layer_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_layer_consumptions_movement_id",
                table: "stock_layer_consumptions",
                column: "movement_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_layers_company_id",
                table: "stock_layers",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_layers_item_id_warehouse_id_layer_date_sequence",
                table: "stock_layers",
                columns: new[] { "item_id", "warehouse_id", "layer_date", "sequence" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_layers_movement_id",
                table: "stock_layers",
                column: "movement_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_layers_warehouse_id",
                table: "stock_layers",
                column: "warehouse_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_branch_id",
                table: "stock_movements",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_company_id_item_id_warehouse_id_movement_da",
                table: "stock_movements",
                columns: new[] { "company_id", "item_id", "warehouse_id", "movement_date", "sequence" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_company_id_movement_date",
                table: "stock_movements",
                columns: new[] { "company_id", "movement_date" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_item_id",
                table: "stock_movements",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_related_line_id",
                table: "stock_movements",
                column: "related_line_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_reversal_of_id",
                table: "stock_movements",
                column: "reversal_of_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_sequence",
                table: "stock_movements",
                column: "sequence",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_source_type_source_id",
                table: "stock_movements",
                columns: new[] { "source_type", "source_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_warehouse_id",
                table: "stock_movements",
                column: "warehouse_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_transfer_lines_item_id",
                table: "stock_transfer_lines",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_transfer_lines_transfer_id_line_no",
                table: "stock_transfer_lines",
                columns: new[] { "transfer_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_transfers_branch_id",
                table: "stock_transfers",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_transfers_company_id_idempotency_key",
                table: "stock_transfers",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_transfers_company_id_number",
                table: "stock_transfers",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_transfers_from_warehouse_id",
                table: "stock_transfers",
                column: "from_warehouse_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_transfers_to_warehouse_id",
                table: "stock_transfers",
                column: "to_warehouse_id");

            migrationBuilder.CreateIndex(
                name: "ix_units_company_id_code",
                table: "units",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_warehouses_branch_id",
                table: "warehouses",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_warehouses_company_id_code",
                table: "warehouses",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_customer_note_lines_items_item_id",
                table: "customer_note_lines",
                column: "item_id",
                principalTable: "items",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_customer_notes_warehouses_warehouse_id",
                table: "customer_notes",
                column: "warehouse_id",
                principalTable: "warehouses",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_deliveries_journals_journal_id",
                table: "deliveries",
                column: "journal_id",
                principalTable: "journals",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_deliveries_warehouses_warehouse_id",
                table: "deliveries",
                column: "warehouse_id",
                principalTable: "warehouses",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_goods_receipts_warehouses_warehouse_id",
                table: "goods_receipts",
                column: "warehouse_id",
                principalTable: "warehouses",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_purchase_order_lines_items_item_id",
                table: "purchase_order_lines",
                column: "item_id",
                principalTable: "items",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_sales_invoice_lines_items_item_id",
                table: "sales_invoice_lines",
                column: "item_id",
                principalTable: "items",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_sales_order_lines_items_item_id",
                table: "sales_order_lines",
                column: "item_id",
                principalTable: "items",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_sales_quotation_lines_items_item_id",
                table: "sales_quotation_lines",
                column: "item_id",
                principalTable: "items",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Existing companies: classify the untouched seeded COGS ledger, add the inventory-adjustments ledger, and grant the
            // new permissions to the built-in Administrator role. Additive only; ledgers a user has changed are left alone.
            migrationBuilder.Sql("""
                UPDATE accounts a SET subtype = 'CostOfGoodsSold'
                WHERE a.code = '5100' AND a.is_system AND a.subtype = 'None' AND a.type = 'Expense' AND NOT a.is_group
                  AND NOT EXISTS (SELECT 1 FROM accounts b WHERE b.company_id = a.company_id AND b.subtype = 'CostOfGoodsSold');

                INSERT INTO accounts (id, company_id, code, name, type, subtype, parent_id, is_group, is_system, is_active, created_at)
                SELECT gen_random_uuid(), c.id, '5110', 'Inventory Adjustments', 'Expense', 'InventoryAdjustment', p.id, false, true, true, now()
                FROM companies c
                JOIN accounts p ON p.company_id = c.id AND p.code = '5000' AND p.is_group
                WHERE NOT EXISTS (SELECT 1 FROM accounts x WHERE x.company_id = c.id AND (x.code = '5110' OR x.subtype = 'InventoryAdjustment'));

                INSERT INTO role_permissions (role_id, permission)
                SELECT r.id, p.permission
                FROM roles r
                CROSS JOIN (VALUES ('inventory.view'),('items.manage'),('inventory.adjust'),('inventory.approve'),('inventory.transfer')) AS p(permission)
                WHERE r.is_system AND r.name = 'Administrator'
                ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_customer_note_lines_items_item_id",
                table: "customer_note_lines");

            migrationBuilder.DropForeignKey(
                name: "fk_customer_notes_warehouses_warehouse_id",
                table: "customer_notes");

            migrationBuilder.DropForeignKey(
                name: "fk_deliveries_journals_journal_id",
                table: "deliveries");

            migrationBuilder.DropForeignKey(
                name: "fk_deliveries_warehouses_warehouse_id",
                table: "deliveries");

            migrationBuilder.DropForeignKey(
                name: "fk_goods_receipts_warehouses_warehouse_id",
                table: "goods_receipts");

            migrationBuilder.DropForeignKey(
                name: "fk_purchase_order_lines_items_item_id",
                table: "purchase_order_lines");

            migrationBuilder.DropForeignKey(
                name: "fk_sales_invoice_lines_items_item_id",
                table: "sales_invoice_lines");

            migrationBuilder.DropForeignKey(
                name: "fk_sales_order_lines_items_item_id",
                table: "sales_order_lines");

            migrationBuilder.DropForeignKey(
                name: "fk_sales_quotation_lines_items_item_id",
                table: "sales_quotation_lines");

            migrationBuilder.DropTable(
                name: "stock_adjustment_lines");

            migrationBuilder.DropTable(
                name: "stock_balances");

            migrationBuilder.DropTable(
                name: "stock_batches");

            migrationBuilder.DropTable(
                name: "stock_layer_consumptions");

            migrationBuilder.DropTable(
                name: "stock_transfer_lines");

            migrationBuilder.DropTable(
                name: "stock_adjustments");

            migrationBuilder.DropTable(
                name: "stock_layers");

            migrationBuilder.DropTable(
                name: "stock_transfers");

            migrationBuilder.DropTable(
                name: "stock_movements");

            migrationBuilder.DropTable(
                name: "items");

            migrationBuilder.DropTable(
                name: "warehouses");

            migrationBuilder.DropTable(
                name: "item_categories");

            migrationBuilder.DropTable(
                name: "units");

            migrationBuilder.DropIndex(
                name: "ix_sales_quotation_lines_item_id",
                table: "sales_quotation_lines");

            migrationBuilder.DropIndex(
                name: "ix_sales_order_lines_item_id",
                table: "sales_order_lines");

            migrationBuilder.DropIndex(
                name: "ix_sales_invoice_lines_item_id",
                table: "sales_invoice_lines");

            migrationBuilder.DropIndex(
                name: "ix_purchase_order_lines_item_id",
                table: "purchase_order_lines");

            migrationBuilder.DropIndex(
                name: "ix_goods_receipts_warehouse_id",
                table: "goods_receipts");

            migrationBuilder.DropCheckConstraint(
                name: "ck_delivery_lines_qty",
                table: "delivery_lines");

            migrationBuilder.DropIndex(
                name: "ix_deliveries_journal_id",
                table: "deliveries");

            migrationBuilder.DropIndex(
                name: "ix_deliveries_warehouse_id",
                table: "deliveries");

            migrationBuilder.DropIndex(
                name: "ix_customer_notes_warehouse_id",
                table: "customer_notes");

            migrationBuilder.DropIndex(
                name: "ix_customer_note_lines_item_id",
                table: "customer_note_lines");

            migrationBuilder.DropColumn(
                name: "item_id",
                table: "sales_quotation_lines");

            migrationBuilder.DropColumn(
                name: "item_id",
                table: "sales_order_lines");

            migrationBuilder.DropColumn(
                name: "item_id",
                table: "sales_invoice_lines");

            migrationBuilder.DropColumn(
                name: "item_id",
                table: "purchase_order_lines");

            migrationBuilder.DropColumn(
                name: "warehouse_id",
                table: "goods_receipts");

            migrationBuilder.DropColumn(
                name: "batch_no",
                table: "goods_receipt_lines");

            migrationBuilder.DropColumn(
                name: "expiry_date",
                table: "goods_receipt_lines");

            migrationBuilder.DropColumn(
                name: "batch_no",
                table: "delivery_lines");

            migrationBuilder.DropColumn(
                name: "cost_value",
                table: "delivery_lines");

            migrationBuilder.DropColumn(
                name: "journal_id",
                table: "deliveries");

            migrationBuilder.DropColumn(
                name: "warehouse_id",
                table: "deliveries");

            migrationBuilder.DropColumn(
                name: "warehouse_id",
                table: "customer_notes");

            migrationBuilder.DropColumn(
                name: "cost_value",
                table: "customer_note_lines");

            migrationBuilder.DropColumn(
                name: "item_id",
                table: "customer_note_lines");

            migrationBuilder.DropColumn(
                name: "inventory_valuation_method",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "require_stock_adjustment_approval",
                table: "companies");

            migrationBuilder.AddCheckConstraint(
                name: "ck_delivery_lines_qty",
                table: "delivery_lines",
                sql: "quantity > 0 AND invoiced_quantity >= 0 AND invoiced_quantity <= quantity");
        }
    }
}
