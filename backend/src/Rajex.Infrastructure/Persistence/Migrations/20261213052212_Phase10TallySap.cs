using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase10TallySap : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "currency_code",
                table: "supplier_invoices",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "exchange_rate",
                table: "supplier_invoices",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: false,
                defaultValue: 1m);

            migrationBuilder.AddColumn<bool>(
                name: "is_reverse_charge",
                table: "supplier_invoices",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "currency_code",
                table: "sales_invoices",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "exchange_rate",
                table: "sales_invoices",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: false,
                defaultValue: 1m);

            migrationBuilder.AddColumn<decimal>(
                name: "tcs_amount",
                table: "sales_invoices",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "tcs_rate",
                table: "sales_invoices",
                type: "numeric(6,3)",
                precision: 6,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "tcs_section",
                table: "sales_invoices",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "default_bin_id",
                table: "items",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "price_list_id",
                table: "customers",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "approval_workflows",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    min_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    max_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_approval_workflows", x => x.id);
                    table.CheckConstraint("ck_approval_workflows", "min_amount >= 0 AND (max_amount IS NULL OR max_amount >= min_amount)");
                    table.ForeignKey(
                        name: "fk_approval_workflows_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "boms",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    finished_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    output_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    uom = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    standard_overhead = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_boms", x => x.id);
                    table.CheckConstraint("ck_boms", "output_quantity > 0 AND standard_overhead >= 0");
                    table.ForeignKey(
                        name: "fk_boms_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_boms_items_finished_item_id",
                        column: x => x.finished_item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "company_currencies",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    symbol = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    decimal_places = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_company_currencies", x => x.id);
                    table.CheckConstraint("ck_company_currencies", "decimal_places BETWEEN 0 AND 4");
                    table.ForeignKey(
                        name: "fk_company_currencies_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "exchange_rates",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    currency_code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    effective_date = table.Column<DateOnly>(type: "date", nullable: false),
                    rate_to_base = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    notes = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_exchange_rates", x => x.id);
                    table.CheckConstraint("ck_exchange_rates", "rate_to_base > 0");
                    table.ForeignKey(
                        name: "fk_exchange_rates_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "price_lists",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    valid_from = table.Column<DateOnly>(type: "date", nullable: true),
                    valid_to = table.Column<DateOnly>(type: "date", nullable: true),
                    is_default = table.Column<bool>(type: "boolean", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_price_lists", x => x.id);
                    table.ForeignKey(
                        name: "fk_price_lists_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "warehouse_bins",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    zone = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    aisle = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    rack = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    bin = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    max_capacity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    notes = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_warehouse_bins", x => x.id);
                    table.CheckConstraint("ck_warehouse_bins", "max_capacity IS NULL OR max_capacity > 0");
                    table.ForeignKey(
                        name: "fk_warehouse_bins_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_warehouse_bins_warehouses_warehouse_id",
                        column: x => x.warehouse_id,
                        principalTable: "warehouses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "approval_workflow_steps",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workflow_id = table.Column<Guid>(type: "uuid", nullable: false),
                    step_order = table.Column<int>(type: "integer", nullable: false),
                    role_id = table.Column<Guid>(type: "uuid", nullable: false),
                    label = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_approval_workflow_steps", x => x.id);
                    table.CheckConstraint("ck_approval_workflow_steps", "step_order > 0");
                    table.ForeignKey(
                        name: "fk_approval_workflow_steps_approval_workflows_workflow_id",
                        column: x => x.workflow_id,
                        principalTable: "approval_workflows",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_approval_workflow_steps_roles_role_id",
                        column: x => x.role_id,
                        principalTable: "roles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "document_approval_records",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entity_type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    entity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    workflow_id = table.Column<Guid>(type: "uuid", nullable: false),
                    step_order = table.Column<int>(type: "integer", nullable: false),
                    role_id = table.Column<Guid>(type: "uuid", nullable: false),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: false),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    decision = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    comment = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_document_approval_records", x => x.id);
                    table.ForeignKey(
                        name: "fk_document_approval_records_approval_workflows_workflow_id",
                        column: x => x.workflow_id,
                        principalTable: "approval_workflows",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_document_approval_records_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_document_approval_records_roles_role_id",
                        column: x => x.role_id,
                        principalTable: "roles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "bom_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    bom_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    component_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    scrap_percent = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false),
                    notes = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bom_lines", x => x.id);
                    table.CheckConstraint("ck_bom_lines", "quantity > 0 AND scrap_percent >= 0 AND scrap_percent < 100");
                    table.ForeignKey(
                        name: "fk_bom_lines_boms_bom_id",
                        column: x => x.bom_id,
                        principalTable: "boms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_bom_lines_items_component_item_id",
                        column: x => x.component_item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "production_orders",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    bom_id = table.Column<Guid>(type: "uuid", nullable: false),
                    finished_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    target_warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_date = table.Column<DateOnly>(type: "date", nullable: false),
                    planned_date = table.Column<DateOnly>(type: "date", nullable: true),
                    completed_date = table.Column<DateOnly>(type: "date", nullable: true),
                    planned_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    completed_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    scrap_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    overhead_cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    overhead_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    actual_material_cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    total_production_cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    finished_batch_no = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    finished_expiry_date = table.Column<DateOnly>(type: "date", nullable: true),
                    finished_serial_nos = table.Column<List<string>>(type: "text[]", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    issue_journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    completion_journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_production_orders", x => x.id);
                    table.CheckConstraint("ck_production_orders", "planned_quantity > 0 AND completed_quantity >= 0 AND scrap_quantity >= 0 AND overhead_cost >= 0 AND actual_material_cost >= 0 AND total_production_cost >= 0");
                    table.ForeignKey(
                        name: "fk_production_orders_accounts_overhead_account_id",
                        column: x => x.overhead_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_production_orders_boms_bom_id",
                        column: x => x.bom_id,
                        principalTable: "boms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_production_orders_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_production_orders_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_production_orders_items_finished_item_id",
                        column: x => x.finished_item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_production_orders_warehouses_source_warehouse_id",
                        column: x => x.source_warehouse_id,
                        principalTable: "warehouses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_production_orders_warehouses_target_warehouse_id",
                        column: x => x.target_warehouse_id,
                        principalTable: "warehouses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "price_list_items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    price_list_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    min_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    rate = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    discount_percent = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_price_list_items", x => x.id);
                    table.CheckConstraint("ck_price_list_items", "min_quantity >= 0 AND rate >= 0 AND discount_percent >= 0 AND discount_percent <= 100");
                    table.ForeignKey(
                        name: "fk_price_list_items_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_price_list_items_price_lists_price_list_id",
                        column: x => x.price_list_id,
                        principalTable: "price_lists",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "production_order_components",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    production_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    component_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    planned_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    issued_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    batch_no = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    serial_nos = table.Column<List<string>>(type: "text[]", nullable: false),
                    actual_cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_production_order_components", x => x.id);
                    table.CheckConstraint("ck_production_order_components", "planned_quantity > 0 AND issued_quantity >= 0 AND actual_cost >= 0");
                    table.ForeignKey(
                        name: "fk_production_order_components_items_component_item_id",
                        column: x => x.component_item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_production_order_components_production_orders_production_or",
                        column: x => x.production_order_id,
                        principalTable: "production_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_items_default_bin_id",
                table: "items",
                column: "default_bin_id");

            migrationBuilder.CreateIndex(
                name: "ix_customers_price_list_id",
                table: "customers",
                column: "price_list_id");

            migrationBuilder.CreateIndex(
                name: "ix_approval_workflow_steps_role_id",
                table: "approval_workflow_steps",
                column: "role_id");

            migrationBuilder.CreateIndex(
                name: "ix_approval_workflow_steps_workflow_id_step_order",
                table: "approval_workflow_steps",
                columns: new[] { "workflow_id", "step_order" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_approval_workflows_company_id_document_type_name",
                table: "approval_workflows",
                columns: new[] { "company_id", "document_type", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bom_lines_bom_id_line_no",
                table: "bom_lines",
                columns: new[] { "bom_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bom_lines_component_item_id",
                table: "bom_lines",
                column: "component_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_boms_company_id_code",
                table: "boms",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_boms_finished_item_id",
                table: "boms",
                column: "finished_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_company_currencies_company_id_code",
                table: "company_currencies",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_document_approval_records_company_id_entity_type_entity_id_",
                table: "document_approval_records",
                columns: new[] { "company_id", "entity_type", "entity_id", "step_order" });

            migrationBuilder.CreateIndex(
                name: "ix_document_approval_records_role_id",
                table: "document_approval_records",
                column: "role_id");

            migrationBuilder.CreateIndex(
                name: "ix_document_approval_records_workflow_id",
                table: "document_approval_records",
                column: "workflow_id");

            migrationBuilder.CreateIndex(
                name: "ix_exchange_rates_company_id_currency_code_effective_date",
                table: "exchange_rates",
                columns: new[] { "company_id", "currency_code", "effective_date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_price_list_items_item_id",
                table: "price_list_items",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_price_list_items_price_list_id_item_id_min_quantity",
                table: "price_list_items",
                columns: new[] { "price_list_id", "item_id", "min_quantity" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_price_lists_company_id_code",
                table: "price_lists",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_production_order_components_component_item_id",
                table: "production_order_components",
                column: "component_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_production_order_components_production_order_id_line_no",
                table: "production_order_components",
                columns: new[] { "production_order_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_production_orders_bom_id",
                table: "production_orders",
                column: "bom_id");

            migrationBuilder.CreateIndex(
                name: "ix_production_orders_branch_id",
                table: "production_orders",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_production_orders_company_id_idempotency_key",
                table: "production_orders",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_production_orders_company_id_number",
                table: "production_orders",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_production_orders_company_id_status_order_date",
                table: "production_orders",
                columns: new[] { "company_id", "status", "order_date" });

            migrationBuilder.CreateIndex(
                name: "ix_production_orders_finished_item_id",
                table: "production_orders",
                column: "finished_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_production_orders_overhead_account_id",
                table: "production_orders",
                column: "overhead_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_production_orders_source_warehouse_id",
                table: "production_orders",
                column: "source_warehouse_id");

            migrationBuilder.CreateIndex(
                name: "ix_production_orders_target_warehouse_id",
                table: "production_orders",
                column: "target_warehouse_id");

            migrationBuilder.CreateIndex(
                name: "ix_warehouse_bins_company_id",
                table: "warehouse_bins",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_warehouse_bins_warehouse_id_code",
                table: "warehouse_bins",
                columns: new[] { "warehouse_id", "code" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_customers_price_lists_price_list_id",
                table: "customers",
                column: "price_list_id",
                principalTable: "price_lists",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_items_warehouse_bins_default_bin_id",
                table: "items",
                column: "default_bin_id",
                principalTable: "warehouse_bins",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.Sql("""
                -- Phase 10 system ledgers for existing companies: WIP (1148), TCS Payable (2135), Forex Gain/Loss (4310).
                INSERT INTO accounts (id, company_id, code, name, type, subtype, parent_id, is_group, is_system, is_active, created_at)
                SELECT gen_random_uuid(), c.id, '1148', 'Work in Progress (Manufacturing)', 'Asset', 'WorkInProgress', p.id, false, true, true, now()
                FROM companies c
                JOIN accounts p ON p.company_id = c.id AND p.code = '1100' AND p.is_group
                WHERE NOT EXISTS (SELECT 1 FROM accounts x WHERE x.company_id = c.id AND (x.code = '1148' OR x.subtype = 'WorkInProgress'));

                INSERT INTO accounts (id, company_id, code, name, type, subtype, parent_id, is_group, is_system, is_active, created_at)
                SELECT gen_random_uuid(), c.id, '2135', 'TCS Payable', 'Liability', 'TcsPayable', p.id, false, true, true, now()
                FROM companies c
                JOIN accounts p ON p.company_id = c.id AND p.code = '2100' AND p.is_group
                WHERE NOT EXISTS (SELECT 1 FROM accounts x WHERE x.company_id = c.id AND (x.code = '2135' OR x.subtype = 'TcsPayable'));

                INSERT INTO accounts (id, company_id, code, name, type, subtype, parent_id, is_group, is_system, is_active, created_at)
                SELECT gen_random_uuid(), c.id, '4310', 'Foreign Exchange Gain / Loss', 'Income', 'ForexGainLoss', p.id, false, true, true, now()
                FROM companies c
                JOIN accounts p ON p.company_id = c.id AND p.code = '4000' AND p.is_group
                WHERE NOT EXISTS (SELECT 1 FROM accounts x WHERE x.company_id = c.id AND (x.code = '4310' OR x.subtype = 'ForexGainLoss'));

                -- Update sales_invoices total check constraint to include TCS.
                ALTER TABLE sales_invoices DROP CONSTRAINT IF EXISTS ck_sales_invoices_total;
                ALTER TABLE sales_invoices ADD CONSTRAINT ck_sales_invoices_total
                    CHECK (total_amount = taxable_amount + cgst + sgst + igst + tcs_amount AND total_amount >= 0 AND tcs_amount >= 0 AND tcs_rate >= 0);

                -- Append-only integrity guard for multi-level approval records.
                CREATE OR REPLACE FUNCTION rajex_guard_approval_records() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'ledger_integrity: document approval records are append-only';
                END;
                $$;
                DROP TRIGGER IF EXISTS trg_document_approval_records_immutable ON document_approval_records;
                CREATE TRIGGER trg_document_approval_records_immutable
                    BEFORE UPDATE OR DELETE ON document_approval_records
                    FOR EACH ROW EXECUTE FUNCTION rajex_guard_approval_records();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE sales_invoices DROP CONSTRAINT IF EXISTS ck_sales_invoices_total;
                ALTER TABLE sales_invoices ADD CONSTRAINT ck_sales_invoices_total
                    CHECK (total_amount = taxable_amount + cgst + sgst + igst AND total_amount >= 0);
                DROP TRIGGER IF EXISTS trg_document_approval_records_immutable ON document_approval_records;
                DROP FUNCTION IF EXISTS rajex_guard_approval_records();
                """);

            migrationBuilder.DropForeignKey(
                name: "fk_customers_price_lists_price_list_id",
                table: "customers");

            migrationBuilder.DropForeignKey(
                name: "fk_items_warehouse_bins_default_bin_id",
                table: "items");

            migrationBuilder.DropTable(
                name: "approval_workflow_steps");

            migrationBuilder.DropTable(
                name: "bom_lines");

            migrationBuilder.DropTable(
                name: "company_currencies");

            migrationBuilder.DropTable(
                name: "document_approval_records");

            migrationBuilder.DropTable(
                name: "exchange_rates");

            migrationBuilder.DropTable(
                name: "price_list_items");

            migrationBuilder.DropTable(
                name: "production_order_components");

            migrationBuilder.DropTable(
                name: "warehouse_bins");

            migrationBuilder.DropTable(
                name: "approval_workflows");

            migrationBuilder.DropTable(
                name: "price_lists");

            migrationBuilder.DropTable(
                name: "production_orders");

            migrationBuilder.DropTable(
                name: "boms");

            migrationBuilder.DropIndex(
                name: "ix_items_default_bin_id",
                table: "items");

            migrationBuilder.DropIndex(
                name: "ix_customers_price_list_id",
                table: "customers");

            migrationBuilder.DropColumn(
                name: "currency_code",
                table: "supplier_invoices");

            migrationBuilder.DropColumn(
                name: "exchange_rate",
                table: "supplier_invoices");

            migrationBuilder.DropColumn(
                name: "is_reverse_charge",
                table: "supplier_invoices");

            migrationBuilder.DropColumn(
                name: "currency_code",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "exchange_rate",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "tcs_amount",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "tcs_rate",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "tcs_section",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "default_bin_id",
                table: "items");

            migrationBuilder.DropColumn(
                name: "price_list_id",
                table: "customers");
        }
    }
}
