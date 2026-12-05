using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rajex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BankReconciliation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "bank_matches",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bank_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    suggested = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bank_matches", x => x.id);
                    table.ForeignKey(
                        name: "fk_bank_matches_accounts_bank_account_id",
                        column: x => x.bank_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bank_matches_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "bank_statements",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bank_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_date = table.Column<DateOnly>(type: "date", nullable: false),
                    to_date = table.Column<DateOnly>(type: "date", nullable: false),
                    opening_balance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    closing_balance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    file_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    content_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bank_statements", x => x.id);
                    table.CheckConstraint("ck_bank_statements", "to_date >= from_date");
                    table.ForeignKey(
                        name: "fk_bank_statements_accounts_bank_account_id",
                        column: x => x.bank_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bank_statements_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "bank_match_journal_lines",
                columns: table => new
                {
                    match_id = table.Column<Guid>(type: "uuid", nullable: false),
                    journal_line_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bank_match_journal_lines", x => new { x.match_id, x.journal_line_id });
                    table.ForeignKey(
                        name: "fk_bank_match_journal_lines_bank_matches_match_id",
                        column: x => x.match_id,
                        principalTable: "bank_matches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_bank_match_journal_lines_journal_lines_journal_line_id",
                        column: x => x.journal_line_id,
                        principalTable: "journal_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "bank_statement_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    statement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bank_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    transaction_date = table.Column<DateOnly>(type: "date", nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    balance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bank_statement_lines", x => x.id);
                    table.CheckConstraint("ck_bank_statement_lines", "amount <> 0");
                    table.ForeignKey(
                        name: "fk_bank_statement_lines_accounts_bank_account_id",
                        column: x => x.bank_account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bank_statement_lines_bank_statements_statement_id",
                        column: x => x.statement_id,
                        principalTable: "bank_statements",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "bank_match_statement_lines",
                columns: table => new
                {
                    match_id = table.Column<Guid>(type: "uuid", nullable: false),
                    statement_line_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bank_match_statement_lines", x => new { x.match_id, x.statement_line_id });
                    table.ForeignKey(
                        name: "fk_bank_match_statement_lines_bank_matches_match_id",
                        column: x => x.match_id,
                        principalTable: "bank_matches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_bank_match_statement_lines_bank_statement_lines_statement_l",
                        column: x => x.statement_line_id,
                        principalTable: "bank_statement_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_bank_match_journal_lines_journal_line_id",
                table: "bank_match_journal_lines",
                column: "journal_line_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bank_match_statement_lines_statement_line_id",
                table: "bank_match_statement_lines",
                column: "statement_line_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bank_matches_bank_account_id",
                table: "bank_matches",
                column: "bank_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_bank_matches_company_id_bank_account_id",
                table: "bank_matches",
                columns: new[] { "company_id", "bank_account_id" });

            migrationBuilder.CreateIndex(
                name: "ix_bank_statement_lines_bank_account_id_transaction_date",
                table: "bank_statement_lines",
                columns: new[] { "bank_account_id", "transaction_date" });

            migrationBuilder.CreateIndex(
                name: "ix_bank_statement_lines_statement_id_line_no",
                table: "bank_statement_lines",
                columns: new[] { "statement_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bank_statements_bank_account_id_content_hash",
                table: "bank_statements",
                columns: new[] { "bank_account_id", "content_hash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bank_statements_company_id_bank_account_id_from_date",
                table: "bank_statements",
                columns: new[] { "company_id", "bank_account_id", "from_date" });

            migrationBuilder.Sql("""
                CREATE FUNCTION rajex_guard_bank_immutable() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'ledger_integrity: % rows cannot be changed', TG_TABLE_NAME;
                END $$;
                CREATE TRIGGER trg_bank_statements_guard BEFORE UPDATE ON bank_statements FOR EACH ROW EXECUTE FUNCTION rajex_guard_bank_immutable();
                CREATE TRIGGER trg_bank_statement_lines_guard BEFORE UPDATE ON bank_statement_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_bank_immutable();
                CREATE TRIGGER trg_bank_matches_guard BEFORE UPDATE ON bank_matches FOR EACH ROW EXECUTE FUNCTION rajex_guard_bank_immutable();
                CREATE TRIGGER trg_bank_match_statement_lines_guard BEFORE UPDATE ON bank_match_statement_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_bank_immutable();
                CREATE TRIGGER trg_bank_match_journal_lines_guard BEFORE UPDATE ON bank_match_journal_lines FOR EACH ROW EXECUTE FUNCTION rajex_guard_bank_immutable();

                -- At commit: every match has at least two lines, all on its bank ledger, and both sides equal its amount.
                CREATE FUNCTION rajex_check_bank_match() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE
                    mid uuid;
                    m bank_matches%ROWTYPE;
                    s_total numeric; s_count int; s_bad int; j_total numeric; j_count int; j_bad int;
                BEGIN
                    IF TG_TABLE_NAME = 'bank_matches' THEN mid := NEW.id; ELSE mid := NEW.match_id; END IF;
                    SELECT * INTO m FROM bank_matches WHERE id = mid;
                    IF NOT FOUND THEN RETURN NULL; END IF;
                    SELECT coalesce(sum(l.amount), 0), count(*), count(*) FILTER (WHERE l.bank_account_id <> m.bank_account_id)
                      INTO s_total, s_count, s_bad
                      FROM bank_match_statement_lines x JOIN bank_statement_lines l ON l.id = x.statement_line_id WHERE x.match_id = mid;
                    SELECT coalesce(sum(l.debit - l.credit), 0), count(*), count(*) FILTER (WHERE l.account_id <> m.bank_account_id)
                      INTO j_total, j_count, j_bad
                      FROM bank_match_journal_lines x JOIN journal_lines l ON l.id = x.journal_line_id WHERE x.match_id = mid;
                    IF s_bad > 0 OR j_bad > 0 THEN RAISE EXCEPTION 'ledger_integrity: bank match % has a line on another ledger', mid; END IF;
                    IF s_count + j_count < 2 THEN RAISE EXCEPTION 'ledger_integrity: bank match % needs at least two lines', mid; END IF;
                    IF (s_count > 0 AND s_total <> m.amount) OR (j_count > 0 AND j_total <> m.amount) OR ((s_count = 0 OR j_count = 0) AND m.amount <> 0) THEN
                        RAISE EXCEPTION 'ledger_integrity: bank match % does not balance', mid;
                    END IF;
                    RETURN NULL;
                END $$;
                CREATE CONSTRAINT TRIGGER trg_bank_matches_check AFTER INSERT ON bank_matches DEFERRABLE INITIALLY DEFERRED
                    FOR EACH ROW EXECUTE FUNCTION rajex_check_bank_match();
                CREATE CONSTRAINT TRIGGER trg_bank_match_statement_lines_check AFTER INSERT ON bank_match_statement_lines DEFERRABLE INITIALLY DEFERRED
                    FOR EACH ROW EXECUTE FUNCTION rajex_check_bank_match();
                CREATE CONSTRAINT TRIGGER trg_bank_match_journal_lines_check AFTER INSERT ON bank_match_journal_lines DEFERRABLE INITIALLY DEFERRED
                    FOR EACH ROW EXECUTE FUNCTION rajex_check_bank_match();

                INSERT INTO role_permissions (role_id, permission)
                SELECT r.id, p.permission
                FROM roles r
                CROSS JOIN (VALUES ('bank.view'),('bank.reconcile')) AS p(permission)
                WHERE r.is_system AND r.name = 'Administrator'
                ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM role_permissions WHERE permission IN ('bank.view', 'bank.reconcile');");
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_bank_matches_check ON bank_matches;
                DROP TRIGGER IF EXISTS trg_bank_match_statement_lines_check ON bank_match_statement_lines;
                DROP TRIGGER IF EXISTS trg_bank_match_journal_lines_check ON bank_match_journal_lines;
                DROP FUNCTION IF EXISTS rajex_check_bank_match();
                DROP TRIGGER IF EXISTS trg_bank_statements_guard ON bank_statements;
                DROP TRIGGER IF EXISTS trg_bank_statement_lines_guard ON bank_statement_lines;
                DROP TRIGGER IF EXISTS trg_bank_matches_guard ON bank_matches;
                DROP TRIGGER IF EXISTS trg_bank_match_statement_lines_guard ON bank_match_statement_lines;
                DROP TRIGGER IF EXISTS trg_bank_match_journal_lines_guard ON bank_match_journal_lines;
                DROP FUNCTION IF EXISTS rajex_guard_bank_immutable();
                """);

            migrationBuilder.DropTable(
                name: "bank_match_journal_lines");

            migrationBuilder.DropTable(
                name: "bank_match_statement_lines");

            migrationBuilder.DropTable(
                name: "bank_matches");

            migrationBuilder.DropTable(
                name: "bank_statement_lines");

            migrationBuilder.DropTable(
                name: "bank_statements");
        }
    }
}
