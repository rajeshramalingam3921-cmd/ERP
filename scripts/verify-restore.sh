#!/usr/bin/env bash
# Checks a (restored) database: ledger integrity, stock balances against the stock ledger, integrity triggers, and,
# when given, attachment files against their recorded SHA-256 and the backup manifest's row counts, ledger totals and
# triggers. Read-only. Exit code 0 = every check passed.
#
# Usage: PGHOST=… PGUSER=… PGPASSWORD=… ./verify-restore.sh <database> [--manifest <manifest.txt>] [--storage <dir>]
set -euo pipefail
db="${1:?usage: verify-restore.sh <database> [--manifest <file>] [--storage <dir>]}"; shift
manifest=""; storage=""
while [[ $# -gt 0 ]]; do
  case "$1" in
    --manifest) manifest="${2:?}"; shift 2 ;;
    --storage) storage="${2:?}"; shift 2 ;;
    *) echo "Unknown option: $1" >&2; exit 2 ;;
  esac
done
q() { psql -X -d "$db" -Atc "$1"; }
fail=0
check() { if [[ "$2" == "$3" ]]; then echo "OK    $1"; else echo "FAIL  $1 (got '$2', expected '$3')"; fail=1; fi; }

check "migrations applied" "$(q "SELECT count(*) > 0 FROM __ef_migrations_history")" "t"
check "unbalanced posted journals" "$(q "SELECT count(*) FROM (SELECT j.id FROM journals j JOIN journal_lines l ON l.journal_id = j.id WHERE j.status IN ('Posted','Reversed') GROUP BY j.id HAVING sum(l.debit) <> sum(l.credit)) x")" "0"
check "journal totals matching lines" "$(q "SELECT count(*) FROM journals j WHERE j.status IN ('Posted','Reversed') AND (j.total_debit, j.total_credit) <> (SELECT coalesce(sum(debit),0), coalesce(sum(credit),0) FROM journal_lines WHERE journal_id = j.id)")" "0"
check "ledger balances per company" "$(q "SELECT count(*) FROM (SELECT l.company_id FROM journal_lines l JOIN journals j ON j.id = l.journal_id WHERE j.status IN ('Posted','Reversed') GROUP BY l.company_id HAVING sum(l.debit) <> sum(l.credit)) x")" "0"
check "stock balances equal the stock ledger" "$(q "SELECT count(*) FROM stock_balances b FULL JOIN (SELECT item_id, warehouse_id, sum(quantity) qty, sum(value) val FROM stock_movements GROUP BY 1, 2) m
  ON m.item_id = b.item_id AND m.warehouse_id = b.warehouse_id
  WHERE coalesce(b.quantity, 0) <> coalesce(m.qty, 0) OR coalesce(b.value, 0) <> coalesce(m.val, 0)")" "0"
check "core integrity triggers installed" "$(q "SELECT count(*) FROM pg_trigger WHERE tgname IN ('trg_journals_guard','trg_journal_lines_guard','trg_audit_logs_append_only','trg_audit_logs_no_truncate','trg_stock_movements_append_only','trg_attachments_guard')")" "6"

if [[ -n "$storage" ]]; then
  missing=0; bad=0; total=0
  while IFS='|' read -r key hash; do
    [[ -z "$key" ]] && continue
    total=$((total + 1))
    [[ "$key" =~ ^[A-Za-z0-9/-]+$ && "$key" != *..* ]] || { bad=$((bad + 1)); continue; }
    if [[ ! -f "$storage/$key" ]]; then missing=$((missing + 1))
    elif [[ "$(sha256sum "$storage/$key" | cut -d' ' -f1)" != "$hash" ]]; then bad=$((bad + 1)); fi
  done < <(q "SELECT storage_key || '|' || sha256 FROM attachments ORDER BY storage_key")
  check "attachment files present ($total recorded)" "$missing" "0"
  check "attachment files matching their SHA-256" "$bad" "0"
fi

if [[ -n "$manifest" ]]; then
  [[ "$(head -1 "$manifest")" == "format rajex-backup-1" ]] || { echo "Not a backup manifest: $manifest" >&2; exit 2; }
  check "last migration as in the backup" "$(q "SELECT max(migration_id) FROM __ef_migrations_history")" "$(awk '$1=="last_migration"{print $2}' "$manifest")"
  diffs=0
  while read -r _ table n; do
    got=$(q "SELECT count(*) FROM public.\"$table\"")
    [[ "$got" == "$n" ]] || { echo "      $table: $got rows, backup had $n"; diffs=$((diffs + 1)); }
  done < <(awk '$1=="count"' "$manifest")
  check "row counts equal the backup ($(awk '$1=="count"' "$manifest" | wc -l) tables)" "$diffs" "0"
  expected_ledger=$(awk '$1=="ledger"{print $2, $3, $4}' "$manifest")
  actual_ledger=$(q "SELECT l.company_id || ' ' || sum(l.debit) || ' ' || sum(l.credit) FROM journal_lines l JOIN journals j ON j.id = l.journal_id
    WHERE j.status IN ('Posted','Reversed') GROUP BY l.company_id ORDER BY l.company_id")
  check "ledger totals per company equal the backup" "$([[ "$actual_ledger" == "$expected_ledger" ]] && echo same || echo different)" "same"
  expected_triggers=$(awk '$1=="trigger"{print $2, $3}' "$manifest")
  actual_triggers=$(q "SELECT c.relname || ' ' || t.tgname FROM pg_trigger t JOIN pg_class c ON c.oid = t.tgrelid WHERE NOT t.tgisinternal ORDER BY 1")
  check "triggers equal the backup ($(wc -l <<< "$expected_triggers"))" "$([[ "$actual_triggers" == "$expected_triggers" ]] && echo same || echo different)" "same"
fi

echo "companies=$(q "SELECT count(*) FROM companies") journals=$(q "SELECT count(*) FROM journals") lines=$(q "SELECT count(*) FROM journal_lines") stock_movements=$(q "SELECT count(*) FROM stock_movements") attachments=$(q "SELECT count(*) FROM attachments") audit_logs=$(q "SELECT count(*) FROM audit_logs")"
exit $fail
