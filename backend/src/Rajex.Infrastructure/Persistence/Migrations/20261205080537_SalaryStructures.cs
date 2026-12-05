using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SalaryStructures : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "pay_components",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    calculation = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    prorate = table.Column<bool>(type: "boolean", nullable: false),
                    round_to_rupee = table.Column<bool>(type: "boolean", nullable: false),
                    expense_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    payable_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    display_order = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pay_components", x => x.id);
                    table.CheckConstraint("ck_pay_components_accounts", "(kind = 'Earning' AND expense_account_id IS NOT NULL AND payable_account_id IS NULL) OR (kind = 'Deduction' AND payable_account_id IS NOT NULL AND expense_account_id IS NULL) OR (kind = 'EmployerContribution' AND expense_account_id IS NOT NULL AND payable_account_id IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_pay_components_accounts_expense_account_id",
                        column: x => x.expense_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pay_components_accounts_payable_account_id",
                        column: x => x.payable_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pay_components_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "salary_revisions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_salary_revisions", x => x.id);
                    table.CheckConstraint("ck_salary_revisions_month", "extract(day from effective_from) = 1");
                    table.ForeignKey(
                        name: "fk_salary_revisions_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_salary_revisions_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pay_component_bases",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pay_component_id = table.Column<Guid>(type: "uuid", nullable: false),
                    base_component_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pay_component_bases", x => x.id);
                    table.ForeignKey(
                        name: "fk_pay_component_bases_pay_components_base_component_id",
                        column: x => x.base_component_id,
                        principalTable: "pay_components",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pay_component_bases_pay_components_pay_component_id",
                        column: x => x.pay_component_id,
                        principalTable: "pay_components",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "pay_component_rates",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pay_component_id = table.Column<Guid>(type: "uuid", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    rate = table.Column<decimal>(type: "numeric(6,3)", precision: 6, scale: 3, nullable: false),
                    base_ceiling = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    max_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    eligible_gross_limit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pay_component_rates", x => x.id);
                    table.CheckConstraint("ck_pay_component_rates", "rate > 0 AND rate <= 100");
                    table.ForeignKey(
                        name: "fk_pay_component_rates_pay_components_pay_component_id",
                        column: x => x.pay_component_id,
                        principalTable: "pay_components",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "pay_component_slabs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pay_component_id = table.Column<Guid>(type: "uuid", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    state_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    min_gross = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    max_gross = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pay_component_slabs", x => x.id);
                    table.CheckConstraint("ck_pay_component_slabs", "min_gross >= 0 AND amount >= 0 AND (max_gross IS NULL OR max_gross >= min_gross)");
                    table.ForeignKey(
                        name: "fk_pay_component_slabs_pay_components_pay_component_id",
                        column: x => x.pay_component_id,
                        principalTable: "pay_components",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "salary_revision_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    salary_revision_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pay_component_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_salary_revision_lines", x => x.id);
                    table.CheckConstraint("ck_salary_revision_lines", "amount IS NULL OR amount >= 0");
                    table.ForeignKey(
                        name: "fk_salary_revision_lines_pay_components_pay_component_id",
                        column: x => x.pay_component_id,
                        principalTable: "pay_components",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_salary_revision_lines_salary_revisions_salary_revision_id",
                        column: x => x.salary_revision_id,
                        principalTable: "salary_revisions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_pay_component_bases_base_component_id",
                table: "pay_component_bases",
                column: "base_component_id");

            migrationBuilder.CreateIndex(
                name: "ix_pay_component_bases_pay_component_id_base_component_id",
                table: "pay_component_bases",
                columns: new[] { "pay_component_id", "base_component_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pay_component_rates_pay_component_id_effective_from",
                table: "pay_component_rates",
                columns: new[] { "pay_component_id", "effective_from" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pay_component_slabs_pay_component_id_effective_from_state_c",
                table: "pay_component_slabs",
                columns: new[] { "pay_component_id", "effective_from", "state_code" });

            migrationBuilder.CreateIndex(
                name: "ix_pay_components_company_id_code",
                table: "pay_components",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pay_components_expense_account_id",
                table: "pay_components",
                column: "expense_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_pay_components_payable_account_id",
                table: "pay_components",
                column: "payable_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_salary_revision_lines_pay_component_id",
                table: "salary_revision_lines",
                column: "pay_component_id");

            migrationBuilder.CreateIndex(
                name: "ix_salary_revision_lines_salary_revision_id_pay_component_id",
                table: "salary_revision_lines",
                columns: new[] { "salary_revision_id", "pay_component_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_salary_revisions_company_id",
                table: "salary_revisions",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_salary_revisions_employee_id_effective_from",
                table: "salary_revisions",
                columns: new[] { "employee_id", "effective_from" },
                unique: true);

            migrationBuilder.Sql("""
                INSERT INTO role_permissions (role_id, permission)
                SELECT r.id, p.permission
                FROM roles r
                CROSS JOIN (VALUES ('payroll.view'),('payroll.manage')) AS p(permission)
                WHERE r.is_system AND r.name = 'Administrator'
                ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM role_permissions WHERE permission IN ('payroll.view','payroll.manage');");
            migrationBuilder.DropTable(
                name: "pay_component_bases");

            migrationBuilder.DropTable(
                name: "pay_component_rates");

            migrationBuilder.DropTable(
                name: "pay_component_slabs");

            migrationBuilder.DropTable(
                name: "salary_revision_lines");

            migrationBuilder.DropTable(
                name: "pay_components");

            migrationBuilder.DropTable(
                name: "salary_revisions");
        }
    }
}
