using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EhsModule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ehs_actions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    owner = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    due_date = table.Column<DateOnly>(type: "date", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    outcome = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    completed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ehs_actions", x => x.id);
                    table.CheckConstraint("ck_ehs_actions", "status = 'Open' OR (outcome IS NOT NULL AND completed_at IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_ehs_actions_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ehs_actions_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ehs_checklists",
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
                    table.PrimaryKey("pk_ehs_checklists", x => x.id);
                    table.ForeignKey(
                        name: "fk_ehs_checklists_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ehs_incidents",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    severity = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reported_date = table.Column<DateOnly>(type: "date", nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    location = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    immediate_action = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: true),
                    equipment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    injury_nature = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    body_part = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    lost_time = table.Column<bool>(type: "boolean", nullable: false),
                    lost_days = table.Column<int>(type: "integer", nullable: false),
                    reportable = table.Column<bool>(type: "boolean", nullable: false),
                    authority_reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    root_cause = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    investigation_started_by = table.Column<Guid>(type: "uuid", nullable: true),
                    investigation_started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    closure_note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    closed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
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
                    table.PrimaryKey("pk_ehs_incidents", x => x.id);
                    table.CheckConstraint("ck_ehs_incidents", "lost_days >= 0 AND (lost_days = 0 OR lost_time) AND (NOT lost_time OR kind = 'Injury') AND (status <> 'Closed' OR (root_cause IS NOT NULL AND closed_at IS NOT NULL)) AND (status <> 'Cancelled' OR cancel_reason IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_ehs_incidents_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ehs_incidents_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ehs_incidents_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ehs_incidents_equipment_equipment_id",
                        column: x => x.equipment_id,
                        principalTable: "equipment",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ehs_parameters",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    unit = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    lower_limit = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    upper_limit = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ehs_parameters", x => x.id);
                    table.CheckConstraint("ck_ehs_parameters", "lower_limit IS NULL OR upper_limit IS NULL OR lower_limit <= upper_limit");
                    table.ForeignKey(
                        name: "fk_ehs_parameters_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ehs_parameters_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ehs_permits",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    location = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    equipment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    work_order_id = table.Column<Guid>(type: "uuid", nullable: true),
                    description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    hazards = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    precautions = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    workers = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    valid_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    valid_to = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    requested_by = table.Column<Guid>(type: "uuid", nullable: true),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approval_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    reject_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    closed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    closure_note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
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
                    table.PrimaryKey("pk_ehs_permits", x => x.id);
                    table.CheckConstraint("ck_ehs_permits", "valid_to > valid_from AND (status = 'Draft' OR status = 'Cancelled' OR (number IS NOT NULL AND requested_at IS NOT NULL)) AND (status NOT IN ('Approved', 'Closed') OR (approved_by IS NOT NULL AND approved_by IS DISTINCT FROM requested_by)) AND (status <> 'Closed' OR closed_at IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_ehs_permits_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ehs_permits_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ehs_permits_equipment_equipment_id",
                        column: x => x.equipment_id,
                        principalTable: "equipment",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ehs_permits_maintenance_work_orders_work_order_id",
                        column: x => x.work_order_id,
                        principalTable: "maintenance_work_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ehs_checklist_items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    checklist_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    text = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ehs_checklist_items", x => x.id);
                    table.ForeignKey(
                        name: "fk_ehs_checklist_items_ehs_checklists_checklist_id",
                        column: x => x.checklist_id,
                        principalTable: "ehs_checklists",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ehs_inspections",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    checklist_id = table.Column<Guid>(type: "uuid", nullable: false),
                    inspection_date = table.Column<DateOnly>(type: "date", nullable: false),
                    area = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    inspector = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    completed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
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
                    table.PrimaryKey("pk_ehs_inspections", x => x.id);
                    table.CheckConstraint("ck_ehs_inspections", "status <> 'Completed' OR completed_at IS NOT NULL");
                    table.ForeignKey(
                        name: "fk_ehs_inspections_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ehs_inspections_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ehs_inspections_ehs_checklists_checklist_id",
                        column: x => x.checklist_id,
                        principalTable: "ehs_checklists",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ehs_readings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parameter_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reading_date = table.Column<DateOnly>(type: "date", nullable: false),
                    value = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    lower_limit = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    upper_limit = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    exceeded = table.Column<bool>(type: "boolean", nullable: false),
                    location = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    action_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cancelled = table.Column<bool>(type: "boolean", nullable: false),
                    cancel_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ehs_readings", x => x.id);
                    table.CheckConstraint("ck_ehs_readings", "exceeded = ((lower_limit IS NOT NULL AND value < lower_limit) OR (upper_limit IS NOT NULL AND value > upper_limit)) AND (NOT cancelled OR cancel_reason IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_ehs_readings_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ehs_readings_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ehs_readings_ehs_actions_action_id",
                        column: x => x.action_id,
                        principalTable: "ehs_actions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ehs_readings_ehs_parameters_parameter_id",
                        column: x => x.parameter_id,
                        principalTable: "ehs_parameters",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ehs_inspection_items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    inspection_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    text = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    result = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    remarks = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    action_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ehs_inspection_items", x => x.id);
                    table.ForeignKey(
                        name: "fk_ehs_inspection_items_ehs_actions_action_id",
                        column: x => x.action_id,
                        principalTable: "ehs_actions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ehs_inspection_items_ehs_inspections_inspection_id",
                        column: x => x.inspection_id,
                        principalTable: "ehs_inspections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_ehs_actions_branch_id",
                table: "ehs_actions",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_ehs_actions_company_id_status_due_date",
                table: "ehs_actions",
                columns: new[] { "company_id", "status", "due_date" });

            migrationBuilder.CreateIndex(
                name: "ix_ehs_actions_source_source_id",
                table: "ehs_actions",
                columns: new[] { "source", "source_id" });

            migrationBuilder.CreateIndex(
                name: "ix_ehs_checklist_items_checklist_id_line_no",
                table: "ehs_checklist_items",
                columns: new[] { "checklist_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_ehs_checklists_company_id_code",
                table: "ehs_checklists",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_ehs_incidents_branch_id",
                table: "ehs_incidents",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_ehs_incidents_company_id_idempotency_key",
                table: "ehs_incidents",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_ehs_incidents_company_id_number",
                table: "ehs_incidents",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_ehs_incidents_company_id_reported_date",
                table: "ehs_incidents",
                columns: new[] { "company_id", "reported_date" });

            migrationBuilder.CreateIndex(
                name: "ix_ehs_incidents_employee_id",
                table: "ehs_incidents",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_ehs_incidents_equipment_id",
                table: "ehs_incidents",
                column: "equipment_id");

            migrationBuilder.CreateIndex(
                name: "ix_ehs_inspection_items_action_id",
                table: "ehs_inspection_items",
                column: "action_id");

            migrationBuilder.CreateIndex(
                name: "ix_ehs_inspection_items_inspection_id_line_no",
                table: "ehs_inspection_items",
                columns: new[] { "inspection_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_ehs_inspections_branch_id",
                table: "ehs_inspections",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_ehs_inspections_checklist_id",
                table: "ehs_inspections",
                column: "checklist_id");

            migrationBuilder.CreateIndex(
                name: "ix_ehs_inspections_company_id_idempotency_key",
                table: "ehs_inspections",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_ehs_inspections_company_id_inspection_date",
                table: "ehs_inspections",
                columns: new[] { "company_id", "inspection_date" });

            migrationBuilder.CreateIndex(
                name: "ix_ehs_inspections_company_id_number",
                table: "ehs_inspections",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_ehs_parameters_branch_id",
                table: "ehs_parameters",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_ehs_parameters_company_id_code",
                table: "ehs_parameters",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_ehs_permits_branch_id",
                table: "ehs_permits",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_ehs_permits_company_id_idempotency_key",
                table: "ehs_permits",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_ehs_permits_company_id_number",
                table: "ehs_permits",
                columns: new[] { "company_id", "number" },
                unique: true,
                filter: "number IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_ehs_permits_company_id_status_valid_to",
                table: "ehs_permits",
                columns: new[] { "company_id", "status", "valid_to" });

            migrationBuilder.CreateIndex(
                name: "ix_ehs_permits_equipment_id",
                table: "ehs_permits",
                column: "equipment_id");

            migrationBuilder.CreateIndex(
                name: "ix_ehs_permits_work_order_id",
                table: "ehs_permits",
                column: "work_order_id");

            migrationBuilder.CreateIndex(
                name: "ix_ehs_readings_action_id",
                table: "ehs_readings",
                column: "action_id");

            migrationBuilder.CreateIndex(
                name: "ix_ehs_readings_branch_id",
                table: "ehs_readings",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_ehs_readings_company_id_idempotency_key",
                table: "ehs_readings",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_ehs_readings_parameter_id_reading_date",
                table: "ehs_readings",
                columns: new[] { "parameter_id", "reading_date" });

            // Integrity guards: EHS records are never deleted, and finished ones are frozen. Readings may only be cancelled or linked to an action.
            migrationBuilder.Sql("""
                CREATE FUNCTION rajex_guard_ehs_incident() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'ledger_integrity: EHS incidents cannot be deleted; cancel them instead'; END IF;
                    IF OLD.status IN ('Closed', 'Cancelled') THEN RAISE EXCEPTION 'ledger_integrity: a % incident is final', OLD.status; END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_ehs_incidents_guard BEFORE UPDATE OR DELETE ON ehs_incidents FOR EACH ROW EXECUTE FUNCTION rajex_guard_ehs_incident();

                CREATE FUNCTION rajex_guard_ehs_action() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'ledger_integrity: EHS actions cannot be deleted; cancel them instead'; END IF;
                    IF OLD.status IN ('Done', 'Cancelled') THEN RAISE EXCEPTION 'ledger_integrity: a % EHS action is final', OLD.status; END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_ehs_actions_guard BEFORE UPDATE OR DELETE ON ehs_actions FOR EACH ROW EXECUTE FUNCTION rajex_guard_ehs_action();

                CREATE FUNCTION rajex_guard_ehs_permit() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'ledger_integrity: permits to work cannot be deleted; cancel them instead'; END IF;
                    IF OLD.status IN ('Closed', 'Rejected', 'Cancelled') THEN RAISE EXCEPTION 'ledger_integrity: a % permit is final', OLD.status; END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_ehs_permits_guard BEFORE UPDATE OR DELETE ON ehs_permits FOR EACH ROW EXECUTE FUNCTION rajex_guard_ehs_permit();

                CREATE FUNCTION rajex_guard_ehs_inspection() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'ledger_integrity: safety inspections cannot be deleted; cancel them instead'; END IF;
                    IF OLD.status IN ('Completed', 'Cancelled') THEN RAISE EXCEPTION 'ledger_integrity: a % safety inspection is final', OLD.status; END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_ehs_inspections_guard BEFORE UPDATE OR DELETE ON ehs_inspections FOR EACH ROW EXECUTE FUNCTION rajex_guard_ehs_inspection();

                CREATE FUNCTION rajex_guard_ehs_inspection_item() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM ehs_inspections WHERE id = COALESCE(NEW.inspection_id, OLD.inspection_id);
                    IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'ledger_integrity: safety inspection lines cannot be deleted'; END IF;
                    IF TG_OP = 'UPDATE' AND st IS DISTINCT FROM 'Draft' THEN RAISE EXCEPTION 'ledger_integrity: the lines of a % safety inspection are final', st; END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_ehs_inspection_items_guard BEFORE UPDATE OR DELETE ON ehs_inspection_items FOR EACH ROW EXECUTE FUNCTION rajex_guard_ehs_inspection_item();

                CREATE FUNCTION rajex_guard_ehs_reading() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'ledger_integrity: environmental readings cannot be deleted; cancel them instead'; END IF;
                    IF OLD.cancelled THEN RAISE EXCEPTION 'ledger_integrity: a cancelled reading is final'; END IF;
                    IF (to_jsonb(NEW) - 'cancelled' - 'cancel_reason' - 'action_id' - 'updated_at' - 'updated_by')
                       <> (to_jsonb(OLD) - 'cancelled' - 'cancel_reason' - 'action_id' - 'updated_at' - 'updated_by')
                       OR (OLD.action_id IS NOT NULL AND NEW.action_id IS DISTINCT FROM OLD.action_id) THEN
                        RAISE EXCEPTION 'ledger_integrity: environmental readings are immutable; cancel and re-enter instead';
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_ehs_readings_guard BEFORE UPDATE OR DELETE ON ehs_readings FOR EACH ROW EXECUTE FUNCTION rajex_guard_ehs_reading();

                INSERT INTO role_permissions (role_id, permission)
                SELECT r.id, p.permission
                FROM roles r
                CROSS JOIN (VALUES ('ehs.view'),('ehs.manage'),('ehs.approve')) AS p(permission)
                WHERE r.is_system AND r.name = 'Administrator'
                ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

            migrationBuilder.Sql("""
                DELETE FROM role_permissions WHERE permission IN ('ehs.view','ehs.manage','ehs.approve');
                DROP TRIGGER IF EXISTS trg_ehs_readings_guard ON ehs_readings;
                DROP TRIGGER IF EXISTS trg_ehs_inspection_items_guard ON ehs_inspection_items;
                DROP TRIGGER IF EXISTS trg_ehs_inspections_guard ON ehs_inspections;
                DROP TRIGGER IF EXISTS trg_ehs_permits_guard ON ehs_permits;
                DROP TRIGGER IF EXISTS trg_ehs_actions_guard ON ehs_actions;
                DROP TRIGGER IF EXISTS trg_ehs_incidents_guard ON ehs_incidents;
                DROP FUNCTION IF EXISTS rajex_guard_ehs_reading();
                DROP FUNCTION IF EXISTS rajex_guard_ehs_inspection_item();
                DROP FUNCTION IF EXISTS rajex_guard_ehs_inspection();
                DROP FUNCTION IF EXISTS rajex_guard_ehs_permit();
                DROP FUNCTION IF EXISTS rajex_guard_ehs_action();
                DROP FUNCTION IF EXISTS rajex_guard_ehs_incident();
                """);
            migrationBuilder.DropTable(
                name: "ehs_checklist_items");

            migrationBuilder.DropTable(
                name: "ehs_incidents");

            migrationBuilder.DropTable(
                name: "ehs_inspection_items");

            migrationBuilder.DropTable(
                name: "ehs_permits");

            migrationBuilder.DropTable(
                name: "ehs_readings");

            migrationBuilder.DropTable(
                name: "ehs_inspections");

            migrationBuilder.DropTable(
                name: "ehs_actions");

            migrationBuilder.DropTable(
                name: "ehs_parameters");

            migrationBuilder.DropTable(
                name: "ehs_checklists");
        }
    }
}
