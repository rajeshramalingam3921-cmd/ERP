using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PayrollRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "employee_advance_account_id",
                table: "companies",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "salary_payable_account_id",
                table: "companies",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "employee_advances",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    advance_date = table.Column<DateOnly>(type: "date", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    paid_from_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    monthly_recovery = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    recover_from = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    decision_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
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
                    table.PrimaryKey("pk_employee_advances", x => x.id);
                    table.CheckConstraint("ck_employee_advances", "amount > 0 AND monthly_recovery > 0 AND monthly_recovery <= amount AND extract(day from recover_from) = 1 AND ((status = 'Approved') = (journal_id IS NOT NULL) OR status = 'Cancelled')");
                    table.ForeignKey(
                        name: "fk_employee_advances_accounts_paid_from_account_id",
                        column: x => x.paid_from_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_employee_advances_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_employee_advances_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_employee_advances_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_employee_advances_journals_journal_id",
                        column: x => x.journal_id,
                        principalTable: "journals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payroll_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    month = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    gross = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    deductions = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    advance_recovery = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    reimbursements = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    net = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    employer_contributions = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    journal_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    submitted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancelled_by = table.Column<Guid>(type: "uuid", nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payroll_runs", x => x.id);
                    table.CheckConstraint("ck_payroll_runs", "extract(day from month) = 1 AND net = gross - deductions - advance_recovery + reimbursements AND ((status = 'Approved') = (approved_at IS NOT NULL) OR status = 'Cancelled')");
                    table.ForeignKey(
                        name: "fk_payroll_runs_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "reimbursements",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    claim_date = table.Column<DateOnly>(type: "date", nullable: false),
                    description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    expense_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    payroll_run_id = table.Column<Guid>(type: "uuid", nullable: true),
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
                    table.PrimaryKey("pk_reimbursements", x => x.id);
                    table.CheckConstraint("ck_reimbursements", "amount > 0 AND (payroll_run_id IS NULL OR status = 'Approved')");
                    table.ForeignKey(
                        name: "fk_reimbursements_accounts_expense_account_id",
                        column: x => x.expense_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reimbursements_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reimbursements_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reimbursements_payroll_runs_payroll_run_id",
                        column: x => x.payroll_run_id,
                        principalTable: "payroll_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "salary_payments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payroll_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payment_date = table.Column<DateOnly>(type: "date", nullable: false),
                    paid_from_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    employees = table.Column<int>(type: "integer", nullable: false),
                    reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    journal_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    payslip_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_salary_payments", x => x.id);
                    table.CheckConstraint("ck_salary_payments", "amount > 0 AND employees > 0");
                    table.ForeignKey(
                        name: "fk_salary_payments_accounts_paid_from_account_id",
                        column: x => x.paid_from_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_salary_payments_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_salary_payments_payroll_runs_payroll_run_id",
                        column: x => x.payroll_run_id,
                        principalTable: "payroll_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payslips",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    payroll_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    salary_revision_id = table.Column<Guid>(type: "uuid", nullable: false),
                    days_in_month = table.Column<int>(type: "integer", nullable: false),
                    payable_days = table.Column<decimal>(type: "numeric(5,1)", precision: 5, scale: 1, nullable: false),
                    lop_days = table.Column<decimal>(type: "numeric(5,1)", precision: 5, scale: 1, nullable: false),
                    gross = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    deductions = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    advance_recovery = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    reimbursements = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    net = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    employer_contributions = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    salary_payment_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payslips", x => x.id);
                    table.CheckConstraint("ck_payslips", "net >= 0 AND net = gross - deductions - advance_recovery + reimbursements");
                    table.ForeignKey(
                        name: "fk_payslips_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payslips_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payslips_payroll_runs_payroll_run_id",
                        column: x => x.payroll_run_id,
                        principalTable: "payroll_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payslips_salary_payments_salary_payment_id",
                        column: x => x.salary_payment_id,
                        principalTable: "salary_payments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payslips_salary_revisions_salary_revision_id",
                        column: x => x.salary_revision_id,
                        principalTable: "salary_revisions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payslip_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    payslip_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    pay_component_id = table.Column<Guid>(type: "uuid", nullable: true),
                    employee_advance_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reimbursement_id = table.Column<Guid>(type: "uuid", nullable: true),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    full_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    basis = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    contra_account_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payslip_lines", x => x.id);
                    table.CheckConstraint("ck_payslip_lines", "amount >= 0 AND full_amount >= 0");
                    table.ForeignKey(
                        name: "fk_payslip_lines_accounts_account_id",
                        column: x => x.account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payslip_lines_accounts_contra_account_id",
                        column: x => x.contra_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payslip_lines_employee_advances_employee_advance_id",
                        column: x => x.employee_advance_id,
                        principalTable: "employee_advances",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payslip_lines_pay_components_pay_component_id",
                        column: x => x.pay_component_id,
                        principalTable: "pay_components",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payslip_lines_payslips_payslip_id",
                        column: x => x.payslip_id,
                        principalTable: "payslips",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_payslip_lines_reimbursements_reimbursement_id",
                        column: x => x.reimbursement_id,
                        principalTable: "reimbursements",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_companies_employee_advance_account_id",
                table: "companies",
                column: "employee_advance_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_companies_salary_payable_account_id",
                table: "companies",
                column: "salary_payable_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_employee_advances_branch_id",
                table: "employee_advances",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_employee_advances_company_id_idempotency_key",
                table: "employee_advances",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_employee_advances_employee_id_status",
                table: "employee_advances",
                columns: new[] { "employee_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_employee_advances_journal_id",
                table: "employee_advances",
                column: "journal_id");

            migrationBuilder.CreateIndex(
                name: "ix_employee_advances_paid_from_account_id",
                table: "employee_advances",
                column: "paid_from_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_payroll_runs_company_id_idempotency_key",
                table: "payroll_runs",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_payroll_runs_company_id_month",
                table: "payroll_runs",
                columns: new[] { "company_id", "month" },
                unique: true,
                filter: "status <> 'Cancelled'");

            migrationBuilder.CreateIndex(
                name: "ix_payslip_lines_account_id",
                table: "payslip_lines",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ix_payslip_lines_contra_account_id",
                table: "payslip_lines",
                column: "contra_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_payslip_lines_employee_advance_id",
                table: "payslip_lines",
                column: "employee_advance_id");

            migrationBuilder.CreateIndex(
                name: "ix_payslip_lines_pay_component_id",
                table: "payslip_lines",
                column: "pay_component_id");

            migrationBuilder.CreateIndex(
                name: "ix_payslip_lines_payslip_id_line_no",
                table: "payslip_lines",
                columns: new[] { "payslip_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payslip_lines_reimbursement_id",
                table: "payslip_lines",
                column: "reimbursement_id");

            migrationBuilder.CreateIndex(
                name: "ix_payslips_branch_id",
                table: "payslips",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_payslips_employee_id",
                table: "payslips",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_payslips_payroll_run_id_employee_id",
                table: "payslips",
                columns: new[] { "payroll_run_id", "employee_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payslips_salary_payment_id",
                table: "payslips",
                column: "salary_payment_id");

            migrationBuilder.CreateIndex(
                name: "ix_payslips_salary_revision_id",
                table: "payslips",
                column: "salary_revision_id");

            migrationBuilder.CreateIndex(
                name: "ix_reimbursements_company_id",
                table: "reimbursements",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_reimbursements_employee_id_status",
                table: "reimbursements",
                columns: new[] { "employee_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_reimbursements_expense_account_id",
                table: "reimbursements",
                column: "expense_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_reimbursements_payroll_run_id",
                table: "reimbursements",
                column: "payroll_run_id");

            migrationBuilder.CreateIndex(
                name: "ix_salary_payments_company_id_idempotency_key",
                table: "salary_payments",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_salary_payments_paid_from_account_id",
                table: "salary_payments",
                column: "paid_from_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_salary_payments_payroll_run_id",
                table: "salary_payments",
                column: "payroll_run_id");

            migrationBuilder.AddForeignKey(
                name: "fk_companies_accounts_employee_advance_account_id",
                table: "companies",
                column: "employee_advance_account_id",
                principalTable: "accounts",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_companies_accounts_salary_payable_account_id",
                table: "companies",
                column: "salary_payable_account_id",
                principalTable: "accounts",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION rajex_guard_payslip_lines() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'UPDATE' THEN
                        RAISE EXCEPTION 'ledger_integrity: payslip lines are immutable';
                    END IF;
                    IF EXISTS (SELECT 1 FROM payslips p JOIN payroll_runs r ON r.id = p.payroll_run_id
                               WHERE p.id = OLD.payslip_id AND r.status <> 'Draft') THEN
                        RAISE EXCEPTION 'ledger_integrity: payslip lines of a submitted payroll cannot be deleted';
                    END IF;
                    RETURN OLD;
                END $$;
                CREATE TRIGGER trg_payslip_lines_guard BEFORE UPDATE OR DELETE ON payslip_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_payslip_lines();

                INSERT INTO role_permissions (role_id, permission)
                SELECT r.id, 'payroll.approve' FROM roles r
                WHERE r.is_system AND r.name = 'Administrator'
                ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM role_permissions WHERE permission = 'payroll.approve';");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_payslip_lines_guard ON payslip_lines; DROP FUNCTION IF EXISTS rajex_guard_payslip_lines();");
            migrationBuilder.DropForeignKey(
                name: "fk_companies_accounts_employee_advance_account_id",
                table: "companies");

            migrationBuilder.DropForeignKey(
                name: "fk_companies_accounts_salary_payable_account_id",
                table: "companies");

            migrationBuilder.DropTable(
                name: "payslip_lines");

            migrationBuilder.DropTable(
                name: "employee_advances");

            migrationBuilder.DropTable(
                name: "payslips");

            migrationBuilder.DropTable(
                name: "reimbursements");

            migrationBuilder.DropTable(
                name: "salary_payments");

            migrationBuilder.DropTable(
                name: "payroll_runs");

            migrationBuilder.DropIndex(
                name: "ix_companies_employee_advance_account_id",
                table: "companies");

            migrationBuilder.DropIndex(
                name: "ix_companies_salary_payable_account_id",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "employee_advance_account_id",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "salary_payable_account_id",
                table: "companies");
        }
    }
}
