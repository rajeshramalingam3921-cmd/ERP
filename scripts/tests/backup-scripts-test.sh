#!/usr/bin/env bash
# Tests for the backup scripts against a development database that already holds data (in CI: the browser-test
# database). The source is only read; every database this test creates is named rajex_bkptest_* and dropped at the end.
#
# Usage: PGHOST=… PGUSER=… PGPASSWORD=… RAJEX_STORAGE_PATH=<source attachment dir> ./backup-scripts-test.sh <source-database>
set -uo pipefail
scripts="$(cd "$(dirname "$0")/.." && pwd)"
src="${1:?usage: backup-scripts-test.sh <source-database>}"
: "${RAJEX_STORAGE_PATH:?set RAJEX_STORAGE_PATH to the source attachment directory}"
work="$(mktemp -d "${TMPDIR:-/tmp}/rajex-bkptest.XXXXXX")"
run_id="$(date -u +%H%M%S)$$"
passed=0; failed=0
cleanup() {
  # Only the scratch databases of this run (names are created inside $(…) subshells, so they are found by prefix).
  for d in $(psql -X -d postgres -Atc "SELECT datname FROM pg_database WHERE datname LIKE 'rajex\_bkptest\_${run_id}\_%'"); do
    psql -X -d postgres -qc "DROP DATABASE IF EXISTS \"$d\""
  done
  rm -rf "$work"
}
trap cleanup EXIT
newdb() { echo "rajex_bkptest_${run_id}_$1"; }
expect() {   # expect <name> <expected exit code> <command...>
  local name="$1" want="$2"; shift 2
  "$@" > "$work/last.log" 2>&1; local got=$?
  if [[ "$got" == "$want" ]]; then echo "PASS  $name"; passed=$((passed + 1))
  else echo "FAIL  $name (exit $got, expected $want)"; sed 's/^/      /' "$work/last.log"; failed=$((failed + 1)); fi
}
expect_output() {   # expect_output <name> <regex> — checks the last command's output
  if grep -qE "$2" "$work/last.log"; then echo "PASS  $1"; passed=$((passed + 1)); else echo "FAIL  $1 (no '$2' in output)"; failed=$((failed + 1)); fi
}

# 1. Backup set and a full drill.
expect "backup writes a set" 0 "$scripts/backup.sh" "$src" "$work/sets"
set_dir="$(ls -d "$work/sets/${src}_"*)"
expect_output "backup reports the set" "Backup set written"
[[ -f "$set_dir/database.dump" && -f "$set_dir/files.tar.gz" && -f "$set_dir/manifest.txt" && -f "$set_dir/SHA256SUMS" ]] \
  && { echo "PASS  set has dump, files, manifest and checksums"; passed=$((passed + 1)); } || { echo "FAIL  set is incomplete"; failed=$((failed + 1)); }
# psql may have ended long before the script waits for it: hold every wait back a little.
echo 'trap '"'"'[[ "$BASH_COMMAND" == wait\ * ]] && sleep 0.5'"'"' DEBUG' > "$work/late-wait.sh"
expect "backup when psql ends early" 0 env BASH_ENV="$work/late-wait.sh" "$scripts/backup.sh" "$src" "$work/late-sets"
expect "drill passes" 0 "$scripts/backup-drill.sh" "$src" "$work/drill-sets"
expect_output "drill reports success" "DRILL PASSED"

# 2. Restore and verify against the manifest.
good="$(newdb good)"
expect "restore into a new database and directory" 0 "$scripts/restore.sh" "$set_dir" "$good" "$work/files-good"
expect "verify passes on the restored copy" 0 "$scripts/verify-restore.sh" "$good" --manifest "$set_dir/manifest.txt" --storage "$work/files-good"

# 3. Restore refuses to overwrite or to use damaged input.
expect "restore refuses an existing database" 4 "$scripts/restore.sh" "$set_dir" "$good" "$work/files-other"
mkdir -p "$work/files-busy" && touch "$work/files-busy/x"
expect "restore refuses a non-empty storage directory" 4 "$scripts/restore.sh" "$set_dir" "$(newdb busy)" "$work/files-busy"
expect "restore needs a storage directory for a set with files" 2 "$scripts/restore.sh" "$set_dir" "$(newdb nostore)"
expect "restore refuses an invalid database name" 2 "$scripts/restore.sh" "$set_dir" "bad-name;drop" "$work/files-x"
cp -r "$set_dir" "$work/tampered"
printf 'x' >> "$work/tampered/database.dump"
expect "restore refuses a dump whose checksum does not match" 3 "$scripts/restore.sh" "$work/tampered" "$(newdb tampered)" "$work/files-t"
cp -r "$set_dir" "$work/tampered-manifest"
sed -i 's/^count journals .*/count journals 0/' "$work/tampered-manifest/manifest.txt"
expect "restore refuses an edited manifest" 3 "$scripts/restore.sh" "$work/tampered-manifest" "$(newdb tmanifest)" "$work/files-m"

