using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P2PoAmendments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "amendment_no",
                table: "purchase_orders",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "purchase_order_amendments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    purchase_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amendment_no = table.Column<int>(type: "integer", nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    old_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    new_total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    old_expected_date = table.Column<DateOnly>(type: "date", nullable: true),
                    new_expected_date = table.Column<DateOnly>(type: "date", nullable: true),
                    old_terms = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    new_terms = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    applied_txid = table.Column<long>(type: "bigint", nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_purchase_order_amendments", x => x.id);
                    table.CheckConstraint("ck_po_amendments", "amendment_no > 0 AND length(btrim(reason)) > 0 AND (status <> 'Applied' OR applied_txid IS NOT NULL) AND (status <> 'Rejected' OR length(btrim(coalesce(rejection_reason, ''))) > 0)");
                    table.ForeignKey(
                        name: "fk_purchase_order_amendments_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_purchase_order_amendments_purchase_orders_purchase_order_id",
                        column: x => x.purchase_order_id,
                        principalTable: "purchase_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "purchase_order_amendment_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    amendment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    purchase_order_line_id = table.Column<Guid>(type: "uuid", nullable: true),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: true),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    uom = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    unit_factor = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    gst_rate = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    old_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    new_quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    old_rate = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    new_rate = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_purchase_order_amendment_lines", x => x.id);
                    table.CheckConstraint("ck_po_amendment_lines", "new_quantity > 0 AND new_rate >= 0");
                    table.ForeignKey(
                        name: "fk_purchase_order_amendment_lines_accounts_account_id",
                        column: x => x.account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_purchase_order_amendment_lines_purchase_order_amendments_am",
                        column: x => x.amendment_id,
                        principalTable: "purchase_order_amendments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_purchase_order_amendment_lines_purchase_order_lines_purchas",
                        column: x => x.purchase_order_line_id,
                        principalTable: "purchase_order_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_purchase_order_amendment_lines_account_id",
                table: "purchase_order_amendment_lines",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_order_amendment_lines_amendment_id",
                table: "purchase_order_amendment_lines",
                column: "amendment_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_order_amendment_lines_purchase_order_line_id",
                table: "purchase_order_amendment_lines",
                column: "purchase_order_line_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_order_amendments_company_id_idempotency_key",
                table: "purchase_order_amendments",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_order_amendments_purchase_order_id_amendment_no",
                table: "purchase_order_amendments",
                columns: new[] { "purchase_order_id", "amendment_no" },
                unique: true,
                filter: "status = 'Applied'");

            migrationBuilder.CreateIndex(
                name: "ux_po_amendments_one_pending",
                table: "purchase_order_amendments",
                column: "purchase_order_id",
                unique: true,
                filter: "status = 'PendingApproval'");

            // Approved orders stay immutable except inside the transaction that applies an approved amendment (recorded with that
            // transaction's id). Amendments are never deleted and are final once decided; their lines are append-only.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION rajex_po_amending(po uuid) RETURNS boolean LANGUAGE sql STABLE AS $$
                    SELECT EXISTS (SELECT 1 FROM purchase_order_amendments a
                                   WHERE a.purchase_order_id = po AND a.status = 'Applied' AND a.applied_txid = txid_current());
                $$;

                CREATE OR REPLACE FUNCTION rajex_guard_purchase_order() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        IF OLD.status <> 'Draft' THEN RAISE EXCEPTION 'ledger_integrity: purchase order % in status % cannot be deleted', OLD.id, OLD.status; END IF;
                        RETURN OLD;
                    END IF;
                    IF OLD.status IN ('Approved', 'Closed', 'Cancelled') AND (NEW.supplier_id <> OLD.supplier_id OR NEW.branch_id <> OLD.branch_id
                        OR NEW.number IS DISTINCT FROM OLD.number) THEN
                        RAISE EXCEPTION 'ledger_integrity: approved purchase order % is immutable', OLD.id;
                    END IF;
                    IF OLD.status IN ('Approved', 'Closed', 'Cancelled') AND (NEW.total_amount <> OLD.total_amount OR NEW.amendment_no <> OLD.amendment_no)
                       AND NOT (OLD.status = 'Approved' AND NEW.amendment_no = OLD.amendment_no + 1 AND rajex_po_amending(OLD.id)) THEN
                        RAISE EXCEPTION 'ledger_integrity: approved purchase order % changes only through an approved amendment', OLD.id;
                    END IF;
                    IF OLD.status = 'Cancelled' AND NEW.status <> 'Cancelled' THEN
                        RAISE EXCEPTION 'ledger_integrity: cancelled purchase order % is final', OLD.id;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_purchase_order_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text; po uuid;
                BEGIN
                    po := CASE WHEN TG_OP = 'DELETE' THEN OLD.purchase_order_id ELSE NEW.purchase_order_id END;
                    SELECT status INTO st FROM purchase_orders WHERE id = po;
                    IF st IS NULL OR st = 'Draft' THEN RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END; END IF;
                    IF TG_OP = 'INSERT' AND st = 'Approved' AND rajex_po_amending(po) THEN RETURN NEW; END IF;
                    IF TG_OP <> 'UPDATE' THEN RAISE EXCEPTION 'ledger_integrity: lines of % purchase order cannot be added or removed', st; END IF;
                    IF NEW.account_id <> OLD.account_id THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of % purchase order are immutable', st;
                    END IF;
                    IF (NEW.quantity <> OLD.quantity OR NEW.rate <> OLD.rate OR NEW.gst_rate <> OLD.gst_rate)
                       AND NOT (st = 'Approved' AND NEW.gst_rate = OLD.gst_rate AND rajex_po_amending(po)) THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of % purchase order are immutable', st;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_po_amendment() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'ledger_integrity: purchase order amendments cannot be deleted'; END IF;
                    IF OLD.status <> 'PendingApproval' THEN RAISE EXCEPTION 'ledger_integrity: a decided purchase order amendment is final'; END IF;
                    IF NEW.purchase_order_id <> OLD.purchase_order_id OR NEW.amendment_no <> OLD.amendment_no OR NEW.reason <> OLD.reason
                       OR NEW.old_total <> OLD.old_total THEN
                        RAISE EXCEPTION 'ledger_integrity: a purchase order amendment request cannot be changed';
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER trg_po_amendments_guard BEFORE UPDATE OR DELETE ON purchase_order_amendments
                    FOR EACH ROW EXECUTE FUNCTION rajex_guard_po_amendment();

                CREATE OR REPLACE FUNCTION rajex_guard_po_amendment_line() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'ledger_integrity: purchase order amendment lines cannot be changed or deleted';
                END $$;
                CREATE TRIGGER trg_po_amendment_lines_guard BEFORE UPDATE OR DELETE ON purchase_order_amendment_lines
                    FOR EACH ROW EXECUTE FUNCTION rajex_guard_po_amendment_line();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Restore the guards exactly as PurchasingIntegrityGuards created them.
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_po_amendment_lines_guard ON purchase_order_amendment_lines;
                DROP TRIGGER IF EXISTS trg_po_amendments_guard ON purchase_order_amendments;
                DROP FUNCTION IF EXISTS rajex_guard_po_amendment_line();
                DROP FUNCTION IF EXISTS rajex_guard_po_amendment();
                CREATE OR REPLACE FUNCTION rajex_guard_purchase_order() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        IF OLD.status <> 'Draft' THEN RAISE EXCEPTION 'ledger_integrity: purchase order % in status % cannot be deleted', OLD.id, OLD.status; END IF;
                        RETURN OLD;
                    END IF;
                    IF OLD.status IN ('Approved', 'Closed', 'Cancelled') AND (NEW.supplier_id <> OLD.supplier_id OR NEW.total_amount <> OLD.total_amount
                        OR NEW.branch_id <> OLD.branch_id OR NEW.number IS DISTINCT FROM OLD.number) THEN
                        RAISE EXCEPTION 'ledger_integrity: approved purchase order % is immutable', OLD.id;
                    END IF;
                    IF OLD.status = 'Cancelled' AND NEW.status <> 'Cancelled' THEN
                        RAISE EXCEPTION 'ledger_integrity: cancelled purchase order % is final', OLD.id;
                    END IF;
                    RETURN NEW;
                END $$;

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
                DROP FUNCTION IF EXISTS rajex_po_amending(uuid);
                """);
            migrationBuilder.DropTable(
                name: "purchase_order_amendment_lines");

            migrationBuilder.DropTable(
                name: "purchase_order_amendments");

            migrationBuilder.DropColumn(
                name: "amendment_no",
                table: "purchase_orders");
        }
    }
}
