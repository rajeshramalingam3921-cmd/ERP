using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P9Accounting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "contra_vouchers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    voucher_date = table.Column<DateOnly>(type: "date", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    from_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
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
                    table.PrimaryKey("pk_contra_vouchers", x => x.id);
                    table.CheckConstraint("ck_contra_vouchers", "amount > 0 AND from_account_id <> to_account_id");
                    table.ForeignKey(
                        name: "fk_contra_vouchers_accounts_from_account_id",
                        column: x => x.from_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_contra_vouchers_accounts_to_account_id",
                        column: x => x.to_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_contra_vouchers_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_contra_vouchers_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_contra_vouchers_journals_journal_id",
                        column: x => x.journal_id,
                        principalTable: "journals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "customer_refunds",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    refund_date = table.Column<DateOnly>(type: "date", nullable: false),
                    source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    customer_receipt_id = table.Column<Guid>(type: "uuid", nullable: true),
                    customer_note_id = table.Column<Guid>(type: "uuid", nullable: true),
                    paid_from_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    submitted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_customer_refunds", x => x.id);
                    table.CheckConstraint("ck_customer_refunds", "amount > 0 AND ((source = 'Receipt' AND customer_receipt_id IS NOT NULL AND customer_note_id IS NULL) OR (source = 'CreditNote' AND customer_note_id IS NOT NULL AND customer_receipt_id IS NULL))");
                    table.ForeignKey(
                        name: "fk_customer_refunds_accounts_paid_from_account_id",
                        column: x => x.paid_from_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_customer_refunds_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_customer_refunds_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_customer_refunds_customer_notes_customer_note_id",
                        column: x => x.customer_note_id,
                        principalTable: "customer_notes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_customer_refunds_customer_receipts_customer_receipt_id",
                        column: x => x.customer_receipt_id,
                        principalTable: "customer_receipts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_customer_refunds_customers_customer_id",
                        column: x => x.customer_id,
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_customer_refunds_journals_journal_id",
                        column: x => x.journal_id,
                        principalTable: "journals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "supplier_debit_notes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    supplier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    supplier_invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    note_date = table.Column<DateOnly>(type: "date", nullable: false),
                    reason = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    reason_text = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: true),
                    is_inter_state = table.Column<bool>(type: "boolean", nullable: false),
                    taxable_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    cgst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    sgst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    igst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    total_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    tds_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    tds_base = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    submitted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_supplier_debit_notes", x => x.id);
                    table.CheckConstraint("ck_supplier_debit_notes_tds", "tds_amount >= 0 AND tds_base >= 0 AND tds_amount <= total_amount");
                    table.CheckConstraint("ck_supplier_debit_notes_total", "total_amount = taxable_amount + cgst + sgst + igst AND total_amount >= 0");
                    table.ForeignKey(
                        name: "fk_supplier_debit_notes_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_supplier_debit_notes_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_supplier_debit_notes_journals_journal_id",
                        column: x => x.journal_id,
                        principalTable: "journals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_supplier_debit_notes_supplier_invoices_supplier_invoice_id",
                        column: x => x.supplier_invoice_id,
                        principalTable: "supplier_invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_supplier_debit_notes_suppliers_supplier_id",
                        column: x => x.supplier_id,
                        principalTable: "suppliers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_supplier_debit_notes_warehouses_warehouse_id",
                        column: x => x.warehouse_id,
                        principalTable: "warehouses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "supplier_quotations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    supplier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requisition_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quotation_date = table.Column<DateOnly>(type: "date", nullable: false),
                    valid_until = table.Column<DateOnly>(type: "date", nullable: false),
                    supplier_reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    is_inter_state = table.Column<bool>(type: "boolean", nullable: false),
                    taxable_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    tax_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    total_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    terms = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    purchase_order_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    submitted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_supplier_quotations", x => x.id);
                    table.CheckConstraint("ck_supplier_quotations", "valid_until >= quotation_date AND total_amount = taxable_amount + tax_amount");
                    table.ForeignKey(
                        name: "fk_supplier_quotations_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_supplier_quotations_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_supplier_quotations_purchase_orders_purchase_order_id",
                        column: x => x.purchase_order_id,
                        principalTable: "purchase_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_supplier_quotations_purchase_requisitions_requisition_id",
                        column: x => x.requisition_id,
                        principalTable: "purchase_requisitions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_supplier_quotations_suppliers_supplier_id",
                        column: x => x.supplier_id,
                        principalTable: "suppliers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "supplier_debit_note_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    note_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    supplier_invoice_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    goods_receipt_line_id = table.Column<Guid>(type: "uuid", nullable: true),
                    item_id = table.Column<Guid>(type: "uuid", nullable: true),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    rate = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    taxable_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    gst_rate = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    cgst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    sgst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    igst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    cost_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_supplier_debit_note_lines", x => x.id);
                    table.CheckConstraint("ck_supplier_debit_note_lines", "quantity > 0 AND rate >= 0 AND gst_rate BETWEEN 0 AND 100 AND cost_value >= 0");
                    table.ForeignKey(
                        name: "fk_supplier_debit_note_lines_accounts_account_id",
                        column: x => x.account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_supplier_debit_note_lines_goods_receipt_lines_goods_receipt",
                        column: x => x.goods_receipt_line_id,
                        principalTable: "goods_receipt_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_supplier_debit_note_lines_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_supplier_debit_note_lines_supplier_debit_notes_note_id",
                        column: x => x.note_id,
                        principalTable: "supplier_debit_notes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_supplier_debit_note_lines_supplier_invoice_lines_supplier_i",
                        column: x => x.supplier_invoice_line_id,
                        principalTable: "supplier_invoice_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "supplier_quotation_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    quotation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    requisition_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: true),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    uom = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    rate = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    gst_rate = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    taxable_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    tax_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    delivery_days = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_supplier_quotation_lines", x => x.id);
                    table.CheckConstraint("ck_supplier_quotation_lines", "quantity > 0 AND rate >= 0 AND gst_rate BETWEEN 0 AND 100 AND delivery_days BETWEEN 0 AND 3650");
                    table.ForeignKey(
                        name: "fk_supplier_quotation_lines_accounts_account_id",
                        column: x => x.account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_supplier_quotation_lines_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_supplier_quotation_lines_purchase_requisition_lines_requisi",
                        column: x => x.requisition_line_id,
                        principalTable: "purchase_requisition_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_supplier_quotation_lines_supplier_quotations_quotation_id",
                        column: x => x.quotation_id,
                        principalTable: "supplier_quotations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_contra_vouchers_branch_id",
                table: "contra_vouchers",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_contra_vouchers_company_id_idempotency_key",
                table: "contra_vouchers",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_contra_vouchers_company_id_number",
                table: "contra_vouchers",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_contra_vouchers_company_id_status_voucher_date",
                table: "contra_vouchers",
                columns: new[] { "company_id", "status", "voucher_date" });

            migrationBuilder.CreateIndex(
                name: "ix_contra_vouchers_from_account_id",
                table: "contra_vouchers",
                column: "from_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_contra_vouchers_journal_id",
                table: "contra_vouchers",
                column: "journal_id");

            migrationBuilder.CreateIndex(
                name: "ix_contra_vouchers_to_account_id",
                table: "contra_vouchers",
                column: "to_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_refunds_branch_id",
                table: "customer_refunds",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_refunds_company_id_customer_id_status",
                table: "customer_refunds",
                columns: new[] { "company_id", "customer_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_customer_refunds_company_id_idempotency_key",
                table: "customer_refunds",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_customer_refunds_company_id_number",
                table: "customer_refunds",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_customer_refunds_customer_id",
                table: "customer_refunds",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_refunds_customer_note_id",
                table: "customer_refunds",
                column: "customer_note_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_refunds_customer_receipt_id",
                table: "customer_refunds",
                column: "customer_receipt_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_refunds_journal_id",
                table: "customer_refunds",
                column: "journal_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_refunds_paid_from_account_id",
                table: "customer_refunds",
                column: "paid_from_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_supplier_debit_note_lines_account_id",
                table: "supplier_debit_note_lines",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ix_supplier_debit_note_lines_goods_receipt_line_id",
                table: "supplier_debit_note_lines",
                column: "goods_receipt_line_id");

            migrationBuilder.CreateIndex(
                name: "ix_supplier_debit_note_lines_item_id",
                table: "supplier_debit_note_lines",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_supplier_debit_note_lines_note_id_line_no",
                table: "supplier_debit_note_lines",
                columns: new[] { "note_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_supplier_debit_note_lines_supplier_invoice_line_id",
                table: "supplier_debit_note_lines",
                column: "supplier_invoice_line_id");

            migrationBuilder.CreateIndex(
                name: "ix_supplier_debit_notes_branch_id",
                table: "supplier_debit_notes",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_supplier_debit_notes_company_id_idempotency_key",
                table: "supplier_debit_notes",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_supplier_debit_notes_company_id_number",
                table: "supplier_debit_notes",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_supplier_debit_notes_company_id_supplier_id_status",
                table: "supplier_debit_notes",
                columns: new[] { "company_id", "supplier_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_supplier_debit_notes_company_id_supplier_invoice_id",
                table: "supplier_debit_notes",
                columns: new[] { "company_id", "supplier_invoice_id" });

            migrationBuilder.CreateIndex(
                name: "ix_supplier_debit_notes_journal_id",
                table: "supplier_debit_notes",
                column: "journal_id");

            migrationBuilder.CreateIndex(
                name: "ix_supplier_debit_notes_supplier_id",
                table: "supplier_debit_notes",
                column: "supplier_id");

            migrationBuilder.CreateIndex(
                name: "ix_supplier_debit_notes_supplier_invoice_id",
                table: "supplier_debit_notes",
                column: "supplier_invoice_id");

            migrationBuilder.CreateIndex(
                name: "ix_supplier_debit_notes_warehouse_id",
                table: "supplier_debit_notes",
                column: "warehouse_id");

            migrationBuilder.CreateIndex(
                name: "ix_supplier_quotation_lines_account_id",
                table: "supplier_quotation_lines",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ix_supplier_quotation_lines_item_id",
                table: "supplier_quotation_lines",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_supplier_quotation_lines_quotation_id_line_no",
                table: "supplier_quotation_lines",
                columns: new[] { "quotation_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_supplier_quotation_lines_requisition_line_id",
                table: "supplier_quotation_lines",
                column: "requisition_line_id");

            migrationBuilder.CreateIndex(
                name: "ix_supplier_quotations_branch_id",
                table: "supplier_quotations",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_supplier_quotations_company_id_idempotency_key",
                table: "supplier_quotations",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_supplier_quotations_company_id_number",
                table: "supplier_quotations",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_supplier_quotations_company_id_requisition_id",
                table: "supplier_quotations",
                columns: new[] { "company_id", "requisition_id" });

            migrationBuilder.CreateIndex(
                name: "ix_supplier_quotations_one_selected",
                table: "supplier_quotations",
                column: "requisition_id",
                unique: true,
                filter: "status = 'Selected'");

            migrationBuilder.CreateIndex(
                name: "ix_supplier_quotations_purchase_order_id",
                table: "supplier_quotations",
                column: "purchase_order_id");

            migrationBuilder.CreateIndex(
                name: "ix_supplier_quotations_supplier_id",
                table: "supplier_quotations",
                column: "supplier_id");

            // P9-CUSTOM-SQL BEGIN
            // Database-level integrity guards for the new accounting documents (same rules as the existing
            // purchasing/sales guards): posted documents are immutable except for cancellation, cancelled
            // documents are final, only drafts can be deleted, and lines of a submitted note cannot change.
            // Placed after the CreateTable calls because the triggers need the tables to exist.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION rajex_guard_supplier_debit_note_amounts() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF OLD.status IN ('Posted', 'Cancelled') AND (NEW.total_amount <> OLD.total_amount OR NEW.taxable_amount <> OLD.taxable_amount
                        OR NEW.cgst <> OLD.cgst OR NEW.sgst <> OLD.sgst OR NEW.igst <> OLD.igst OR NEW.tds_amount <> OLD.tds_amount
                        OR NEW.tds_base <> OLD.tds_base OR NEW.note_date <> OLD.note_date OR NEW.supplier_invoice_id <> OLD.supplier_invoice_id) THEN
                        RAISE EXCEPTION 'ledger_integrity: posted supplier debit note % is immutable', OLD.id;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_supplier_debit_note_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM supplier_debit_notes WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.note_id ELSE NEW.note_id END);
                    IF TG_OP = 'UPDATE' THEN
                        -- cost_value is filled in when the return leaves stock at posting time
                        IF st <> 'Draft' AND (NEW.quantity <> OLD.quantity OR NEW.rate <> OLD.rate OR NEW.taxable_amount <> OLD.taxable_amount
                            OR NEW.account_id <> OLD.account_id OR NEW.gst_rate <> OLD.gst_rate OR NEW.cgst <> OLD.cgst OR NEW.sgst <> OLD.sgst
                            OR NEW.igst <> OLD.igst OR NEW.supplier_invoice_line_id <> OLD.supplier_invoice_line_id
                            OR (st = 'Cancelled' AND NEW.cost_value <> OLD.cost_value)) THEN
                            RAISE EXCEPTION 'ledger_integrity: lines of a % supplier debit note are immutable', st;
                        END IF;
                        RETURN NEW;
                    END IF;
                    IF st IS NOT NULL AND st <> 'Draft' THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of a % supplier debit note cannot be added or removed', st;
                    END IF;
                    RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_contra_voucher() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        IF OLD.status <> 'Draft' THEN
                            RAISE EXCEPTION 'ledger_integrity: % % in status % cannot be deleted', TG_TABLE_NAME, OLD.id, OLD.status;
                        END IF;
                        RETURN OLD;
                    END IF;
                    IF OLD.status = 'Cancelled' THEN
                        RAISE EXCEPTION 'ledger_integrity: cancelled % % is final', TG_TABLE_NAME, OLD.id;
                    END IF;
                    IF OLD.status = 'Posted' THEN
                        IF NEW.status NOT IN ('Posted', 'Cancelled') THEN
                            RAISE EXCEPTION 'ledger_integrity: posted % % can only be cancelled', TG_TABLE_NAME, OLD.id;
                        END IF;
                        IF NEW.company_id <> OLD.company_id OR NEW.branch_id <> OLD.branch_id OR NEW.number <> OLD.number
                           OR NEW.journal_id IS DISTINCT FROM OLD.journal_id OR NEW.amount <> OLD.amount OR NEW.kind <> OLD.kind
                           OR NEW.from_account_id <> OLD.from_account_id OR NEW.to_account_id <> OLD.to_account_id
                           OR NEW.voucher_date <> OLD.voucher_date THEN
                            RAISE EXCEPTION 'ledger_integrity: posted % % is immutable', TG_TABLE_NAME, OLD.id;
                        END IF;
                    END IF;
                    IF NEW.status = 'Posted' AND NEW.journal_id IS NULL THEN
                        RAISE EXCEPTION 'ledger_integrity: % % cannot be posted without a journal', TG_TABLE_NAME, NEW.id;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_customer_refund_amount() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF OLD.status IN ('Posted', 'Cancelled') AND (NEW.amount <> OLD.amount OR NEW.paid_from_account_id <> OLD.paid_from_account_id
                        OR NEW.refund_date <> OLD.refund_date OR NEW.customer_receipt_id IS DISTINCT FROM OLD.customer_receipt_id
                        OR NEW.customer_note_id IS DISTINCT FROM OLD.customer_note_id) THEN
                        RAISE EXCEPTION 'ledger_integrity: posted customer refund % is immutable', OLD.id;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE TRIGGER trg_supplier_debit_notes_guard BEFORE UPDATE OR DELETE ON supplier_debit_notes FOR EACH ROW EXECUTE FUNCTION rajex_guard_purchase_doc();
                CREATE TRIGGER trg_supplier_debit_notes_amount BEFORE UPDATE ON supplier_debit_notes FOR EACH ROW EXECUTE FUNCTION rajex_guard_supplier_debit_note_amounts();
                CREATE TRIGGER trg_supplier_debit_note_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON supplier_debit_note_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_supplier_debit_note_line();
                CREATE TRIGGER trg_contra_vouchers_guard BEFORE UPDATE OR DELETE ON contra_vouchers FOR EACH ROW EXECUTE FUNCTION rajex_guard_contra_voucher();
                CREATE TRIGGER trg_customer_refunds_guard BEFORE UPDATE OR DELETE ON customer_refunds FOR EACH ROW EXECUTE FUNCTION rajex_guard_sales_doc();
                CREATE TRIGGER trg_customer_refunds_amount BEFORE UPDATE ON customer_refunds FOR EACH ROW EXECUTE FUNCTION rajex_guard_customer_refund_amount();
                """);
            // P9-CUSTOM-SQL END
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP FUNCTION IF EXISTS rajex_guard_customer_refund_amount() CASCADE;
                DROP FUNCTION IF EXISTS rajex_guard_contra_voucher() CASCADE;
                DROP FUNCTION IF EXISTS rajex_guard_supplier_debit_note_line() CASCADE;
                DROP FUNCTION IF EXISTS rajex_guard_supplier_debit_note_amounts() CASCADE;
                """);

            migrationBuilder.DropTable(
                name: "contra_vouchers");

            migrationBuilder.DropTable(
                name: "customer_refunds");

            migrationBuilder.DropTable(
                name: "supplier_debit_note_lines");

            migrationBuilder.DropTable(
                name: "supplier_quotation_lines");

            migrationBuilder.DropTable(
                name: "supplier_debit_notes");

            migrationBuilder.DropTable(
                name: "supplier_quotations");
        }
    }
}
