using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class G3SupplierBank : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "supplier_bank_accounts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    supplier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    account_number = table.Column<string>(type: "character varying(34)", maxLength: 34, nullable: false),
                    ifsc = table.Column<string>(type: "character varying(11)", maxLength: 11, nullable: false),
                    bank_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    branch_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    requested_by = table.Column<Guid>(type: "uuid", nullable: true),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_supplier_bank_accounts", x => x.id);
                    table.CheckConstraint("ck_supplier_bank_accounts", "ifsc ~ '^[A-Z]{4}0[A-Z0-9]{6}$' AND account_number ~ '^[0-9A-Z]{6,34}$' AND (status = 'Pending' OR (decided_by IS NOT NULL AND decided_at IS NOT NULL)) AND (decided_by IS NULL OR decided_by <> requested_by)");
                    table.ForeignKey(
                        name: "fk_supplier_bank_accounts_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_supplier_bank_accounts_suppliers_supplier_id",
                        column: x => x.supplier_id,
                        principalTable: "suppliers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_supplier_bank_accounts_company_id_supplier_id_requested_at",
                table: "supplier_bank_accounts",
                columns: new[] { "company_id", "supplier_id", "requested_at" });

            migrationBuilder.CreateIndex(
                name: "ix_supplier_bank_accounts_supplier_id_status",
                table: "supplier_bank_accounts",
                columns: new[] { "supplier_id", "status" },
                unique: true,
                filter: "status IN ('Pending', 'Active')");
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION rajex_guard_supplier_bank_account() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'ledger_integrity: supplier bank accounts cannot be deleted'; END IF;
                    IF NEW.company_id <> OLD.company_id OR NEW.supplier_id <> OLD.supplier_id OR NEW.account_name <> OLD.account_name
                        OR NEW.account_number <> OLD.account_number OR NEW.ifsc <> OLD.ifsc OR NEW.bank_name IS DISTINCT FROM OLD.bank_name
                        OR NEW.branch_name IS DISTINCT FROM OLD.branch_name OR NEW.requested_by IS DISTINCT FROM OLD.requested_by OR NEW.requested_at <> OLD.requested_at THEN
                        RAISE EXCEPTION 'ledger_integrity: a supplier bank account cannot be edited; request a new one';
                    END IF;
                    IF NOT ((OLD.status = 'Pending' AND NEW.status IN ('Active', 'Rejected')) OR (OLD.status = 'Active' AND NEW.status = 'Superseded')
                        OR (OLD.status = NEW.status AND NEW.decided_by IS NOT DISTINCT FROM OLD.decided_by)) THEN
                        RAISE EXCEPTION 'ledger_integrity: invalid supplier bank account status change % -> %', OLD.status, NEW.status;
                    END IF;
                    IF OLD.status = 'Active' AND (NEW.decided_by IS DISTINCT FROM OLD.decided_by OR NEW.decided_at IS DISTINCT FROM OLD.decided_at) THEN
                        RAISE EXCEPTION 'ledger_integrity: the approval of a supplier bank account is final';
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_supplier_bank_accounts_guard BEFORE UPDATE OR DELETE ON supplier_bank_accounts FOR EACH ROW EXECUTE FUNCTION rajex_guard_supplier_bank_account();

                INSERT INTO role_permissions (role_id, permission)
                SELECT r.id, 'suppliers.bank' FROM roles r WHERE r.is_system AND r.name = 'Administrator' ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM role_permissions WHERE permission = 'suppliers.bank';
                DROP TRIGGER IF EXISTS trg_supplier_bank_accounts_guard ON supplier_bank_accounts;
                DROP FUNCTION IF EXISTS rajex_guard_supplier_bank_account();
                """);
            migrationBuilder.DropTable(
                name: "supplier_bank_accounts");
        }
    }
}
