using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P2StatutoryReturns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "statutory_return_settings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    epf_wage_component_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    epf_employee_component_id = table.Column<Guid>(type: "uuid", nullable: true),
                    eps_component_id = table.Column<Guid>(type: "uuid", nullable: true),
                    epf_employer_component_id = table.Column<Guid>(type: "uuid", nullable: true),
                    pension_wage_ceiling = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    esi_wage_component_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    esi_employee_component_id = table.Column<Guid>(type: "uuid", nullable: true),
                    esi_employer_component_id = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_statutory_return_settings", x => x.id);
                    table.CheckConstraint("ck_statutory_return_settings", "pension_wage_ceiling IS NULL OR pension_wage_ceiling > 0");
                    table.ForeignKey(
                        name: "fk_statutory_return_settings_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_statutory_return_settings_pay_components_epf_employee_compo",
                        column: x => x.epf_employee_component_id,
                        principalTable: "pay_components",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_statutory_return_settings_pay_components_epf_employer_compo",
                        column: x => x.epf_employer_component_id,
                        principalTable: "pay_components",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_statutory_return_settings_pay_components_eps_component_id",
                        column: x => x.eps_component_id,
                        principalTable: "pay_components",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_statutory_return_settings_pay_components_esi_employee_compo",
                        column: x => x.esi_employee_component_id,
                        principalTable: "pay_components",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_statutory_return_settings_pay_components_esi_employer_compo",
                        column: x => x.esi_employer_component_id,
                        principalTable: "pay_components",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_statutory_return_settings_company_id",
                table: "statutory_return_settings",
                column: "company_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_statutory_return_settings_epf_employee_component_id",
                table: "statutory_return_settings",
                column: "epf_employee_component_id");

            migrationBuilder.CreateIndex(
                name: "ix_statutory_return_settings_epf_employer_component_id",
                table: "statutory_return_settings",
                column: "epf_employer_component_id");

            migrationBuilder.CreateIndex(
                name: "ix_statutory_return_settings_eps_component_id",
                table: "statutory_return_settings",
                column: "eps_component_id");

            migrationBuilder.CreateIndex(
                name: "ix_statutory_return_settings_esi_employee_component_id",
                table: "statutory_return_settings",
                column: "esi_employee_component_id");

            migrationBuilder.CreateIndex(
                name: "ix_statutory_return_settings_esi_employer_component_id",
                table: "statutory_return_settings",
                column: "esi_employer_component_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "statutory_return_settings");
        }
    }
}
