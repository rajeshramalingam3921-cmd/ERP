using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P3PurchaseContracts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "contract_line_id",
                table: "purchase_order_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "purchase_contracts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    supplier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    contract_date = table.Column<DateOnly>(type: "date", nullable: false),
                    valid_from = table.Column<DateOnly>(type: "date", nullable: false),
                    valid_to = table.Column<DateOnly>(type: "date", nullable: false),
                    supplier_reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    terms = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    total_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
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
                    table.PrimaryKey("pk_purchase_contracts", x => x.id);
                    table.CheckConstraint("ck_purchase_contracts_validity", "valid_to >= valid_from AND total_value >= 0");
                    table.ForeignKey(
                        name: "fk_purchase_contracts_branches_branch_id",
                        column: x => x.branch_id,
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_purchase_contracts_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_purchase_contracts_suppliers_supplier_id",
                        column: x => x.supplier_id,
                        principalTable: "suppliers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "purchase_contract_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    contract_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: true),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    uom = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    rate = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    gst_rate = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    released_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_purchase_contract_lines", x => x.id);
                    table.CheckConstraint("ck_purchase_contract_lines", "quantity > 0 AND rate >= 0 AND gst_rate BETWEEN 0 AND 100 AND released_quantity >= 0 AND released_quantity <= quantity");
                    table.ForeignKey(
                        name: "fk_purchase_contract_lines_accounts_account_id",
                        column: x => x.account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_purchase_contract_lines_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_purchase_contract_lines_purchase_contracts_contract_id",
                        column: x => x.contract_id,
                        principalTable: "purchase_contracts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_purchase_order_lines_contract_line_id",
                table: "purchase_order_lines",
                column: "contract_line_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_contract_lines_account_id",
                table: "purchase_contract_lines",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_contract_lines_contract_id_line_no",
                table: "purchase_contract_lines",
                columns: new[] { "contract_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_purchase_contract_lines_item_id",
                table: "purchase_contract_lines",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_contracts_branch_id",
                table: "purchase_contracts",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_contracts_company_id_idempotency_key",
                table: "purchase_contracts",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_purchase_contracts_company_id_number",
                table: "purchase_contracts",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_purchase_contracts_company_id_supplier_id_status",
                table: "purchase_contracts",
                columns: new[] { "company_id", "supplier_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_purchase_contracts_supplier_id",
                table: "purchase_contracts",
                column: "supplier_id");

            migrationBuilder.AddForeignKey(
                name: "fk_purchase_order_lines_purchase_contract_lines_contract_line_",
                table: "purchase_order_lines",
                column: "contract_line_id",
                principalTable: "purchase_contract_lines",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Purchase order lines: the contract a line releases against is fixed once the order leaves draft.
            // Purchase contracts: supplier, dates, lines and rates are fixed once the contract leaves draft;
            // only the released quantity moves (and only within the line quantity, by check constraint).
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION rajex_guard_purchase_order_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM purchase_orders WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.purchase_order_id ELSE NEW.purchase_order_id END);
                    IF st IS NULL OR st = 'Draft' THEN RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END; END IF;
                    IF TG_OP <> 'UPDATE' THEN RAISE EXCEPTION 'ledger_integrity: lines of % purchase order cannot be added or removed', st; END IF;
                    IF NEW.quantity <> OLD.quantity OR NEW.rate <> OLD.rate OR NEW.account_id <> OLD.account_id OR NEW.gst_rate <> OLD.gst_rate
                       OR NEW.contract_line_id IS DISTINCT FROM OLD.contract_line_id THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of % purchase order are immutable', st;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_purchase_contract() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        IF OLD.status <> 'Draft' THEN RAISE EXCEPTION 'ledger_integrity: a % purchase contract cannot be deleted', OLD.status; END IF;
                        RETURN OLD;
                    END IF;
                    IF OLD.status <> 'Draft' AND (NEW.supplier_id <> OLD.supplier_id OR NEW.valid_from <> OLD.valid_from OR NEW.valid_to <> OLD.valid_to
                        OR NEW.total_value <> OLD.total_value OR NEW.branch_id <> OLD.branch_id OR NEW.number IS DISTINCT FROM OLD.number) THEN
                        RAISE EXCEPTION 'ledger_integrity: a % purchase contract is immutable', OLD.status;
                    END IF;
                    IF OLD.status IN ('Closed', 'Cancelled') AND NEW.status <> OLD.status THEN
                        RAISE EXCEPTION 'ledger_integrity: a % purchase contract cannot be reopened', OLD.status;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_purchase_contract_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM purchase_contracts WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.contract_id ELSE NEW.contract_id END);
                    IF st IS NULL OR st = 'Draft' THEN RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END; END IF;
                    IF TG_OP <> 'UPDATE' THEN RAISE EXCEPTION 'ledger_integrity: lines of % purchase contract cannot be added or removed', st; END IF;
                    IF NEW.quantity <> OLD.quantity OR NEW.rate <> OLD.rate OR NEW.gst_rate <> OLD.gst_rate OR NEW.uom <> OLD.uom
                       OR NEW.item_id IS DISTINCT FROM OLD.item_id OR NEW.account_id IS DISTINCT FROM OLD.account_id THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of % purchase contract are immutable', st;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE TRIGGER trg_purchase_contracts_guard BEFORE UPDATE OR DELETE ON purchase_contracts FOR EACH ROW EXECUTE FUNCTION rajex_guard_purchase_contract();
                CREATE TRIGGER trg_purchase_contract_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON purchase_contract_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_purchase_contract_line();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_purchase_contract_lines_guard ON purchase_contract_lines;
                DROP TRIGGER IF EXISTS trg_purchase_contracts_guard ON purchase_contracts;
                DROP FUNCTION IF EXISTS rajex_guard_purchase_contract_line();
                DROP FUNCTION IF EXISTS rajex_guard_purchase_contract();
                CREATE OR REPLACE FUNCTION rajex_guard_purchase_order_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM purchase_orders WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.purchase_order_id ELSE NEW.purchase_order_id END);
                    IF st IS NULL OR st = 'Draft' THEN RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END; END IF;
                    IF TG_OP <> 'UPDATE' THEN RAISE EXCEPTION 'ledger_integrity: lines of % purchase order cannot be added or removed', st; END IF;
                    IF NEW.quantity <> OLD.quantity OR NEW.rate <> OLD.rate OR NEW.account_id <> OLD.account_id OR NEW.gst_rate <> OLD.gst_rate THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of % purchase order are immutable', st;
                    END IF;
                    RETURN NEW;
                END $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "fk_purchase_order_lines_purchase_contract_lines_contract_line_",
                table: "purchase_order_lines");

            migrationBuilder.DropTable(
                name: "purchase_contract_lines");

            migrationBuilder.DropTable(
                name: "purchase_contracts");

            migrationBuilder.DropIndex(
                name: "ix_purchase_order_lines_contract_line_id",
                table: "purchase_order_lines");

            migrationBuilder.DropColumn(
                name: "contract_line_id",
                table: "purchase_order_lines");
        }
    }
}
