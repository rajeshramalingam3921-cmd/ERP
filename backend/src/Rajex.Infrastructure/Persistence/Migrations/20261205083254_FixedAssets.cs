using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FixedAssets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "asset_categories",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    asset_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    accumulated_depreciation_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    depreciation_expense_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    disposal_gain_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    disposal_loss_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    default_method = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    default_useful_life_months = table.Column<int>(type: "integer", nullable: true),
                    default_wdv_rate = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: true),
                    default_residual_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false),
                    tax_half_rate_days_threshold = table.Column<int>(type: "integer", nullable: true),
                    tax_opening_wdv = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    tax_opening_year_start = table.Column<DateOnly>(type: "date", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_asset_categories", x => x.id);
                    table.CheckConstraint("ck_asset_categories", "accumulated_depreciation_account_id <> asset_account_id AND default_residual_percent >= 0 AND default_residual_percent < 100 AND tax_opening_wdv >= 0 AND (default_useful_life_months IS NULL OR default_useful_life_months > 0) AND (default_wdv_rate IS NULL OR (default_wdv_rate > 0 AND default_wdv_rate <= 100)) AND (tax_half_rate_days_threshold IS NULL OR tax_half_rate_days_threshold > 0)");
                    table.ForeignKey(
                        name: "fk_asset_categories_accounts_accumulated_depreciation_account_",
                        column: x => x.accumulated_depreciation_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_categories_accounts_asset_account_id",
                        column: x => x.asset_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_categories_accounts_depreciation_expense_account_id",
                        column: x => x.depreciation_expense_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_categories_accounts_disposal_gain_account_id",
                        column: x => x.disposal_gain_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_categories_accounts_disposal_loss_account_id",
                        column: x => x.disposal_loss_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_categories_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "depreciation_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    month = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    journal_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    posted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reversal_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_depreciation_runs", x => x.id);
                    table.CheckConstraint("ck_depreciation_runs", "extract(day from month) = 1 AND total >= 0 AND ((status = 'Draft') = (posted_at IS NULL))");
                    table.ForeignKey(
                        name: "fk_depreciation_runs_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "asset_category_tax_rates",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    rate = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_asset_category_tax_rates", x => x.id);
                    table.CheckConstraint("ck_asset_category_tax_rates", "rate >= 0 AND rate <= 100");
                    table.ForeignKey(
                        name: "fk_asset_category_tax_rates_asset_categories_asset_category_id",
                        column: x => x.asset_category_id,
                        principalTable: "asset_categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "fixed_assets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    serial_number = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    location = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    custodian_id = table.Column<Guid>(type: "uuid", nullable: true),
                    supplier_id = table.Column<Guid>(type: "uuid", nullable: true),
                    acquisition_date = table.Column<DateOnly>(type: "date", nullable: true),
                    capitalisation_date = table.Column<DateOnly>(type: "date", nullable: true),
                    cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    accumulated_depreciation = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    residual_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    method = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    useful_life_months = table.Column<int>(type: "integer", nullable: true),
                    wdv_rate = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: true),
                    depreciated_to = table.Column<DateOnly>(type: "date", nullable: true),
                    months_depreciated = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    disposal_date = table.Column<DateOnly>(type: "date", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fixed_assets", x => x.id);
                    table.CheckConstraint("ck_fixed_assets", "cost >= 0 AND residual_value >= 0 AND accumulated_depreciation >= 0 AND accumulated_depreciation <= cost AND months_depreciated >= 0 AND (useful_life_months IS NULL OR useful_life_months > 0) AND (wdv_rate IS NULL OR (wdv_rate > 0 AND wdv_rate <= 100)) AND (depreciated_to IS NULL OR extract(day from depreciated_to) = 1) AND (status = 'Draft' OR capitalisation_date IS NOT NULL) AND ((status = 'Disposed') = (disposal_date IS NOT NULL))");
                    table.ForeignKey(
                        name: "fk_fixed_assets_asset_categories_category_id",
                        column: x => x.category_id,
                        principalTable: "asset_categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_fixed_assets_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_fixed_assets_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_fixed_assets_employees_custodian_id",
                        column: x => x.custodian_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_fixed_assets_suppliers_supplier_id",
                        column: x => x.supplier_id,
                        principalTable: "suppliers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "asset_book_entries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    cost_change = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    depreciation_change = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    impairment_change = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    source_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_asset_book_entries", x => x.id);
                    table.ForeignKey(
                        name: "fk_asset_book_entries_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_book_entries_fixed_assets_asset_id",
                        column: x => x.asset_id,
                        principalTable: "fixed_assets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "asset_transactions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    credit_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    proceeds_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    expense_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    clearing_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    party_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    party_id = table.Column<Guid>(type: "uuid", nullable: true),
                    opening_accumulated = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    opening_depreciated_to = table.Column<DateOnly>(type: "date", nullable: true),
                    opening_months_depreciated = table.Column<int>(type: "integer", nullable: false),
                    to_branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    to_location = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    to_custodian_id = table.Column<Guid>(type: "uuid", nullable: true),
                    clear_custodian = table.Column<bool>(type: "boolean", nullable: false),
                    method = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    useful_life_months = table.Column<int>(type: "integer", nullable: true),
                    wdv_rate = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: true),
                    residual_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    depreciation_charged = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    gain_loss = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    journal_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    decision_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_asset_transactions", x => x.id);
                    table.CheckConstraint("ck_asset_transactions", "amount >= 0 AND opening_accumulated >= 0 AND opening_months_depreciated >= 0 AND ((status = 'Posted') = (decided_at IS NOT NULL) OR status IN ('Rejected', 'Cancelled'))");
                    table.ForeignKey(
                        name: "fk_asset_transactions_accounts_clearing_account_id",
                        column: x => x.clearing_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_transactions_accounts_credit_account_id",
                        column: x => x.credit_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_transactions_accounts_expense_account_id",
                        column: x => x.expense_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_transactions_accounts_proceeds_account_id",
                        column: x => x.proceeds_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_transactions_branches_to_branch_id",
                        column: x => x.to_branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_transactions_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_transactions_employees_to_custodian_id",
                        column: x => x.to_custodian_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_transactions_fixed_assets_asset_id",
                        column: x => x.asset_id,
                        principalTable: "fixed_assets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "depreciation_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    depreciation_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_month = table.Column<DateOnly>(type: "date", nullable: false),
                    months = table.Column<int>(type: "integer", nullable: false),
                    opening_nbv = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    previous_depreciated_to = table.Column<DateOnly>(type: "date", nullable: true),
                    previous_months_depreciated = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_depreciation_lines", x => x.id);
                    table.CheckConstraint("ck_depreciation_lines", "amount >= 0 AND months >= 0 AND extract(day from from_month) = 1");
                    table.ForeignKey(
                        name: "fk_depreciation_lines_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_depreciation_lines_depreciation_runs_depreciation_run_id",
                        column: x => x.depreciation_run_id,
                        principalTable: "depreciation_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_depreciation_lines_fixed_assets_asset_id",
                        column: x => x.asset_id,
                        principalTable: "fixed_assets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_asset_book_entries_asset_id_date",
                table: "asset_book_entries",
                columns: new[] { "asset_id", "date" });

            migrationBuilder.CreateIndex(
                name: "ix_asset_book_entries_company_id",
                table: "asset_book_entries",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_book_entries_source_type_source_id",
                table: "asset_book_entries",
                columns: new[] { "source_type", "source_id" });

            migrationBuilder.CreateIndex(
                name: "ix_asset_categories_accumulated_depreciation_account_id",
                table: "asset_categories",
                column: "accumulated_depreciation_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_categories_asset_account_id",
                table: "asset_categories",
                column: "asset_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_categories_company_id_code",
                table: "asset_categories",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_asset_categories_depreciation_expense_account_id",
                table: "asset_categories",
                column: "depreciation_expense_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_categories_disposal_gain_account_id",
                table: "asset_categories",
                column: "disposal_gain_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_categories_disposal_loss_account_id",
                table: "asset_categories",
                column: "disposal_loss_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_category_tax_rates_asset_category_id_effective_from",
                table: "asset_category_tax_rates",
                columns: new[] { "asset_category_id", "effective_from" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_asset_transactions_asset_id_date",
                table: "asset_transactions",
                columns: new[] { "asset_id", "date" });

            migrationBuilder.CreateIndex(
                name: "ix_asset_transactions_clearing_account_id",
                table: "asset_transactions",
                column: "clearing_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_transactions_company_id_idempotency_key",
                table: "asset_transactions",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_asset_transactions_company_id_status",
                table: "asset_transactions",
                columns: new[] { "company_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_asset_transactions_credit_account_id",
                table: "asset_transactions",
                column: "credit_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_transactions_expense_account_id",
                table: "asset_transactions",
                column: "expense_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_transactions_one_pending",
                table: "asset_transactions",
                column: "asset_id",
                unique: true,
                filter: "status = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "ix_asset_transactions_proceeds_account_id",
                table: "asset_transactions",
                column: "proceeds_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_transactions_to_branch_id",
                table: "asset_transactions",
                column: "to_branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_transactions_to_custodian_id",
                table: "asset_transactions",
                column: "to_custodian_id");

            migrationBuilder.CreateIndex(
                name: "ix_depreciation_lines_asset_id",
                table: "depreciation_lines",
                column: "asset_id");

            migrationBuilder.CreateIndex(
                name: "ix_depreciation_lines_branch_id",
                table: "depreciation_lines",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_depreciation_lines_depreciation_run_id_asset_id",
                table: "depreciation_lines",
                columns: new[] { "depreciation_run_id", "asset_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_depreciation_runs_company_id_idempotency_key",
                table: "depreciation_runs",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_depreciation_runs_company_id_month",
                table: "depreciation_runs",
                columns: new[] { "company_id", "month" },
                unique: true,
                filter: "status <> 'Reversed'");

            migrationBuilder.CreateIndex(
                name: "ix_depreciation_runs_one_draft",
                table: "depreciation_runs",
                column: "company_id",
                unique: true,
                filter: "status = 'Draft'");

            migrationBuilder.CreateIndex(
                name: "ix_fixed_assets_branch_id",
                table: "fixed_assets",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_fixed_assets_category_id",
                table: "fixed_assets",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "ix_fixed_assets_company_id_code",
                table: "fixed_assets",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_fixed_assets_company_id_status",
                table: "fixed_assets",
                columns: new[] { "company_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_fixed_assets_custodian_id",
                table: "fixed_assets",
                column: "custodian_id");

            migrationBuilder.CreateIndex(
                name: "ix_fixed_assets_supplier_id",
                table: "fixed_assets",
                column: "supplier_id");

            migrationBuilder.Sql("""
                CREATE TRIGGER trg_asset_book_entries_append_only BEFORE UPDATE OR DELETE ON asset_book_entries FOR EACH ROW EXECUTE FUNCTION rajex_guard_append_only();

                CREATE OR REPLACE FUNCTION rajex_guard_depreciation_lines() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM depreciation_runs r WHERE r.id = OLD.depreciation_run_id AND r.status <> 'Draft') THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of a posted depreciation run cannot be changed';
                    END IF;
                    IF TG_OP = 'UPDATE' THEN RETURN NEW; END IF;
                    RETURN OLD;
                END $$;
                CREATE TRIGGER trg_depreciation_lines_guard BEFORE UPDATE OR DELETE ON depreciation_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_depreciation_lines();

                INSERT INTO role_permissions (role_id, permission)
                SELECT r.id, p.permission
                FROM roles r
                CROSS JOIN (VALUES ('assets.view'),('assets.manage'),('assets.approve')) AS p(permission)
                WHERE r.is_system AND r.name = 'Administrator'
                ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM role_permissions WHERE permission IN ('assets.view', 'assets.manage', 'assets.approve');");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_depreciation_lines_guard ON depreciation_lines; DROP FUNCTION IF EXISTS rajex_guard_depreciation_lines();");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_asset_book_entries_append_only ON asset_book_entries;");
            migrationBuilder.DropTable(
                name: "asset_book_entries");

            migrationBuilder.DropTable(
                name: "asset_category_tax_rates");

            migrationBuilder.DropTable(
                name: "asset_transactions");

            migrationBuilder.DropTable(
                name: "depreciation_lines");

            migrationBuilder.DropTable(
                name: "depreciation_runs");

            migrationBuilder.DropTable(
                name: "fixed_assets");

            migrationBuilder.DropTable(
                name: "asset_categories");
        }
    }
}
