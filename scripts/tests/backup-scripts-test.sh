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
sidecars=()
cleanup() {
  for p in "${sidecars[@]}"; do kill "$p" 2> /dev/null; done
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

pass() { echo "PASS  $1"; passed=$((passed + 1)); }
fail() { echo "FAIL  $1"; failed=$((failed + 1)); }

# The backup service's schedule (deploy/backup/run.sh), with the scripts in one folder as in its image. Four of them work in
# the background, each in its own folder, while the scripts are tested; the results are checked in part 6.
mkdir "$work/opt" && cp "$scripts"/{backup,restore,verify-restore,backup-drill}.sh "$scripts/../deploy/backup/run.sh" "$work/opt/"
sidecar() {   # sidecar <name> <setting...>
  mkdir -p "$work/$1/tmp"
  env PGDATABASE="$src" RAJEX_BACKUP_DIR="$work/$1" TMPDIR="$work/$1/tmp" "${@:2}" "$work/opt/run.sh" schedule > "$work/$1.log" 2>&1 &
  sidecars+=($!)
}
now="$(date -u +%s)"
mkdir "$work/waiting" "$work/missed"
echo "$now" | tee "$work/waiting/.last-backup" "$work/waiting/.last-drill" "$work/missed/.last-drill" > /dev/null
echo $((now - 2 * 86400)) > "$work/missed/.last-backup"
nightly=$(( (now + 70) / 60 * 60 ))                                    # the next full minute that is at least ten seconds away
far="$(date -u -d "@$((now + 43200))" +%H:%M)"                         # a nightly time that does not come during the test
sidecar new RAJEX_BACKUP_AT="$far"                                     # has never made a backup
sidecar waiting RAJEX_BACKUP_AT="$(date -u -d "@$nightly" +%H:%M)"     # nothing due before that minute
sidecar missed RAJEX_BACKUP_AT="$far"                                  # was off for two nights; the drill is up to date
sidecar failing RAJEX_BACKUP_AT="$far" PGDATABASE="$(newdb missing)" RAJEX_BACKUP_RETRY_SECONDS=1

# 1. Backup set and a full drill.
expect "backup writes a set" 0 "$scripts/backup.sh" "$src" "$work/sets"
set_dir="$(ls -d "$work/sets/${src}_"*)"
expect_output "backup reports the set" "Backup set written"
[[ -f "$set_dir/database.dump" && -f "$set_dir/files.tar.gz" && -f "$set_dir/manifest.txt" && -f "$set_dir/SHA256SUMS" ]] \
  && { echo "PASS  set has dump, files, manifest and checksums"; passed=$((passed + 1)); } || { echo "FAIL  set is incomplete"; failed=$((failed + 1)); }
# psql may have ended long before the script waits for it: hold every wait back a little.
echo 'trap '"'"'[[ "$BASH_COMMAND" == wait\ * ]] && sleep 0.5'"'"' DEBUG' > "$work/late-wait.sh"
expect "backup when psql ends early" 0 env BASH_ENV="$work/late-wait.sh" "$scripts/backup.sh" "$src" "$work/late-sets"
"$scripts/backup-drill.sh" "$src" "$work/drill-sets-2" > "$work/drill2.log" 2>&1 & second=$!
expect "drill passes" 0 "$scripts/backup-drill.sh" "$src" "$work/drill-sets"
expect_output "drill reports success" "DRILL PASSED"
wait "$second" && pass "a second drill at the same moment passes too" || { fail "a second drill at the same moment passes too"; cat "$work/drill2.log"; }
# A drill whose database name is taken: this stand-in for restore.sh creates the database first, as somebody else would have done.
mkdir "$work/taken" && cp "$scripts"/{backup,restore,verify-restore,backup-drill}.sh "$work/taken/" && mv "$work/taken/restore.sh" "$work/taken/real.sh"
printf '#!/usr/bin/env bash\necho "$2" > "$(dirname "$0")/name"; psql -X -d postgres -qc "CREATE DATABASE \\"$2\\""; exec "$(dirname "$0")/real.sh" "$@"\n' > "$work/taken/restore.sh"
chmod +x "$work/taken/restore.sh"
expect "drill refuses a database that is there already" 4 "$work/taken/backup-drill.sh" "$src" "$work/drill-sets"
taken="$(cat "$work/taken/name")"
[[ "$(psql -X -d "$taken" -Atc "SELECT 1")" == 1 ]] && pass "and leaves it alone" || fail "and leaves it alone"
[[ "$taken" == rajex_drill_* ]] && psql -X -d postgres -qc "DROP DATABASE IF EXISTS \"$taken\""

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

# 5b. A backup that fails leaves no unfinished set; no backup is made when the disk would run low.
mkdir "$work/bin" && printf '#!/bin/sh\necho partial > "$(echo "$*" | sed "s/.*--file=//")"\nexit 1\n' > "$work/bin/pg_dump" && chmod +x "$work/bin/pg_dump"
expect "a failed dump fails the backup" 1 env PATH="$work/bin:$PATH" "$scripts/backup.sh" "$src" "$work/unfinished"
[[ -z "$(ls -A "$work/unfinished")" ]] && pass "and leaves no unfinished set" || fail "and leaves no unfinished set"
expect "no backup when the disk would run low" 5 env RAJEX_BACKUP_MIN_FREE_MB=999999999 "$scripts/backup.sh" "$src" "$work/full"
expect_output "and the reason is told" "Not enough disk space, no backup made: [0-9]+ MB free"
[[ -z "$(ls -A "$work/full")" ]] && pass "and nothing is written" || fail "and nothing is written"
# A disk with 1 MB more than one and a half times the size of the data: enough for a backup, not for a drill with its restored copy.
data_kb="$(psql -d "$src" -Atc "SELECT pg_database_size(current_database()) / 1024")"
[[ -z "${RAJEX_STORAGE_PATH:-}" ]] || data_kb=$(( data_kb + $(du -sk "$RAJEX_STORAGE_PATH" | cut -f1) ))
mkdir "$work/disk" && printf '#!/bin/sh\necho "Filesystem 1024-blocks Used Available Capacity Mounted on"\necho "disk 0 0 %s 0%% /"\n' $(( data_kb * 3 / 2 + 1024 )) > "$work/disk/df" && chmod +x "$work/disk/df"
expect "a backup with room on the disk" 0 env PATH="$work/disk:$PATH" RAJEX_BACKUP_MIN_FREE_MB=1 "$scripts/backup.sh" "$src" "$work/room"
expect "a drill counts the space of the restored copy too" 5 env PATH="$work/disk:$PATH" RAJEX_BACKUP_MIN_FREE_MB=1 "$scripts/backup-drill.sh" "$src" "$work/room"

# 5c. The application goes on while its files are packed: the health check writes into the folder, and files are added.
live="$work/live"; mkdir -p "$live/a/b" && cp -r "$RAJEX_STORAGE_PATH/." "$live/" && head -c 30000000 /dev/urandom > "$live/a/b/large"
stop() { kill "$busy" 2> /dev/null && wait "$busy" 2> /dev/null; (( $? == 143 )) || fail "the writer had stopped by itself"; }
added=0
while :; do echo 1 > "$live/.health-1"; rm "$live/.health-1"; echo 1 > "$live/a/new-$((++added))"; echo 1 > "$live/a/new.tmp-1"; rm "$live/a/new.tmp-1"; sleep 0.01; done & busy=$!
expect "backup while the application writes into the folder" 0 env RAJEX_STORAGE_PATH="$live" "$scripts/backup.sh" "$src" "$work/live-sets"
stop
tar -xzOf "$work/live-sets/${src}_"*/files.tar.gz ./a/b/large 2> /dev/null | cmp -s - "$live/a/b/large" && pass "and it has the files that were there" || fail "and it has the files that were there"
while :; do echo 1 >> "$live/a/b/large"; done & busy=$!
expect "a file that changes meanwhile fails the backup" 1 env RAJEX_STORAGE_PATH="$live" "$scripts/backup.sh" "$src" "$work/changed-sets"
stop
expect_output "and is named" "tar: ./a/b/large: file changed as we read it"
[[ -z "$(ls -A "$work/changed-sets")" ]] && pass "and leaves no set behind" || fail "and leaves no set behind"

# 6. The backup service's schedule.
sets() { find "$work/$1/sets" -name SHA256SUMS 2> /dev/null | wc -l; }
until_true() { local end=$((SECONDS + $1)); while (( SECONDS < end )); do "${@:2}" && return 0; sleep 1; done; return 1; }
made() { [[ "$(sets "$1")" -ge 1 ]]; }
until_true 60 test -s "$work/new/.last-drill"
made new && grep -q '^DRILL PASSED' "$work/new.log" && pass "the first start makes a backup and a restore drill at once" || { fail "the first start makes a backup and a restore drill at once"; cat "$work/new.log"; }
until_true 30 made missed && [[ "$(cat "$work/missed/.last-backup")" -ge "$now" ]] && ! grep -q DRILL "$work/missed.log" && pass "a missed backup is made up for, without a needless drill" \
  || { fail "a missed backup is made up for, without a needless drill"; cat "$work/missed.log"; }
until_true $(( nightly + 40 - $(date -u +%s) )) made waiting
set_name="$(ls "$work/waiting/sets" | tail -n 1)"
[[ "$(ls "$work/waiting/sets" | wc -l)" == 1 && "$set_name" > "${src}_$(date -u -d "@$((nightly - 1))" +%Y%m%dT%H%M%SZ)" ]] && pass "the nightly backup runs at its time, not before ($set_name)" \
  || { fail "the nightly backup runs at its time, not before (time $(date -u -d "@$nightly" +%T), sets: $(ls "$work/waiting/sets"))"; cat "$work/waiting.log"; }
[[ "$(grep -c 'BACKUP FAILED' "$work/failing.log")" -ge 2 && -z "$(ls -A "$work/failing/sets")" && ! -e "$work/failing/.last-backup" ]] && pass "a failed backup is tried again and never counts as one" \
  || { fail "a failed backup is tried again and never counts as one"; cat "$work/failing.log"; }
stopping=$SECONDS; kill "${sidecars[0]}"; wait "${sidecars[0]}"; stopped=$?
[[ $stopped == 0 && $((SECONDS - stopping)) -le 5 ]] && pass "the service stops when it is told to" || fail "the service stops when it is told to (exit $stopped after $((SECONDS - stopping)) s)"
both() { env PGDATABASE="$src" RAJEX_BACKUP_DIR="$work/new" TMPDIR="$work/new/tmp" "$work/opt/run.sh" backup-now; }
before="$(sets new)"; both > "$work/both1.log" 2>&1 & both > "$work/both2.log" 2>&1; wait $!
[[ "$(sets new)" == $((before + 2)) ]] && pass "two backups at once wait for each other" || { fail "two backups at once wait for each other"; cat "$work/both1.log" "$work/both2.log"; }
expect "the health check passes with a fresh backup" 0 env PGDATABASE="$src" RAJEX_BACKUP_DIR="$work/new" TMPDIR="$work/new/tmp" "$work/opt/run.sh" health
echo $((now - 27 * 3600)) | tee "$work/old-start" > "$work/new/.last-backup"; cp "$work/old-start" "$work/new/tmp/.started"
expect "and fails when the last one is older than 26 hours" 1 env PGDATABASE="$src" RAJEX_BACKUP_DIR="$work/new" TMPDIR="$work/new/tmp" "$work/opt/run.sh" health

echo "$passed passed, $failed failed"
[[ $failed -eq 0 ]]