# 4. Verify detects damage in a restored copy (changes made only in the scratch copy).
bad="$(newdb bad)"
"$scripts/restore.sh" "$set_dir" "$bad" "$work/files-bad" > /dev/null
key="$(psql -X -d "$bad" -Atc "SELECT storage_key FROM attachments ORDER BY uploaded_at LIMIT 1")"
if [[ -n "$key" ]]; then
  printf 'tampered' >> "$work/files-bad/$key"
  expect "verify detects an altered attachment file" 1 "$scripts/verify-restore.sh" "$bad" --storage "$work/files-bad"
  expect_output "verify names the hash check" "FAIL  attachment files matching their SHA-256"
  rm "$work/files-bad/$key"
  expect "verify detects a missing attachment file" 1 "$scripts/verify-restore.sh" "$bad" --storage "$work/files-bad"
  expect_output "verify names the missing file check" "FAIL  attachment files present"
else
  echo "SKIP  attachment checks (source has no attachments)"
fi
psql -X -d "$bad" -qc "DELETE FROM notification_sources WHERE audit_log_id IN (SELECT audit_log_id FROM notification_sources LIMIT 1); INSERT INTO notification_sources (audit_log_id, processed_at) VALUES (-1, now());" > /dev/null
psql -X -d "$bad" -qc "INSERT INTO notification_sources (audit_log_id, processed_at) VALUES (-2, now());" > /dev/null
expect "verify detects a row-count difference" 1 "$scripts/verify-restore.sh" "$bad" --manifest "$set_dir/manifest.txt"
expect_output "verify names the table" "notification_sources: [0-9]+ rows, backup had"
psql -X -d "$bad" -qc "ALTER TABLE journal_lines DISABLE TRIGGER USER; UPDATE journal_lines SET debit = debit + 1 WHERE id = (SELECT l.id FROM journal_lines l JOIN journals j ON j.id = l.journal_id WHERE j.status = 'Posted' AND l.debit > 0 LIMIT 1);" > /dev/null
expect "verify detects an unbalanced ledger" 1 "$scripts/verify-restore.sh" "$bad"
expect_output "verify names the ledger check" "FAIL  unbalanced posted journals"
psql -X -d "$bad" -qc "DROP TRIGGER trg_attachments_guard ON attachments" > /dev/null
expect "verify detects a missing integrity trigger" 1 "$scripts/verify-restore.sh" "$bad" --manifest "$set_dir/manifest.txt"
expect_output "verify names the trigger check" "FAIL  core integrity triggers installed"

# 4b. A backup taken while rows are being written still matches its manifest exactly (one snapshot for both).
#     The writes go to a scratch copy, never to the source.
live="$(newdb live)"
"$scripts/restore.sh" "$set_dir" "$live" "$work/files-live" > /dev/null
( for i in $(seq 1 400); do psql -X -d "$live" -qc "INSERT INTO notification_sources (audit_log_id, processed_at) VALUES (-1000000 - $i, now())" || break; done ) &
writer=$!
sleep 0.3
expect "backup during concurrent writes" 0 "$scripts/backup.sh" "$live" "$work/live-sets"
wait "$writer"
live_set="$(ls -d "$work/live-sets/${live}_"*)"
check_db="$(newdb livecheck)"
"$scripts/restore.sh" "$live_set" "$check_db" "$work/files-livecheck" > /dev/null
expect "restored copy matches the manifest taken during writes" 0 "$scripts/verify-restore.sh" "$check_db" --manifest "$live_set/manifest.txt"
rows_then=$(awk '$1=="count" && $2=="notification_sources"{print $3}' "$live_set/manifest.txt")
rows_now=$(psql -X -d "$live" -Atc "SELECT count(*) FROM notification_sources")
[[ "$rows_now" -gt "$rows_then" ]] && { echo "PASS  writes continued after the snapshot ($rows_then in backup, $rows_now now)"; passed=$((passed + 1)); } \
  || echo "NOTE  writes finished before the snapshot; consistency was not exercised ($rows_then / $rows_now)"

# 5. Retention removes only old sets of the same database, matched by name.
mkdir -p "$work/ret/${src}_20200101T000000Z" "$work/ret/other_20200101T000000Z" "$work/ret/${src}_notes"
touch -d '2020-01-02' "$work/ret/${src}_20200101T000000Z" "$work/ret/other_20200101T000000Z" "$work/ret/${src}_notes"
expect "backup with retention" 0 env RAJEX_BACKUP_KEEP_DAYS=7 "$scripts/backup.sh" "$src" "$work/ret"
[[ ! -d "$work/ret/${src}_20200101T000000Z" && -d "$work/ret/other_20200101T000000Z" && -d "$work/ret/${src}_notes" && $(ls -d "$work/ret/${src}_"2* | wc -l) == 1 ]] \
  && { echo "PASS  retention removed only the old set of this database"; passed=$((passed + 1)); } || { echo "FAIL  retention removed the wrong directories"; ls "$work/ret"; failed=$((failed + 1)); }

echo "$passed passed, $failed failed"
[[ $failed -eq 0 ]]
