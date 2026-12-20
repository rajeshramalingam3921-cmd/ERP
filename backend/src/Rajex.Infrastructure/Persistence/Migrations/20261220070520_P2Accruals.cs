using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P2Accruals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "auto_reverse_on",
                table: "journals",
                type: "date",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_journals_pending_auto_reversal",
                table: "journals",
                columns: new[] { "company_id", "auto_reverse_on" },
                filter: "auto_reverse_on IS NOT NULL AND status = 'Posted'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_journals_auto_reverse_after_date",
                table: "journals",
                sql: "auto_reverse_on IS NULL OR auto_reverse_on > journal_date");

            // Once a journal leaves Draft its auto-reversal date is part of what was approved: it cannot be changed.
            migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION rajex_guard_journal_auto_reverse() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF OLD.status <> 'Draft' AND NEW.auto_reverse_on IS DISTINCT FROM OLD.auto_reverse_on THEN
        RAISE EXCEPTION 'ledger_integrity: the auto-reversal date of journal % cannot change after it leaves draft', OLD.id;
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER trg_journals_auto_reverse_guard BEFORE UPDATE ON journals
    FOR EACH ROW EXECUTE FUNCTION rajex_guard_journal_auto_reverse();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DROP TRIGGER IF EXISTS trg_journals_auto_reverse_guard ON journals;
DROP FUNCTION IF EXISTS rajex_guard_journal_auto_reverse();");

            migrationBuilder.DropIndex(
                name: "ix_journals_pending_auto_reversal",
                table: "journals");

            migrationBuilder.DropCheckConstraint(
                name: "ck_journals_auto_reverse_after_date",
                table: "journals");

            migrationBuilder.DropColumn(
                name: "auto_reverse_on",
                table: "journals");
        }
    }
}
