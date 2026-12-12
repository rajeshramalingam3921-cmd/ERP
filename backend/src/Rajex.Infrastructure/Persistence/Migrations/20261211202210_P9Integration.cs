using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P9Integration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<List<string>>(
                name: "serial_nos",
                table: "supplier_debit_note_lines",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'::text[]");

            // P9-CUSTOM-SQL BEGIN: serials of a submitted debit note are as immutable as its quantities.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION rajex_guard_supplier_debit_note_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM supplier_debit_notes WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.note_id ELSE NEW.note_id END);
                    IF TG_OP = 'UPDATE' THEN
                        -- cost_value is filled in when the return leaves stock at posting time
                        IF st <> 'Draft' AND (NEW.quantity <> OLD.quantity OR NEW.rate <> OLD.rate OR NEW.taxable_amount <> OLD.taxable_amount
                            OR NEW.account_id <> OLD.account_id OR NEW.gst_rate <> OLD.gst_rate OR NEW.cgst <> OLD.cgst OR NEW.sgst <> OLD.sgst
                            OR NEW.igst <> OLD.igst OR NEW.supplier_invoice_line_id <> OLD.supplier_invoice_line_id
                            OR NEW.serial_nos IS DISTINCT FROM OLD.serial_nos
                            OR (st = 'Cancelled' AND NEW.cost_value <> OLD.cost_value)) THEN
                            RAISE EXCEPTION 'ledger_integrity: lines of a % supplier debit note are immutable', st;
                        END IF;
                        RETURN NEW;
                    END IF;
                    IF st IS NOT NULL AND st <> 'Draft' THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of a % supplier debit note cannot be added or removed', st;
                    END IF;
                    RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END;
                END $$;
                """);
            // P9-CUSTOM-SQL END
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // P9-CUSTOM-SQL BEGIN (down): the guard as P9Accounting created it.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION rajex_guard_supplier_debit_note_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE st text;
                BEGIN
                    SELECT status INTO st FROM supplier_debit_notes WHERE id = (CASE WHEN TG_OP = 'DELETE' THEN OLD.note_id ELSE NEW.note_id END);
                    IF TG_OP = 'UPDATE' THEN
                        -- cost_value is filled in when the return leaves stock at posting time
                        IF st <> 'Draft' AND (NEW.quantity <> OLD.quantity OR NEW.rate <> OLD.rate OR NEW.taxable_amount <> OLD.taxable_amount
                            OR NEW.account_id <> OLD.account_id OR NEW.gst_rate <> OLD.gst_rate OR NEW.cgst <> OLD.cgst OR NEW.sgst <> OLD.sgst
                            OR NEW.igst <> OLD.igst OR NEW.supplier_invoice_line_id <> OLD.supplier_invoice_line_id
                            OR (st = 'Cancelled' AND NEW.cost_value <> OLD.cost_value)) THEN
                            RAISE EXCEPTION 'ledger_integrity: lines of a % supplier debit note are immutable', st;
                        END IF;
                        RETURN NEW;
                    END IF;
                    IF st IS NOT NULL AND st <> 'Draft' THEN
                        RAISE EXCEPTION 'ledger_integrity: lines of a % supplier debit note cannot be added or removed', st;
                    END IF;
                    RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END;
                END $$;
                """);
            // P9-CUSTOM-SQL END (down)
            migrationBuilder.DropColumn(
                name: "serial_nos",
                table: "supplier_debit_note_lines");
        }
    }
}
