using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P9ReportsHr : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "user_id",
                table: "email_messages",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<byte[]>(
                name: "attachment_content",
                table: "email_messages",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "attachment_content_type",
                table: "email_messages",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "attachment_file_name",
                table: "email_messages",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "final_settlements",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    exit_date = table.Column<DateOnly>(type: "date", nullable: false),
                    settlement_date = table.Column<DateOnly>(type: "date", nullable: false),
                    salary_days = table.Column<decimal>(type: "numeric(5,1)", precision: 5, scale: 1, nullable: false),
                    service_years = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false),
                    leave_days = table.Column<decimal>(type: "numeric(9,2)", precision: 9, scale: 2, nullable: false),
                    gratuity_override = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    leave_encashment_override = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    override_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    total_earnings = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    total_deductions = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    net = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    submitted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    payment_date = table.Column<DateOnly>(type: "date", nullable: true),
                    paid_from_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    payment_reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    payment_journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    payment_idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    cancelled_by = table.Column<Guid>(type: "uuid", nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_final_settlements", x => x.id);
                    table.CheckConstraint("ck_final_settlements", "net >= 0 AND net = total_earnings - total_deductions AND settlement_date >= exit_date AND salary_days >= 0 AND (gratuity_override IS NULL OR gratuity_override >= 0) AND (leave_encashment_override IS NULL OR leave_encashment_override >= 0) AND ((status IN ('Approved', 'Paid')) = (journal_id IS NOT NULL) OR status = 'Cancelled') AND ((status = 'Paid') = (payment_journal_id IS NOT NULL))");
                    table.ForeignKey(
                        name: "fk_final_settlements_accounts_paid_from_account_id",
                        column: x => x.paid_from_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_final_settlements_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_final_settlements_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_final_settlements_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_final_settlements_journals_journal_id",
                        column: x => x.journal_id,
                        principalTable: "journals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_final_settlements_journals_payment_journal_id",
                        column: x => x.payment_journal_id,
                        principalTable: "journals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payslip_emails",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payroll_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payslip_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    email_message_id = table.Column<Guid>(type: "uuid", nullable: false),
                    masked_address = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payslip_emails", x => x.id);
                    table.ForeignKey(
                        name: "fk_payslip_emails_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payslip_emails_email_messages_email_message_id",
                        column: x => x.email_message_id,
                        principalTable: "email_messages",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payslip_emails_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payslip_emails_payroll_runs_payroll_run_id",
                        column: x => x.payroll_run_id,
                        principalTable: "payroll_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payslip_emails_payslips_payslip_id",
                        column: x => x.payslip_id,
                        principalTable: "payslips",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "provision_rules",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    days_per_year = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false),
                    divisor = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false),
                    eligibility_years = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false),
                    provide_before_eligibility = table.Column<bool>(type: "boolean", nullable: false),
                    years_basis = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    round_up_months = table.Column<int>(type: "integer", nullable: false),
                    max_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    leave_type_id = table.Column<Guid>(type: "uuid", nullable: true),
                    max_days = table.Column<decimal>(type: "numeric(9,2)", precision: 9, scale: 2, nullable: true),
                    expense_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provision_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_provision_rules", x => x.id);
                    table.CheckConstraint("ck_provision_rules", "divisor > 0 AND days_per_year >= 0 AND eligibility_years >= 0 AND round_up_months BETWEEN 0 AND 11 AND (max_amount IS NULL OR max_amount > 0) AND (max_days IS NULL OR max_days >= 0)");
                    table.ForeignKey(
                        name: "fk_provision_rules_accounts_expense_account_id",
                        column: x => x.expense_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_provision_rules_accounts_provision_account_id",
                        column: x => x.provision_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_provision_rules_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_provision_rules_leave_types_leave_type_id",
                        column: x => x.leave_type_id,
                        principalTable: "leave_types",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "provision_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    as_of = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    rule_summary = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    required = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    previous = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    change = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    journal_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    posted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reversed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    reversed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reverse_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_provision_runs", x => x.id);
                    table.CheckConstraint("ck_provision_runs", "change = required - previous AND ((status = 'Draft') = (posted_at IS NULL))");
                    table.ForeignKey(
                        name: "fk_provision_runs_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "final_settlement_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    final_settlement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    contra_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    provision_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    provision_used = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    pay_component_id = table.Column<Guid>(type: "uuid", nullable: true),
                    employee_advance_id = table.Column<Guid>(type: "uuid", nullable: true),
                    basis = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_final_settlement_lines", x => x.id);
                    table.CheckConstraint("ck_final_settlement_lines", "amount > 0 AND provision_used >= 0");
                    table.ForeignKey(
                        name: "fk_final_settlement_lines_accounts_account_id",
                        column: x => x.account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_final_settlement_lines_accounts_contra_account_id",
                        column: x => x.contra_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_final_settlement_lines_accounts_provision_account_id",
                        column: x => x.provision_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_final_settlement_lines_employee_advances_employee_advance_id",
                        column: x => x.employee_advance_id,
                        principalTable: "employee_advances",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_final_settlement_lines_final_settlements_final_settlement_id",
                        column: x => x.final_settlement_id,
                        principalTable: "final_settlements",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_final_settlement_lines_pay_components_pay_component_id",
                        column: x => x.pay_component_id,
                        principalTable: "pay_components",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "provision_rule_component",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    provision_rule_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pay_component_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_provision_rule_component", x => x.id);
                    table.ForeignKey(
                        name: "fk_provision_rule_component_pay_components_pay_component_id",
                        column: x => x.pay_component_id,
                        principalTable: "pay_components",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_provision_rule_component_provision_rules_provision_rule_id",
                        column: x => x.provision_rule_id,
                        principalTable: "provision_rules",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "provision_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    provision_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    wage = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    service_years = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false),
                    days = table.Column<decimal>(type: "numeric(9,2)", precision: 9, scale: 2, nullable: false),
                    eligible = table.Column<bool>(type: "boolean", nullable: false),
                    required = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    previous = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    change = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    basis = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_provision_lines", x => x.id);
                    table.CheckConstraint("ck_provision_lines", "required >= 0 AND change = required - previous");
                    table.ForeignKey(
                        name: "fk_provision_lines_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_provision_lines_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_provision_lines_provision_runs_provision_run_id",
                        column: x => x.provision_run_id,
                        principalTable: "provision_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_final_settlement_lines_account_id",
                table: "final_settlement_lines",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ix_final_settlement_lines_contra_account_id",
                table: "final_settlement_lines",
                column: "contra_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_final_settlement_lines_employee_advance_id",
                table: "final_settlement_lines",
                column: "employee_advance_id");

            migrationBuilder.CreateIndex(
                name: "ix_final_settlement_lines_final_settlement_id_line_no",
                table: "final_settlement_lines",
                columns: new[] { "final_settlement_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_final_settlement_lines_pay_component_id",
                table: "final_settlement_lines",
                column: "pay_component_id");

            migrationBuilder.CreateIndex(
                name: "ix_final_settlement_lines_provision_account_id",
                table: "final_settlement_lines",
                column: "provision_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_final_settlements_branch_id",
                table: "final_settlements",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_final_settlements_company_id_idempotency_key",
                table: "final_settlements",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_final_settlements_company_id_payment_idempotency_key",
                table: "final_settlements",
                columns: new[] { "company_id", "payment_idempotency_key" },
                unique: true,
                filter: "payment_idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_final_settlements_employee_id_exit_date",
                table: "final_settlements",
                columns: new[] { "employee_id", "exit_date" },
                unique: true,
                filter: "status <> 'Cancelled'");

            migrationBuilder.CreateIndex(
                name: "ix_final_settlements_journal_id",
                table: "final_settlements",
                column: "journal_id");

            migrationBuilder.CreateIndex(
                name: "ix_final_settlements_paid_from_account_id",
                table: "final_settlements",
                column: "paid_from_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_final_settlements_payment_journal_id",
                table: "final_settlements",
                column: "payment_journal_id");

            migrationBuilder.CreateIndex(
                name: "ix_payslip_emails_company_id",
                table: "payslip_emails",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_payslip_emails_email_message_id",
                table: "payslip_emails",
                column: "email_message_id");

            migrationBuilder.CreateIndex(
                name: "ix_payslip_emails_employee_id",
                table: "payslip_emails",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_payslip_emails_payroll_run_id",
                table: "payslip_emails",
                column: "payroll_run_id");

            migrationBuilder.CreateIndex(
                name: "ix_payslip_emails_payslip_id",
                table: "payslip_emails",
                column: "payslip_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_provision_lines_branch_id",
                table: "provision_lines",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_provision_lines_employee_id",
                table: "provision_lines",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_provision_lines_provision_run_id_employee_id",
                table: "provision_lines",
                columns: new[] { "provision_run_id", "employee_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_provision_rule_component_pay_component_id",
                table: "provision_rule_component",
                column: "pay_component_id");

            migrationBuilder.CreateIndex(
                name: "ix_provision_rule_component_provision_rule_id_pay_component_id",
                table: "provision_rule_component",
                columns: new[] { "provision_rule_id", "pay_component_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_provision_rules_company_id_kind",
                table: "provision_rules",
                columns: new[] { "company_id", "kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_provision_rules_expense_account_id",
                table: "provision_rules",
                column: "expense_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_provision_rules_leave_type_id",
                table: "provision_rules",
                column: "leave_type_id");

            migrationBuilder.CreateIndex(
                name: "ix_provision_rules_provision_account_id",
                table: "provision_rules",
                column: "provision_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_provision_runs_company_id_idempotency_key",
                table: "provision_runs",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_provision_runs_company_id_kind",
                table: "provision_runs",
                columns: new[] { "company_id", "kind" },
                unique: true,
                filter: "status = 'Draft'");

            migrationBuilder.CreateIndex(
                name: "ix_provision_runs_company_id_kind_as_of",
                table: "provision_runs",
                columns: new[] { "company_id", "kind", "as_of" });

            // P9-CUSTOM-SQL BEGIN
            // Must run after the CREATE TABLE statements above (the triggers are on tables this migration creates).
            // No permission back-fill is needed: these features use the existing payroll.* and hr.personal permissions.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION rajex_guard_provision_lines() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'UPDATE' THEN
                        RAISE EXCEPTION 'ledger_integrity: provision lines are immutable';
                    END IF;
                    IF EXISTS (SELECT 1 FROM provision_runs r WHERE r.id = OLD.provision_run_id AND r.status <> 'Draft') THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of a posted provision run cannot be deleted';
                    END IF;
                    RETURN OLD;
                END $$;
                CREATE TRIGGER trg_provision_lines_guard BEFORE UPDATE OR DELETE ON provision_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_provision_lines();

                CREATE OR REPLACE FUNCTION rajex_guard_final_settlement_lines() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'UPDATE' THEN
                        -- Only the provision used, set once when the settlement is approved and posted.
                        IF OLD.provision_used <> 0 OR (to_jsonb(NEW) - 'provision_used') <> (to_jsonb(OLD) - 'provision_used') THEN
                            RAISE EXCEPTION 'ledger_integrity: settlement lines are immutable';
                        END IF;
                        RETURN NEW;
                    END IF;
                    IF EXISTS (SELECT 1 FROM final_settlements s WHERE s.id = OLD.final_settlement_id AND s.status <> 'Draft') THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of a submitted settlement cannot be deleted';
                    END IF;
                    RETURN OLD;
                END $$;
                CREATE TRIGGER trg_final_settlement_lines_guard BEFORE UPDATE OR DELETE ON final_settlement_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_final_settlement_lines();
                """);
            // P9-CUSTOM-SQL END
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_provision_lines_guard ON provision_lines; DROP FUNCTION IF EXISTS rajex_guard_provision_lines();");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_final_settlement_lines_guard ON final_settlement_lines; DROP FUNCTION IF EXISTS rajex_guard_final_settlement_lines();");
            migrationBuilder.DropTable(
                name: "final_settlement_lines");

            migrationBuilder.DropTable(
                name: "payslip_emails");

            migrationBuilder.DropTable(
                name: "provision_lines");

            migrationBuilder.DropTable(
                name: "provision_rule_component");

            migrationBuilder.DropTable(
                name: "final_settlements");

            migrationBuilder.DropTable(
                name: "provision_runs");

            migrationBuilder.DropTable(
                name: "provision_rules");

            migrationBuilder.DropColumn(
                name: "attachment_content",
                table: "email_messages");

            migrationBuilder.DropColumn(
                name: "attachment_content_type",
                table: "email_messages");

            migrationBuilder.DropColumn(
                name: "attachment_file_name",
                table: "email_messages");

            migrationBuilder.AlterColumn<Guid>(
                name: "user_id",
                table: "email_messages",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
