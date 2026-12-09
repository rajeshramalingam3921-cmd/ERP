using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Database-level protection for inventory: the movement ledger is append-only, posted adjustments and transfers are immutable
    /// (Posted can only become Cancelled), stock-relevant fields of posted receipts, deliveries and notes cannot change, and item
    /// or valuation settings that stock values depend on are frozen once stock has moved.
    /// </summary>
    public partial class InventoryIntegrityGuards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION rajex_guard_append_only() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'ledger_integrity: % is append-only; post a reversing entry instead', TG_TABLE_NAME;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_stock_doc() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        IF OLD.status NOT IN ('Draft') THEN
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
                        IF NEW.company_id <> OLD.company_id OR NEW.branch_id <> OLD.branch_id OR NEW.number IS DISTINCT FROM OLD.number
                           OR NEW.total_value <> OLD.total_value THEN
                            RAISE EXCEPTION 'ledger_integrity: posted % % is immutable', TG_TABLE_NAME, OLD.id;
                        END IF;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_stock_adjustment() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF OLD.status = 'Posted' AND (NEW.warehouse_id <> OLD.warehouse_id OR NEW.kind <> OLD.kind OR NEW.adjustment_date <> OLD.adjustment_date
                        OR NEW.journal_id IS DISTINCT FROM OLD.journal_id OR NEW.offset_account_id IS DISTINCT FROM OLD.offset_account_id) THEN
                        RAISE EXCEPTION 'ledger_integrity: posted stock adjustment % is immutable', OLD.id;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_stock_transfer() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF OLD.status = 'Posted' AND (NEW.from_warehouse_id <> OLD.from_warehouse_id OR NEW.to_warehouse_id <> OLD.to_warehouse_id
                        OR NEW.transfer_date <> OLD.transfer_date) THEN
                        RAISE EXCEPTION 'ledger_integrity: posted stock transfer % is immutable', OLD.id;
                    END IF;
                    RETURN NEW;
                END $$;

                -- Lines: added/removed only while the document is a draft (or awaiting approval); once posted, the posting
                -- results may be written once and nothing else changes.
                CREATE OR REPLACE FUNCTION rajex_guard_stock_adjustment_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM stock_adjustments WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.adjustment_id ELSE NEW.adjustment_id END);
                    IF st IS NULL OR st IN ('Draft', 'PendingApproval') THEN RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END; END IF;
                    IF TG_OP <> 'UPDATE' THEN RAISE EXCEPTION 'ledger_integrity: lines of a % stock adjustment cannot be added or removed', st; END IF;
                    IF NEW.item_id <> OLD.item_id OR NEW.quantity <> OLD.quantity OR NEW.unit_cost IS DISTINCT FROM OLD.unit_cost
                       OR NEW.batch_no IS DISTINCT FROM OLD.batch_no
                       OR ((OLD.posted_quantity <> 0 OR OLD.posted_value <> 0)
                           AND (NEW.posted_quantity <> OLD.posted_quantity OR NEW.posted_value <> OLD.posted_value
                                OR NEW.book_quantity IS DISTINCT FROM OLD.book_quantity)) THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of a % stock adjustment are immutable', st;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_stock_transfer_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM stock_transfers WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.transfer_id ELSE NEW.transfer_id END);
                    IF st IS NULL OR st = 'Draft' THEN RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END; END IF;
                    IF TG_OP <> 'UPDATE' THEN RAISE EXCEPTION 'ledger_integrity: lines of a % stock transfer cannot be added or removed', st; END IF;
                    IF NEW.item_id <> OLD.item_id OR NEW.quantity <> OLD.quantity OR NEW.batch_no IS DISTINCT FROM OLD.batch_no
                       OR (OLD.posted_value <> 0 AND NEW.posted_value <> OLD.posted_value) THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of a % stock transfer are immutable', st;
                    END IF;
                    RETURN NEW;
                END $$;

                -- Stock-related fields of documents from other modules, once the stock has moved.
                CREATE OR REPLACE FUNCTION rajex_guard_delivery_stock() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF OLD.status IN ('Dispatched', 'Delivered', 'Cancelled') AND (NEW.warehouse_id IS DISTINCT FROM OLD.warehouse_id
                        OR NEW.journal_id IS DISTINCT FROM OLD.journal_id) THEN
                        RAISE EXCEPTION 'ledger_integrity: warehouse and cost journal of dispatched delivery % are immutable', OLD.id;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_delivery_line_stock() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF (OLD.cost_value <> 0 AND NEW.cost_value <> OLD.cost_value)
                       OR (NEW.batch_no IS DISTINCT FROM OLD.batch_no AND EXISTS (SELECT 1 FROM deliveries d WHERE d.id = OLD.delivery_id AND d.status <> 'Draft')) THEN
                        RAISE EXCEPTION 'ledger_integrity: cost and batch of a dispatched delivery line are immutable';
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_note_stock() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF OLD.status IN ('Posted', 'Cancelled') AND NEW.warehouse_id IS DISTINCT FROM OLD.warehouse_id THEN
                        RAISE EXCEPTION 'ledger_integrity: return warehouse of posted note % is immutable', OLD.id;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_grn_stock() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF OLD.status IN ('Posted', 'Cancelled') AND NEW.warehouse_id IS DISTINCT FROM OLD.warehouse_id THEN
                        RAISE EXCEPTION 'ledger_integrity: warehouse of posted goods receipt % is immutable', OLD.id;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_grn_line_stock() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF (NEW.batch_no IS DISTINCT FROM OLD.batch_no OR NEW.expiry_date IS DISTINCT FROM OLD.expiry_date)
                       AND EXISTS (SELECT 1 FROM goods_receipts g WHERE g.id = OLD.goods_receipt_id AND g.status <> 'Draft') THEN
                        RAISE EXCEPTION 'ledger_integrity: batch details of a posted goods receipt are immutable';
                    END IF;
                    RETURN NEW;
                END $$;

                -- Settings that stock values depend on are frozen once stock has moved.
                CREATE OR REPLACE FUNCTION rajex_guard_item_stock() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF (NEW.type <> OLD.type OR NEW.unit_id <> OLD.unit_id OR NEW.track_batch <> OLD.track_batch
                        OR NEW.inventory_account_id IS DISTINCT FROM OLD.inventory_account_id OR NEW.company_id <> OLD.company_id)
                       AND EXISTS (SELECT 1 FROM stock_movements m WHERE m.item_id = OLD.id) THEN
                        RAISE EXCEPTION 'ledger_integrity: type, unit, batch tracking and inventory account of item % cannot change after stock has moved', OLD.code;
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE OR REPLACE FUNCTION rajex_guard_valuation_method() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF NEW.inventory_valuation_method <> OLD.inventory_valuation_method
                       AND EXISTS (SELECT 1 FROM stock_movements m WHERE m.company_id = OLD.id) THEN
                        RAISE EXCEPTION 'ledger_integrity: the inventory valuation method cannot change after stock has moved';
                    END IF;
                    RETURN NEW;
                END $$;

                -- Customer note lines (from the sales guards): additionally allow the return cost to be recorded once, at posting.
                CREATE OR REPLACE FUNCTION rajex_guard_customer_note_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM customer_notes WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.note_id ELSE NEW.note_id END);
                    IF st IS NOT NULL AND st <> 'Draft' THEN
                        IF TG_OP = 'UPDATE' AND st IN ('Draft', 'PendingApproval') AND OLD.cost_value = 0
                           AND (to_jsonb(NEW) - 'cost_value') = (to_jsonb(OLD) - 'cost_value') THEN
                            RETURN NEW;
                        END IF;
                        RAISE EXCEPTION 'ledger_integrity: lines of a % customer note are immutable', st;
                    END IF;
                    RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END;
                END $$;

                CREATE TRIGGER trg_stock_movements_append_only BEFORE UPDATE OR DELETE ON stock_movements FOR EACH ROW EXECUTE FUNCTION rajex_guard_append_only();
                CREATE TRIGGER trg_stock_layer_consumptions_append_only BEFORE UPDATE OR DELETE ON stock_layer_consumptions FOR EACH ROW EXECUTE FUNCTION rajex_guard_append_only();
                CREATE TRIGGER trg_stock_adjustments_guard BEFORE UPDATE OR DELETE ON stock_adjustments FOR EACH ROW EXECUTE FUNCTION rajex_guard_stock_doc();
                CREATE TRIGGER trg_stock_adjustments_fields BEFORE UPDATE ON stock_adjustments FOR EACH ROW EXECUTE FUNCTION rajex_guard_stock_adjustment();
                CREATE TRIGGER trg_stock_transfers_guard BEFORE UPDATE OR DELETE ON stock_transfers FOR EACH ROW EXECUTE FUNCTION rajex_guard_stock_doc();
                CREATE TRIGGER trg_stock_transfers_fields BEFORE UPDATE ON stock_transfers FOR EACH ROW EXECUTE FUNCTION rajex_guard_stock_transfer();
                CREATE TRIGGER trg_stock_adjustment_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON stock_adjustment_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_stock_adjustment_line();
                CREATE TRIGGER trg_stock_transfer_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON stock_transfer_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_stock_transfer_line();
                CREATE TRIGGER trg_deliveries_stock BEFORE UPDATE ON deliveries FOR EACH ROW EXECUTE FUNCTION rajex_guard_delivery_stock();
                CREATE TRIGGER trg_delivery_lines_stock BEFORE UPDATE ON delivery_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_delivery_line_stock();
                CREATE TRIGGER trg_customer_notes_stock BEFORE UPDATE ON customer_notes FOR EACH ROW EXECUTE FUNCTION rajex_guard_note_stock();
                CREATE TRIGGER trg_goods_receipts_stock BEFORE UPDATE ON goods_receipts FOR EACH ROW EXECUTE FUNCTION rajex_guard_grn_stock();
                CREATE TRIGGER trg_goods_receipt_lines_stock BEFORE UPDATE ON goods_receipt_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_grn_line_stock();
                CREATE TRIGGER trg_items_stock BEFORE UPDATE ON items FOR EACH ROW EXECUTE FUNCTION rajex_guard_item_stock();
                CREATE TRIGGER trg_companies_valuation BEFORE UPDATE ON companies FOR EACH ROW EXECUTE FUNCTION rajex_guard_valuation_method();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_companies_valuation ON companies;
                DROP TRIGGER IF EXISTS trg_items_stock ON items;
                DROP TRIGGER IF EXISTS trg_goods_receipt_lines_stock ON goods_receipt_lines;
                DROP TRIGGER IF EXISTS trg_goods_receipts_stock ON goods_receipts;
                DROP TRIGGER IF EXISTS trg_customer_notes_stock ON customer_notes;
                DROP TRIGGER IF EXISTS trg_delivery_lines_stock ON delivery_lines;
                DROP TRIGGER IF EXISTS trg_deliveries_stock ON deliveries;
                DROP TRIGGER IF EXISTS trg_stock_transfer_lines_guard ON stock_transfer_lines;
                DROP TRIGGER IF EXISTS trg_stock_adjustment_lines_guard ON stock_adjustment_lines;
                DROP TRIGGER IF EXISTS trg_stock_transfers_fields ON stock_transfers;
                DROP TRIGGER IF EXISTS trg_stock_transfers_guard ON stock_transfers;
                DROP TRIGGER IF EXISTS trg_stock_adjustments_fields ON stock_adjustments;
                DROP TRIGGER IF EXISTS trg_stock_adjustments_guard ON stock_adjustments;
                DROP TRIGGER IF EXISTS trg_stock_layer_consumptions_append_only ON stock_layer_consumptions;
                DROP TRIGGER IF EXISTS trg_stock_movements_append_only ON stock_movements;
                CREATE OR REPLACE FUNCTION rajex_guard_customer_note_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM customer_notes WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.note_id ELSE NEW.note_id END);
                    IF st IS NOT NULL AND st <> 'Draft' THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of a % customer note are immutable', st;
                    END IF;
                    RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END;
                END $$;
                DROP FUNCTION IF EXISTS rajex_guard_valuation_method();
                DROP FUNCTION IF EXISTS rajex_guard_item_stock();
                DROP FUNCTION IF EXISTS rajex_guard_grn_line_stock();
                DROP FUNCTION IF EXISTS rajex_guard_grn_stock();
                DROP FUNCTION IF EXISTS rajex_guard_note_stock();
                DROP FUNCTION IF EXISTS rajex_guard_delivery_line_stock();
                DROP FUNCTION IF EXISTS rajex_guard_delivery_stock();
                DROP FUNCTION IF EXISTS rajex_guard_stock_transfer_line();
                DROP FUNCTION IF EXISTS rajex_guard_stock_adjustment_line();
                DROP FUNCTION IF EXISTS rajex_guard_stock_transfer();
                DROP FUNCTION IF EXISTS rajex_guard_stock_adjustment();
                DROP FUNCTION IF EXISTS rajex_guard_stock_doc();
                DROP FUNCTION IF EXISTS rajex_guard_append_only();
                """);
        }
    }
}
