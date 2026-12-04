#!/usr/bin/env bash
# Checks a database's ledger integrity: every posted journal balances, journal totals match their lines,
# the ledger as a whole balances, and the integrity triggers are installed. Exit code 0 = OK.
# Usage: PGHOST=… PGUSER=… PGPASSWORD=… ./verify-restore.sh <database>
set -euo pipefail
db="${1:?usage: verify-restore.sh <database>}"
q() { psql -d "$db" -Atc "$1"; }
fail=0
check() { if [[ "$2" == "$3" ]]; then echo "OK    $1"; else echo "FAIL  $1 (got '$2', expected '$3')"; fail=1; fi; }

check "migrations applied" "$(q "SELECT count(*) > 0 FROM __ef_migrations_history")" "t"
check "unbalanced posted journals" "$(q "SELECT count(*) FROM (SELECT j.id FROM journals j JOIN journal_lines l ON l.journal_id = j.id WHERE j.status IN ('Posted','Reversed') GROUP BY j.id HAVING sum(l.debit) <> sum(l.credit)) x")" "0"
check "journal totals matching lines" "$(q "SELECT count(*) FROM journals j WHERE j.status IN ('Posted','Reversed') AND (j.total_debit, j.total_credit) <> (SELECT coalesce(sum(debit),0), coalesce(sum(credit),0) FROM journal_lines WHERE journal_id = j.id)")" "0"
check "ledger balances per company" "$(q "SELECT count(*) FROM (SELECT l.company_id FROM journal_lines l JOIN journals j ON j.id = l.journal_id WHERE j.status IN ('Posted','Reversed') GROUP BY l.company_id HAVING sum(l.debit) <> sum(l.credit)) x")" "0"
check "integrity triggers installed" "$(q "SELECT count(*) FROM pg_trigger WHERE tgname IN ('trg_journals_guard','trg_journal_lines_guard','trg_audit_logs_append_only','trg_audit_logs_no_truncate')")" "4"
echo "companies=$(q "SELECT count(*) FROM companies") journals=$(q "SELECT count(*) FROM journals") lines=$(q "SELECT count(*) FROM journal_lines") audit_logs=$(q "SELECT count(*) FROM audit_logs")"
exit $fail
