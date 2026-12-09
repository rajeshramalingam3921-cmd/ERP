using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <summary>Database-level protection for posted sales documents, dispatched deliveries and approved sales orders.</summary>
    public partial class SalesIntegrityGuards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                -- Posted sales invoices, receipts and notes keep their party, number and journal; Posted can only become Cancelled.
                CREATE OR REPLACE FUNCTION rajex_guard_sales_doc() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        IF OLD.status <> 'Draft' THEN
                            RAISE EXCEPTION 'ledger_integrity: % % in status % cannot be deleted', TG_TABLE_NAME, OLD.id, OLD.status;
                        END IF;
                        RETURN OLD;
                    END IF;
                    IF OLD.status = 'Cancelled' THEN
                        RAISE EXCEPTION 'ledger_integrity: cancelled % % is final', TG_TABLE_NAME, OLD.id;
                    END IF;
                    IF OLD.status = 'Posted' THEN
                        IF NEW.status NOT IN ('Posted', 'Cancelled') THEN
                            RAISE EXCEPTION 'ledger_integrity: posted % % can only be cancelled', TG_TABLE_NAME, OLD.id;
                        END IF;
                        IF NEW.company_id <> OLD.company_id OR NEW.branch_id <> OLD.branch_id OR NEW.customer_id <> OLD.customer_id
                           OR NEW.number IS DISTINCT FROM OLD.number OR NEW.journal_id IS DISTINCT FROM OLD.journal_id THEN
                            RAISE EXCEPTION 'ledger_integrity: posted % % is immutable', TG_TABLE_NAME, OLD.id;
                        END IF;
                    END IF;
                    IF NEW.status = 'Posted' AND NEW.journal_id IS NULL THEN
                        RAISE EXCEPTION 'ledger_integrity: % % cannot be posted without a journal', TG_TABLE_NAME, NEW.id;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_sales_invoice_amounts() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF OLD.status IN ('Posted', 'Cancelled') AND (NEW.total_amount <> OLD.total_amount OR NEW.taxable_amount <> OLD.taxable_amount
                        OR NEW.cgst <> OLD.cgst OR NEW.sgst <> OLD.sgst OR NEW.igst <> OLD.igst OR NEW.invoice_date <> OLD.invoice_date
                        OR NEW.is_inter_state <> OLD.is_inter_state) THEN
                        RAISE EXCEPTION 'ledger_integrity: amounts of posted sales invoice % are immutable', OLD.id;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_customer_note_amounts() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF OLD.status IN ('Posted', 'Cancelled') AND (NEW.total_amount <> OLD.total_amount OR NEW.taxable_amount <> OLD.taxable_amount
                        OR NEW.cgst <> OLD.cgst OR NEW.sgst <> OLD.sgst OR NEW.igst <> OLD.igst OR NEW.note_date <> OLD.note_date
                        OR NEW.kind <> OLD.kind OR NEW.sales_invoice_id <> OLD.sales_invoice_id) THEN
                        RAISE EXCEPTION 'ledger_integrity: posted customer note % is immutable', OLD.id;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_receipt_amount() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF OLD.status IN ('Posted', 'Cancelled') AND (NEW.amount <> OLD.amount OR NEW.deposit_account_id <> OLD.deposit_account_id
                        OR NEW.receipt_date <> OLD.receipt_date) THEN
                        RAISE EXCEPTION 'ledger_integrity: posted customer receipt % is immutable', OLD.id;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_sales_invoice_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM sales_invoices WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.sales_invoice_id ELSE NEW.sales_invoice_id END);
                    IF TG_OP = 'UPDATE' THEN
                        IF st IN ('Posted', 'Cancelled') AND (NEW.quantity <> OLD.quantity OR NEW.taxable_amount <> OLD.taxable_amount OR NEW.rate <> OLD.rate
                            OR NEW.account_id <> OLD.account_id OR NEW.gst_rate <> OLD.gst_rate
                            OR NEW.delivery_line_id IS DISTINCT FROM OLD.delivery_line_id OR NEW.sales_order_line_id IS DISTINCT FROM OLD.sales_order_line_id) THEN
                            RAISE EXCEPTION 'ledger_integrity: lines of % sales invoice are immutable', st;
                        END IF;
                        RETURN NEW;
                    END IF;
                    IF st IS NOT NULL AND st <> 'Draft' THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of a % sales invoice cannot be added or removed', st;
                    END IF;
                    RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_customer_note_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM customer_notes WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.note_id ELSE NEW.note_id END);
                    IF st IS NOT NULL AND st <> 'Draft' THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of a % customer note are immutable', st;
                    END IF;
                    RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_receipt_allocation() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM customer_receipts WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.receipt_id ELSE NEW.receipt_id END);
                    IF st IS NOT NULL AND st <> 'Draft' THEN
                        RAISE EXCEPTION 'ledger_integrity: allocations of a % receipt are immutable', st;
                    END IF;
                    RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END;
                END $$;

                -- Dispatched deliveries keep customer, order and quantities; they can only be confirmed delivered or cancelled.
                CREATE OR REPLACE FUNCTION rajex_guard_delivery() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        IF OLD.status <> 'Draft' THEN RAISE EXCEPTION 'ledger_integrity: delivery % in status % cannot be deleted', OLD.id, OLD.status; END IF;
                        RETURN OLD;
                    END IF;
                    IF OLD.status = 'Cancelled' THEN RAISE EXCEPTION 'ledger_integrity: cancelled delivery % is final', OLD.id; END IF;
                    IF OLD.status IN ('Dispatched', 'Delivered') THEN
                        IF NEW.status NOT IN ('Dispatched', 'Delivered', 'Cancelled') OR (OLD.status = 'Delivered' AND NEW.status = 'Dispatched') THEN
                            RAISE EXCEPTION 'ledger_integrity: dispatched delivery % cannot return to %', OLD.id, NEW.status;
                        END IF;
                        IF NEW.customer_id <> OLD.customer_id OR NEW.sales_order_id <> OLD.sales_order_id OR NEW.branch_id <> OLD.branch_id
                           OR NEW.number IS DISTINCT FROM OLD.number OR NEW.delivery_date <> OLD.delivery_date THEN
                            RAISE EXCEPTION 'ledger_integrity: dispatched delivery % is immutable', OLD.id;
                        END IF;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_delivery_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM deliveries WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.delivery_id ELSE NEW.delivery_id END);
                    IF st IS NULL OR st = 'Draft' THEN RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END; END IF;
                    IF TG_OP <> 'UPDATE' THEN RAISE EXCEPTION 'ledger_integrity: lines of a % delivery cannot be added or removed', st; END IF;
                    IF NEW.quantity <> OLD.quantity OR NEW.sales_order_line_id <> OLD.sales_order_line_id THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of a % delivery are immutable', st;
                    END IF;
                    RETURN NEW;
                END $$;

                -- Approved/closed sales orders keep customer, amounts and priced lines (progress counters may move).
                CREATE OR REPLACE FUNCTION rajex_guard_sales_order() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        IF OLD.status <> 'Draft' THEN RAISE EXCEPTION 'ledger_integrity: sales order % in status % cannot be deleted', OLD.id, OLD.status; END IF;
                        RETURN OLD;
                    END IF;
                    IF OLD.status IN ('Approved', 'Closed', 'Cancelled') AND (NEW.customer_id <> OLD.customer_id OR NEW.total_amount <> OLD.total_amount
                        OR NEW.branch_id <> OLD.branch_id OR NEW.number IS DISTINCT FROM OLD.number) THEN
                        RAISE EXCEPTION 'ledger_integrity: approved sales order % is immutable', OLD.id;
                    END IF;
                    IF OLD.status = 'Cancelled' AND NEW.status <> 'Cancelled' THEN
                        RAISE EXCEPTION 'ledger_integrity: cancelled sales order % is final', OLD.id;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_sales_order_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM sales_orders WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.sales_order_id ELSE NEW.sales_order_id END);
                    IF st IS NULL OR st IN ('Draft', 'PendingApproval') THEN RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END; END IF;
                    IF TG_OP <> 'UPDATE' THEN RAISE EXCEPTION 'ledger_integrity: lines of % sales order cannot be added or removed', st; END IF;
                    IF NEW.quantity <> OLD.quantity OR NEW.rate <> OLD.rate OR NEW.account_id <> OLD.account_id OR NEW.gst_rate <> OLD.gst_rate
                       OR NEW.discount_percent <> OLD.discount_percent THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of % sales order are immutable', st;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE TRIGGER trg_sales_invoices_guard BEFORE UPDATE OR DELETE ON sales_invoices FOR EACH ROW EXECUTE FUNCTION rajex_guard_sales_doc();
                CREATE TRIGGER trg_sales_invoices_amount BEFORE UPDATE ON sales_invoices FOR EACH ROW EXECUTE FUNCTION rajex_guard_sales_invoice_amounts();
                CREATE TRIGGER trg_customer_receipts_guard BEFORE UPDATE OR DELETE ON customer_receipts FOR EACH ROW EXECUTE FUNCTION rajex_guard_sales_doc();
                CREATE TRIGGER trg_customer_receipts_amount BEFORE UPDATE ON customer_receipts FOR EACH ROW EXECUTE FUNCTION rajex_guard_receipt_amount();
                CREATE TRIGGER trg_customer_notes_guard BEFORE UPDATE OR DELETE ON customer_notes FOR EACH ROW EXECUTE FUNCTION rajex_guard_sales_doc();
                CREATE TRIGGER trg_customer_notes_amount BEFORE UPDATE ON customer_notes FOR EACH ROW EXECUTE FUNCTION rajex_guard_customer_note_amounts();
                CREATE TRIGGER trg_sales_invoice_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON sales_invoice_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_sales_invoice_line();
                CREATE TRIGGER trg_customer_note_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON customer_note_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_customer_note_line();
                CREATE TRIGGER trg_receipt_allocations_guard BEFORE INSERT OR UPDATE OR DELETE ON receipt_allocations FOR EACH ROW EXECUTE FUNCTION rajex_guard_receipt_allocation();
                CREATE TRIGGER trg_deliveries_guard BEFORE UPDATE OR DELETE ON deliveries FOR EACH ROW EXECUTE FUNCTION rajex_guard_delivery();
                CREATE TRIGGER trg_delivery_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON delivery_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_delivery_line();
                CREATE TRIGGER trg_sales_orders_guard BEFORE UPDATE OR DELETE ON sales_orders FOR EACH ROW EXECUTE FUNCTION rajex_guard_sales_order();
                CREATE TRIGGER trg_sales_order_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON sales_order_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_sales_order_line();
                """);

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_sales_order_lines_guard ON sales_order_lines;
                DROP TRIGGER IF EXISTS trg_sales_orders_guard ON sales_orders;
                DROP TRIGGER IF EXISTS trg_delivery_lines_guard ON delivery_lines;
                DROP TRIGGER IF EXISTS trg_deliveries_guard ON deliveries;
                DROP TRIGGER IF EXISTS trg_receipt_allocations_guard ON receipt_allocations;
                DROP TRIGGER IF EXISTS trg_customer_note_lines_guard ON customer_note_lines;
                DROP TRIGGER IF EXISTS trg_sales_invoice_lines_guard ON sales_invoice_lines;
                DROP TRIGGER IF EXISTS trg_customer_notes_amount ON customer_notes;
                DROP TRIGGER IF EXISTS trg_customer_notes_guard ON customer_notes;
                DROP TRIGGER IF EXISTS trg_customer_receipts_amount ON customer_receipts;
                DROP TRIGGER IF EXISTS trg_customer_receipts_guard ON customer_receipts;
                DROP TRIGGER IF EXISTS trg_sales_invoices_amount ON sales_invoices;
                DROP TRIGGER IF EXISTS trg_sales_invoices_guard ON sales_invoices;
                DROP FUNCTION IF EXISTS rajex_guard_sales_order_line();
                DROP FUNCTION IF EXISTS rajex_guard_sales_order();
                DROP FUNCTION IF EXISTS rajex_guard_delivery_line();
                DROP FUNCTION IF EXISTS rajex_guard_delivery();
                DROP FUNCTION IF EXISTS rajex_guard_receipt_allocation();
                DROP FUNCTION IF EXISTS rajex_guard_customer_note_line();
                DROP FUNCTION IF EXISTS rajex_guard_sales_invoice_line();
                DROP FUNCTION IF EXISTS rajex_guard_receipt_amount();
                DROP FUNCTION IF EXISTS rajex_guard_customer_note_amounts();
                DROP FUNCTION IF EXISTS rajex_guard_sales_invoice_amounts();
                DROP FUNCTION IF EXISTS rajex_guard_sales_doc();
                """);

        }
    }
}
