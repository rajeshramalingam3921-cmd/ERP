using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Database-level guards that hold even if application code is bypassed or buggy:
    /// posted journals are immutable, postings must balance and fall in an open period,
    /// and the audit log is append-only.
    /// </summary>
    public partial class LedgerIntegrityGuards : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
CREATE OR REPLACE FUNCTION rajex_journals_guard() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE
    v_dr numeric; v_cr numeric; v_count int; v_period_status text; v_fy_status text;
BEGIN
    IF TG_OP = 'DELETE' THEN
        IF OLD.status <> 'Draft' THEN
            RAISE EXCEPTION 'ledger_integrity: only draft journals can be deleted (journal %, status %)', OLD.id, OLD.status;
        END IF;
        RETURN OLD;
    END IF;

    IF TG_OP = 'INSERT' THEN
        IF NEW.status NOT IN ('Draft') THEN
            RAISE EXCEPTION 'ledger_integrity: journals must be inserted as Draft';
        END IF;
        RETURN NEW;
    END IF;

    -- UPDATE
    IF OLD.status = 'Reversed' OR OLD.status = 'Cancelled' THEN
        RAISE EXCEPTION 'ledger_integrity: % journal % is immutable', OLD.status, OLD.id;
    END IF;

    IF OLD.status = 'Posted' THEN
        IF NEW.status <> 'Reversed' OR NEW.reversed_by_id IS NULL
           OR NEW.company_id <> OLD.company_id OR NEW.branch_id <> OLD.branch_id
           OR NEW.journal_date <> OLD.journal_date OR NEW.number IS DISTINCT FROM OLD.number
           OR NEW.total_debit <> OLD.total_debit OR NEW.total_credit <> OLD.total_credit
           OR NEW.period_id IS DISTINCT FROM OLD.period_id OR NEW.financial_year_id IS DISTINCT FROM OLD.financial_year_id
           OR NEW.type <> OLD.type OR NEW.narration <> OLD.narration
           OR NEW.source_type <> OLD.source_type OR NEW.source_id IS DISTINCT FROM OLD.source_id THEN
            RAISE EXCEPTION 'ledger_integrity: posted journal % cannot be modified; use a reversal', OLD.id;
        END IF;
        RETURN NEW;
    END IF;

    IF NEW.status = 'Posted' THEN
        SELECT coalesce(sum(debit),0), coalesce(sum(credit),0), count(*) INTO v_dr, v_cr, v_count
          FROM journal_lines WHERE journal_id = NEW.id;
        IF v_count < 2 OR v_dr <> v_cr OR v_dr <> NEW.total_debit OR v_cr <> NEW.total_credit THEN
            RAISE EXCEPTION 'ledger_integrity: journal % is not balanced (dr %, cr %, lines %)', NEW.id, v_dr, v_cr, v_count;
        END IF;
        SELECT p.status, f.status INTO v_period_status, v_fy_status
          FROM accounting_periods p JOIN financial_years f ON f.id = p.financial_year_id
         WHERE p.id = NEW.period_id AND p.company_id = NEW.company_id
           AND NEW.journal_date BETWEEN p.start_date AND p.end_date;
        IF v_period_status IS DISTINCT FROM 'Open' OR v_fy_status IS DISTINCT FROM 'Open' THEN
            RAISE EXCEPTION 'ledger_integrity: journal % date % is not in an open period', NEW.id, NEW.journal_date;
        END IF;
    END IF;
    RETURN NEW;
END $$;

CREATE TRIGGER trg_journals_guard BEFORE INSERT OR UPDATE OR DELETE ON journals
    FOR EACH ROW EXECUTE FUNCTION rajex_journals_guard();

CREATE OR REPLACE FUNCTION rajex_journal_lines_guard() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE v_status text; v_company uuid; v_journal uuid;
BEGIN
    v_journal := CASE WHEN TG_OP = 'DELETE' THEN OLD.journal_id ELSE NEW.journal_id END;
    SELECT status, company_id INTO v_status, v_company FROM journals WHERE id = v_journal;
    IF v_status IS DISTINCT FROM 'Draft' THEN
        RAISE EXCEPTION 'ledger_integrity: lines of a % journal cannot be changed', v_status;
    END IF;
    IF TG_OP = 'UPDATE' AND NEW.journal_id <> OLD.journal_id THEN
        RAISE EXCEPTION 'ledger_integrity: journal lines cannot move between journals';
    END IF;
    IF TG_OP <> 'DELETE' AND NEW.company_id <> v_company THEN
        RAISE EXCEPTION 'ledger_integrity: line company does not match journal company';
    END IF;
    RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END;
END $$;

CREATE TRIGGER trg_journal_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON journal_lines
    FOR EACH ROW EXECUTE FUNCTION rajex_journal_lines_guard();

CREATE OR REPLACE FUNCTION rajex_audit_logs_append_only() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    RAISE EXCEPTION 'ledger_integrity: audit_logs is append-only';
END $$;

CREATE TRIGGER trg_audit_logs_append_only BEFORE UPDATE OR DELETE ON audit_logs
    FOR EACH ROW EXECUTE FUNCTION rajex_audit_logs_append_only();
CREATE TRIGGER trg_audit_logs_no_truncate BEFORE TRUNCATE ON audit_logs
    FOR EACH STATEMENT EXECUTE FUNCTION rajex_audit_logs_append_only();
""");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
DROP TRIGGER IF EXISTS trg_audit_logs_no_truncate ON audit_logs;
DROP TRIGGER IF EXISTS trg_audit_logs_append_only ON audit_logs;
DROP FUNCTION IF EXISTS rajex_audit_logs_append_only();
DROP TRIGGER IF EXISTS trg_journal_lines_guard ON journal_lines;
DROP FUNCTION IF EXISTS rajex_journal_lines_guard();
DROP TRIGGER IF EXISTS trg_journals_guard ON journals;
DROP FUNCTION IF EXISTS rajex_journals_guard();
""");
        }
    }
}
