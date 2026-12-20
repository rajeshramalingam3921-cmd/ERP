using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class P2GlClearing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "gl_clearings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    clearing_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    reversed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    reversed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reversal_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_gl_clearings", x => x.id);
                    table.CheckConstraint("ck_gl_clearings", "amount > 0 AND (status <> 'Reversed' OR (reversed_at IS NOT NULL AND reversed_by IS NOT NULL AND reversal_reason IS NOT NULL))");
                    table.ForeignKey(
                        name: "fk_gl_clearings_accounts_account_id",
                        column: x => x.account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_gl_clearings_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "gl_clearing_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    clearing_id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    journal_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_gl_clearing_lines", x => x.id);
                    table.CheckConstraint("ck_gl_clearing_lines", "amount <> 0");
                    table.ForeignKey(
                        name: "fk_gl_clearing_lines_gl_clearings_clearing_id",
                        column: x => x.clearing_id,
                        principalTable: "gl_clearings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_gl_clearing_lines_journal_lines_journal_line_id",
                        column: x => x.journal_line_id,
                        principalTable: "journal_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_gl_clearing_lines_clearing_id",
                table: "gl_clearing_lines",
                column: "clearing_id");

            migrationBuilder.CreateIndex(
                name: "ux_gl_clearing_lines_active",
                table: "gl_clearing_lines",
                column: "journal_line_id",
                unique: true,
                filter: "active");

            migrationBuilder.CreateIndex(
                name: "ix_gl_clearings_account_id",
                table: "gl_clearings",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ix_gl_clearings_company_id_account_id_clearing_date",
                table: "gl_clearings",
                columns: new[] { "company_id", "account_id", "clearing_date" });

            migrationBuilder.CreateIndex(
                name: "ix_gl_clearings_company_id_idempotency_key",
                table: "gl_clearings",
                columns: new[] { "company_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_gl_clearings_company_id_number",
                table: "gl_clearings",
                columns: new[] { "company_id", "number" },
                unique: true);

            // A clearing never changes except Active -> Reversed; reversing it opens its lines in the same statement. Never deleted.
            migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION rajex_guard_gl_clearing() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        RAISE EXCEPTION 'ledger_integrity: account clearings cannot be deleted; reverse instead';
    END IF;
    IF OLD.status <> 'Active' OR NEW.status <> 'Reversed' OR NEW.account_id <> OLD.account_id OR NEW.amount <> OLD.amount
        OR NEW.clearing_date <> OLD.clearing_date OR NEW.number <> OLD.number OR NEW.company_id <> OLD.company_id THEN
        RAISE EXCEPTION 'ledger_integrity: account clearing % can only be reversed', OLD.number;
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER trg_gl_clearings_guard BEFORE UPDATE OR DELETE ON gl_clearings
    FOR EACH ROW EXECUTE FUNCTION rajex_guard_gl_clearing();

CREATE OR REPLACE FUNCTION rajex_gl_clearing_reversed() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    UPDATE gl_clearing_lines SET active = false WHERE clearing_id = NEW.id AND active;
    RETURN NULL;
END $$;
CREATE TRIGGER trg_gl_clearings_reversed AFTER UPDATE OF status ON gl_clearings
    FOR EACH ROW WHEN (NEW.status = 'Reversed' AND OLD.status = 'Active') EXECUTE FUNCTION rajex_gl_clearing_reversed();

CREATE OR REPLACE FUNCTION rajex_guard_gl_clearing_line() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE v_status text;
BEGIN
    IF TG_OP = 'DELETE' THEN
        RAISE EXCEPTION 'ledger_integrity: account clearing lines cannot be deleted';
    END IF;
    SELECT status INTO v_status FROM gl_clearings WHERE id = NEW.clearing_id;
    IF TG_OP = 'INSERT' THEN
        IF v_status IS DISTINCT FROM 'Active' OR NOT NEW.active THEN
            RAISE EXCEPTION 'ledger_integrity: lines are added only to an active clearing';
        END IF;
        RETURN NEW;
    END IF;
    IF v_status IS DISTINCT FROM 'Reversed' OR NEW.active OR NOT OLD.active OR NEW.journal_line_id <> OLD.journal_line_id
        OR NEW.clearing_id <> OLD.clearing_id OR NEW.amount <> OLD.amount THEN
        RAISE EXCEPTION 'ledger_integrity: account clearing lines change only when the clearing is reversed';
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER trg_gl_clearing_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON gl_clearing_lines
    FOR EACH ROW EXECUTE FUNCTION rajex_guard_gl_clearing_line();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DROP TRIGGER IF EXISTS trg_gl_clearing_lines_guard ON gl_clearing_lines;
DROP TRIGGER IF EXISTS trg_gl_clearings_reversed ON gl_clearings;
DROP TRIGGER IF EXISTS trg_gl_clearings_guard ON gl_clearings;
DROP FUNCTION IF EXISTS rajex_guard_gl_clearing_line();
DROP FUNCTION IF EXISTS rajex_gl_clearing_reversed();
DROP FUNCTION IF EXISTS rajex_guard_gl_clearing();");

            migrationBuilder.DropTable(
                name: "gl_clearing_lines");

            migrationBuilder.DropTable(
                name: "gl_clearings");
        }
    }
}
