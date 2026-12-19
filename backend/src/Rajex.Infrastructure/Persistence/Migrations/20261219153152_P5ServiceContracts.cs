using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P5ServiceContracts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "service_contract_id",
                table: "service_tickets",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "service_contracts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: false),
                    contract_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    visits_included = table.Column<int>(type: "integer", nullable: true),
                    response_hours = table.Column<int>(type: "integer", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    activated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    activated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    renewed_from_id = table.Column<Guid>(type: "uuid", nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_service_contracts", x => x.id);
                    table.CheckConstraint("ck_service_contracts", "end_date >= start_date AND contract_value >= 0");
                    table.ForeignKey(
                        name: "fk_service_contracts_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_service_contracts_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_service_contracts_customers_customer_id",
                        column: x => x.customer_id,
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_service_contracts_service_contracts_renewed_from_id",
                        column: x => x.renewed_from_id,
                        principalTable: "service_contracts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "service_contract_items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    service_contract_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    serial_number = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_service_contract_items", x => x.id);
                    table.ForeignKey(
                        name: "fk_service_contract_items_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_service_contract_items_service_contracts_service_contract_id",
                        column: x => x.service_contract_id,
                        principalTable: "service_contracts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_service_tickets_service_contract_id",
                table: "service_tickets",
                column: "service_contract_id");

            migrationBuilder.CreateIndex(
                name: "ix_service_contract_items_item_id",
                table: "service_contract_items",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_service_contract_items_service_contract_id",
                table: "service_contract_items",
                column: "service_contract_id");

            migrationBuilder.CreateIndex(
                name: "ix_service_contracts_branch_id",
                table: "service_contracts",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_service_contracts_company_id_customer_id_status",
                table: "service_contracts",
                columns: new[] { "company_id", "customer_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_service_contracts_company_id_end_date",
                table: "service_contracts",
                columns: new[] { "company_id", "end_date" });

            migrationBuilder.CreateIndex(
                name: "ix_service_contracts_company_id_number",
                table: "service_contracts",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_service_contracts_customer_id",
                table: "service_contracts",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "ix_service_contracts_renewed_from_id",
                table: "service_contracts",
                column: "renewed_from_id");

            migrationBuilder.AddForeignKey(
                name: "fk_service_tickets_service_contracts_service_contract_id",
                table: "service_tickets",
                column: "service_contract_id",
                principalTable: "service_contracts",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // An active contract keeps its customer, period, value and cover (renew it instead); cancelled contracts are final.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION rajex_guard_service_contract() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        IF OLD.status <> 'Draft' THEN RAISE EXCEPTION 'ledger_integrity: a % service contract cannot be deleted', OLD.status; END IF;
                        RETURN OLD;
                    END IF;
                    IF OLD.status = 'Cancelled' THEN RAISE EXCEPTION 'ledger_integrity: a cancelled service contract is final'; END IF;
                    IF OLD.status = 'Active' THEN
                        IF NEW.status NOT IN ('Active', 'Cancelled') THEN RAISE EXCEPTION 'ledger_integrity: an active service contract cannot return to %', NEW.status; END IF;
                        IF NEW.customer_id <> OLD.customer_id OR NEW.start_date <> OLD.start_date OR NEW.end_date <> OLD.end_date OR NEW.contract_value <> OLD.contract_value
                           OR NEW.kind <> OLD.kind OR NEW.visits_included IS DISTINCT FROM OLD.visits_included OR NEW.number IS DISTINCT FROM OLD.number THEN
                            RAISE EXCEPTION 'ledger_integrity: the terms of an active service contract cannot change';
                        END IF;
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_service_contracts_guard BEFORE UPDATE OR DELETE ON service_contracts FOR EACH ROW EXECUTE FUNCTION rajex_guard_service_contract();

                CREATE OR REPLACE FUNCTION rajex_guard_service_contract_item() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM service_contracts WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.service_contract_id ELSE NEW.service_contract_id END);
                    IF st IS NOT NULL AND st <> 'Draft' THEN RAISE EXCEPTION 'ledger_integrity: the cover of a % service contract cannot change', st; END IF;
                    RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END;
                END $$;
                CREATE TRIGGER trg_service_contract_items_guard BEFORE INSERT OR UPDATE OR DELETE ON service_contract_items FOR EACH ROW EXECUTE FUNCTION rajex_guard_service_contract_item();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_service_contract_items_guard ON service_contract_items;
                DROP FUNCTION IF EXISTS rajex_guard_service_contract_item();
                DROP TRIGGER IF EXISTS trg_service_contracts_guard ON service_contracts;
                DROP FUNCTION IF EXISTS rajex_guard_service_contract();
                """);

            migrationBuilder.DropForeignKey(
                name: "fk_service_tickets_service_contracts_service_contract_id",
                table: "service_tickets");

            migrationBuilder.DropTable(
                name: "service_contract_items");

            migrationBuilder.DropTable(
                name: "service_contracts");

            migrationBuilder.DropIndex(
                name: "ix_service_tickets_service_contract_id",
                table: "service_tickets");

            migrationBuilder.DropColumn(
                name: "service_contract_id",
                table: "service_tickets");
        }
    }
}
