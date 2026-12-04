using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Database-level protection for posted purchase documents, independent of the application:
    /// posted receipts, invoices and payments keep their amounts, party and journal link; the only way out of
    /// Posted is Cancelled (done by the application together with a reversing journal); Cancelled is final.
    /// </summary>
    public partial class PurchasingIntegrityGuards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION rajex_guard_purchase_doc() RETURNS trigger LANGUAGE plpgsql AS $$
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
                        IF NEW.company_id <> OLD.company_id OR NEW.branch_id <> OLD.branch_id OR NEW.supplier_id <> OLD.supplier_id
                           OR NEW.number IS DISTINCT FROM OLD.number OR NEW.journal_id IS DISTINCT FROM OLD.journal_id THEN
                            RAISE EXCEPTION 'ledger_integrity: posted % % is immutable', TG_TABLE_NAME, OLD.id;
                        END IF;
                    END IF;
                    IF NEW.status = 'Posted' AND NEW.journal_id IS NULL AND TG_TABLE_NAME <> 'goods_receipts' THEN
                        RAISE EXCEPTION 'ledger_integrity: % % cannot be posted without a journal', TG_TABLE_NAME, NEW.id;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_supplier_invoice_amounts() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF OLD.status IN ('Posted', 'Cancelled') AND (NEW.total_amount <> OLD.total_amount OR NEW.taxable_amount <> OLD.taxable_amount
                        OR NEW.cgst <> OLD.cgst OR NEW.sgst <> OLD.sgst OR NEW.igst <> OLD.igst OR NEW.normalized_number <> OLD.normalized_number
                        OR NEW.posting_date <> OLD.posting_date) THEN
                        RAISE EXCEPTION 'ledger_integrity: amounts of posted supplier invoice % are immutable', OLD.id;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_amount_doc() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF OLD.status IN ('Posted', 'Cancelled') AND NEW.total_amount <> OLD.total_amount THEN
                        RAISE EXCEPTION 'ledger_integrity: amount of posted % % is immutable', TG_TABLE_NAME, OLD.id;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_payment_amount() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF OLD.status IN ('Posted', 'Cancelled') AND (NEW.amount <> OLD.amount OR NEW.paid_from_account_id <> OLD.paid_from_account_id
                        OR NEW.payment_date <> OLD.payment_date) THEN
                        RAISE EXCEPTION 'ledger_integrity: posted supplier payment % is immutable', OLD.id;
                    END IF;
                    RETURN NEW;
                END $$;

                -- Lines and allocations may only be added or removed while their document is a draft (or being created);
                -- posted lines keep their quantities and amounts (matching counters may still move).
                CREATE OR REPLACE FUNCTION rajex_guard_supplier_invoice_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM supplier_invoices WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.supplier_invoice_id ELSE NEW.supplier_invoice_id END);
                    IF TG_OP = 'UPDATE' THEN
                        IF st IN ('Posted', 'Cancelled') AND (NEW.quantity <> OLD.quantity OR NEW.taxable_amount <> OLD.taxable_amount
                            OR NEW.cleared_amount <> OLD.cleared_amount OR NEW.goods_receipt_line_id IS DISTINCT FROM OLD.goods_receipt_line_id) THEN
                            RAISE EXCEPTION 'ledger_integrity: lines of % supplier invoice are immutable', st;
                        END IF;
                        RETURN NEW;
                    END IF;
                    IF st IS NOT NULL AND st <> 'Draft' THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of a % supplier invoice cannot be added or removed', st;
                    END IF;
                    RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_goods_receipt_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM goods_receipts WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.goods_receipt_id ELSE NEW.goods_receipt_id END);
                    IF TG_OP = 'UPDATE' THEN
                        IF st IN ('Posted', 'Cancelled') AND (NEW.quantity <> OLD.quantity OR NEW.amount <> OLD.amount OR NEW.rate <> OLD.rate) THEN
                            RAISE EXCEPTION 'ledger_integrity: lines of % goods receipt are immutable', st;
                        END IF;
                        RETURN NEW;
                    END IF;
                    IF st IS NOT NULL AND st <> 'Draft' THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of a % goods receipt cannot be added or removed', st;
                    END IF;
                    RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_payment_allocation() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM supplier_payments WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.payment_id ELSE NEW.payment_id END);
                    IF st IS NOT NULL AND st <> 'Draft' THEN
                        RAISE EXCEPTION 'ledger_integrity: allocations of a % payment are immutable', st;
                    END IF;
                    RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END;
                END $$;

                CREATE TRIGGER trg_goods_receipts_guard BEFORE UPDATE OR DELETE ON goods_receipts FOR EACH ROW EXECUTE FUNCTION rajex_guard_purchase_doc();
                CREATE TRIGGER trg_goods_receipts_amount BEFORE UPDATE ON goods_receipts FOR EACH ROW EXECUTE FUNCTION rajex_guard_amount_doc();
                CREATE TRIGGER trg_supplier_invoices_guard BEFORE UPDATE OR DELETE ON supplier_invoices FOR EACH ROW EXECUTE FUNCTION rajex_guard_purchase_doc();
                CREATE TRIGGER trg_supplier_invoices_amount BEFORE UPDATE ON supplier_invoices FOR EACH ROW EXECUTE FUNCTION rajex_guard_supplier_invoice_amounts();
                CREATE TRIGGER trg_supplier_payments_guard BEFORE UPDATE OR DELETE ON supplier_payments FOR EACH ROW EXECUTE FUNCTION rajex_guard_purchase_doc();
                CREATE TRIGGER trg_supplier_payments_amount BEFORE UPDATE ON supplier_payments FOR EACH ROW EXECUTE FUNCTION rajex_guard_payment_amount();
                CREATE TRIGGER trg_supplier_invoice_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON supplier_invoice_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_supplier_invoice_line();
                CREATE TRIGGER trg_payment_allocations_guard BEFORE INSERT OR UPDATE OR DELETE ON payment_allocations FOR EACH ROW EXECUTE FUNCTION rajex_guard_payment_allocation();
                CREATE TRIGGER trg_goods_receipt_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON goods_receipt_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_goods_receipt_line();

                -- Approved/closed purchase orders keep their supplier, amounts and lines.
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

                CREATE TRIGGER trg_purchase_orders_guard BEFORE UPDATE OR DELETE ON purchase_orders FOR EACH ROW EXECUTE FUNCTION rajex_guard_purchase_order();
                CREATE TRIGGER trg_purchase_order_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON purchase_order_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_purchase_order_line();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_purchase_order_lines_guard ON purchase_order_lines;
                DROP TRIGGER IF EXISTS trg_purchase_orders_guard ON purchase_orders;
                DROP TRIGGER IF EXISTS trg_goods_receipt_lines_guard ON goods_receipt_lines;
                DROP TRIGGER IF EXISTS trg_payment_allocations_guard ON payment_allocations;
                DROP TRIGGER IF EXISTS trg_supplier_invoice_lines_guard ON supplier_invoice_lines;
                DROP TRIGGER IF EXISTS trg_supplier_payments_amount ON supplier_payments;
                DROP TRIGGER IF EXISTS trg_supplier_payments_guard ON supplier_payments;
                DROP TRIGGER IF EXISTS trg_supplier_invoices_amount ON supplier_invoices;
                DROP TRIGGER IF EXISTS trg_supplier_invoices_guard ON supplier_invoices;
                DROP TRIGGER IF EXISTS trg_goods_receipts_amount ON goods_receipts;
                DROP TRIGGER IF EXISTS trg_goods_receipts_guard ON goods_receipts;
                DROP FUNCTION IF EXISTS rajex_guard_purchase_order_line();
                DROP FUNCTION IF EXISTS rajex_guard_purchase_order();
                DROP FUNCTION IF EXISTS rajex_guard_supplier_invoice_line();
                DROP FUNCTION IF EXISTS rajex_guard_goods_receipt_line();
                DROP FUNCTION IF EXISTS rajex_guard_payment_allocation();
                DROP FUNCTION IF EXISTS rajex_guard_purchase_child();
                DROP FUNCTION IF EXISTS rajex_guard_payment_amount();
                DROP FUNCTION IF EXISTS rajex_guard_amount_doc();
                DROP FUNCTION IF EXISTS rajex_guard_supplier_invoice_amounts();
                DROP FUNCTION IF EXISTS rajex_guard_purchase_doc();
                """);
        }
    }
}
