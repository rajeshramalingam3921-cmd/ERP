using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P5Workforce : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "employee_cost_rates",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    rate_per_hour = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_employee_cost_rates", x => x.id);
                    table.CheckConstraint("ck_employee_cost_rates", "rate_per_hour >= 0");
                    table.ForeignKey(
                        name: "fk_employee_cost_rates_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_employee_cost_rates_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "shifts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    start_time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    end_time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    break_minutes = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_shifts", x => x.id);
                    table.CheckConstraint("ck_shifts_break", "break_minutes >= 0 AND break_minutes < 720");
                    table.ForeignKey(
                        name: "fk_shifts_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "timesheets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    week_start = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    submitted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decision_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_timesheets", x => x.id);
                    table.ForeignKey(
                        name: "fk_timesheets_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_timesheets_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_timesheets_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "training_courses",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    validity_months = table.Column<int>(type: "integer", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_training_courses", x => x.id);
                    table.CheckConstraint("ck_training_courses_validity", "validity_months IS NULL OR validity_months BETWEEN 1 AND 240");
                    table.ForeignKey(
                        name: "fk_training_courses_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "wbs_elements",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    budget_hours = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    budget_cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_wbs_elements", x => x.id);
                    table.CheckConstraint("ck_wbs_elements_budget", "budget_hours >= 0 AND budget_cost >= 0");
                    table.ForeignKey(
                        name: "fk_wbs_elements_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_wbs_elements_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_wbs_elements_wbs_elements_parent_id",
                        column: x => x.parent_id,
                        principalTable: "wbs_elements",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "shift_assignments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shift_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_date = table.Column<DateOnly>(type: "date", nullable: false),
                    to_date = table.Column<DateOnly>(type: "date", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_shift_assignments", x => x.id);
                    table.CheckConstraint("ck_shift_assignments_dates", "to_date IS NULL OR to_date >= from_date");
                    table.ForeignKey(
                        name: "fk_shift_assignments_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_shift_assignments_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_shift_assignments_shifts_shift_id",
                        column: x => x.shift_id,
                        principalTable: "shifts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "training_records",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    course_id = table.Column<Guid>(type: "uuid", nullable: false),
                    completed_on = table.Column<DateOnly>(type: "date", nullable: false),
                    passed = table.Column<bool>(type: "boolean", nullable: false),
                    expires_on = table.Column<DateOnly>(type: "date", nullable: true),
                    trainer = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    certificate_no = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    is_voided = table.Column<bool>(type: "boolean", nullable: false),
                    void_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_training_records", x => x.id);
                    table.ForeignKey(
                        name: "fk_training_records_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_training_records_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_training_records_training_courses_course_id",
                        column: x => x.course_id,
                        principalTable: "training_courses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "timesheet_entries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    timesheet_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    work_date = table.Column<DateOnly>(type: "date", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: true),
                    wbs_element_id = table.Column<Guid>(type: "uuid", nullable: true),
                    hours = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_timesheet_entries", x => x.id);
                    table.CheckConstraint("ck_timesheet_entries_hours", "hours > 0 AND hours <= 24 AND (wbs_element_id IS NULL OR project_id IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_timesheet_entries_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_timesheet_entries_timesheets_timesheet_id",
                        column: x => x.timesheet_id,
                        principalTable: "timesheets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_timesheet_entries_wbs_elements_wbs_element_id",
                        column: x => x.wbs_element_id,
                        principalTable: "wbs_elements",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_employee_cost_rates_company_id",
                table: "employee_cost_rates",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_employee_cost_rates_employee_id_effective_from",
                table: "employee_cost_rates",
                columns: new[] { "employee_id", "effective_from" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_shift_assignments_company_id",
                table: "shift_assignments",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_shift_assignments_employee_id_from_date",
                table: "shift_assignments",
                columns: new[] { "employee_id", "from_date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_shift_assignments_shift_id",
                table: "shift_assignments",
                column: "shift_id");

            migrationBuilder.CreateIndex(
                name: "ix_shifts_company_id_code",
                table: "shifts",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_timesheet_entries_project_id",
                table: "timesheet_entries",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "ix_timesheet_entries_timesheet_id",
                table: "timesheet_entries",
                column: "timesheet_id");

            migrationBuilder.CreateIndex(
                name: "ix_timesheet_entries_wbs_element_id",
                table: "timesheet_entries",
                column: "wbs_element_id");

            migrationBuilder.CreateIndex(
                name: "ix_timesheets_branch_id",
                table: "timesheets",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_timesheets_company_id_status",
                table: "timesheets",
                columns: new[] { "company_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_timesheets_employee_id_week_start",
                table: "timesheets",
                columns: new[] { "employee_id", "week_start" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_training_courses_company_id_code",
                table: "training_courses",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_training_records_company_id_expires_on",
                table: "training_records",
                columns: new[] { "company_id", "expires_on" });

            migrationBuilder.CreateIndex(
                name: "ix_training_records_course_id",
                table: "training_records",
                column: "course_id");

            migrationBuilder.CreateIndex(
                name: "ix_training_records_employee_id_course_id",
                table: "training_records",
                columns: new[] { "employee_id", "course_id" });

            migrationBuilder.CreateIndex(
                name: "ix_wbs_elements_company_id",
                table: "wbs_elements",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_wbs_elements_parent_id",
                table: "wbs_elements",
                column: "parent_id");

            migrationBuilder.CreateIndex(
                name: "ix_wbs_elements_project_id_code",
                table: "wbs_elements",
                columns: new[] { "project_id", "code" },
                unique: true);

            // Approved timesheets are final; cost rates are history and never change; training records are only voided.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION rajex_guard_timesheet() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF OLD.status = 'Approved' THEN RAISE EXCEPTION 'ledger_integrity: an approved timesheet is final'; END IF;
                    IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'ledger_integrity: timesheets cannot be deleted'; END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_timesheets_guard BEFORE UPDATE OR DELETE ON timesheets FOR EACH ROW EXECUTE FUNCTION rajex_guard_timesheet();

                CREATE OR REPLACE FUNCTION rajex_guard_timesheet_entry() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM timesheets WHERE id = COALESCE(NEW.timesheet_id, OLD.timesheet_id);
                    IF st IS NOT NULL AND st NOT IN ('Draft', 'Rejected') THEN RAISE EXCEPTION 'ledger_integrity: entries of a % timesheet cannot change', st; END IF;
                    IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_timesheet_entries_guard BEFORE INSERT OR UPDATE OR DELETE ON timesheet_entries FOR EACH ROW EXECUTE FUNCTION rajex_guard_timesheet_entry();

                CREATE OR REPLACE FUNCTION rajex_guard_employee_cost_rate() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN RAISE EXCEPTION 'ledger_integrity: costing rates cannot be changed or deleted; add a rate from a new date'; END $$;
                CREATE TRIGGER trg_employee_cost_rates_guard BEFORE UPDATE OR DELETE ON employee_cost_rates FOR EACH ROW EXECUTE FUNCTION rajex_guard_employee_cost_rate();

                CREATE OR REPLACE FUNCTION rajex_guard_training_record() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'ledger_integrity: training records cannot be deleted; void them'; END IF;
                    IF OLD.is_voided OR NOT NEW.is_voided
                       OR (NEW.employee_id, NEW.course_id, NEW.completed_on, NEW.passed, NEW.expires_on) IS DISTINCT FROM (OLD.employee_id, OLD.course_id, OLD.completed_on, OLD.passed, OLD.expires_on)
                    THEN RAISE EXCEPTION 'ledger_integrity: a training record can only be voided'; END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_training_records_guard BEFORE UPDATE OR DELETE ON training_records FOR EACH ROW EXECUTE FUNCTION rajex_guard_training_record();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_training_records_guard ON training_records;
                DROP TRIGGER IF EXISTS trg_employee_cost_rates_guard ON employee_cost_rates;
                DROP TRIGGER IF EXISTS trg_timesheet_entries_guard ON timesheet_entries;
                DROP TRIGGER IF EXISTS trg_timesheets_guard ON timesheets;
                DROP FUNCTION IF EXISTS rajex_guard_training_record();
                DROP FUNCTION IF EXISTS rajex_guard_employee_cost_rate();
                DROP FUNCTION IF EXISTS rajex_guard_timesheet_entry();
                DROP FUNCTION IF EXISTS rajex_guard_timesheet();
                """);

            migrationBuilder.DropTable(
                name: "employee_cost_rates");

            migrationBuilder.DropTable(
                name: "shift_assignments");

            migrationBuilder.DropTable(
                name: "timesheet_entries");

            migrationBuilder.DropTable(
                name: "training_records");

            migrationBuilder.DropTable(
                name: "shifts");

            migrationBuilder.DropTable(
                name: "timesheets");

            migrationBuilder.DropTable(
                name: "wbs_elements");

            migrationBuilder.DropTable(
                name: "training_courses");
        }
    }
}
