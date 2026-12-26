#!/usr/bin/env bash
# Creates a backup set: a consistent PostgreSQL dump, the attachment files, and a manifest recording what the dump
# contains (row counts per table, ledger totals per company, installed triggers, last migration) taken from the SAME
# database snapshot as the dump, so a restore can be checked against it exactly.
#
# Usage: PGHOST=… PGUSER=… PGPASSWORD=… [RAJEX_STORAGE_PATH=/data/attachments] ./backup.sh <database> [output-dir]
# Credentials come from the standard PG* environment variables or ~/.pgpass, never from arguments.
# Output: <output-dir>/<database>_<UTC timestamp>/ with database.dump, files.tar.gz (when RAJEX_STORAGE_PATH is set),
# manifest.txt and SHA256SUMS.
# Optional: RAJEX_BACKUP_KEEP_DAYS=N removes backup sets of the same database older than N days from <output-dir>
# (only directories this script created, by name pattern). Off by default.
# Optional: RAJEX_BACKUP_MIN_FREE_MB=N makes no backup when it could leave less than N MB free on the disk of <output-dir>,
# so that backups never fill the disk the database works on. Off by default. The restore drill counts the space twice
# (RAJEX_BACKUP_COPIES=2): for the set and for the restored copy.
set -euo pipefail
db="${1:?usage: backup.sh <database> [output-dir]}"
out="${2:-./backups}"
[[ "$db" =~ ^[A-Za-z_][A-Za-z0-9_]{0,62}$ ]] || { echo "Invalid database name: $db" >&2; exit 2; }
mkdir -p "$out"

if [[ -n "${RAJEX_BACKUP_MIN_FREE_MB:-}" ]]; then
  [[ "$RAJEX_BACKUP_MIN_FREE_MB" =~ ^[0-9]+$ ]] || { echo "RAJEX_BACKUP_MIN_FREE_MB must be a whole number" >&2; exit 2; }
  # The most a set can need: the sizes before compression.
  needed_kb="$(psql -d "$db" -X -Atc "SELECT pg_database_size(current_database()) / 1024")"
  if [[ -d "${RAJEX_STORAGE_PATH:-}" ]]; then needed_kb=$(( needed_kb + $(du -sk "$RAJEX_STORAGE_PATH" | cut -f1) )); fi
  needed_kb=$(( needed_kb * ${RAJEX_BACKUP_COPIES:-1} ))
  free_kb="$(df -Pk "$out" | awk 'NR == 2 { print $4 }')"
  if (( free_kb - needed_kb < RAJEX_BACKUP_MIN_FREE_MB * 1024 )); then
    echo "Not enough disk space, no backup made: $(( free_kb / 1024 )) MB free, this can need $(( needed_kb / 1024 )) MB, and $RAJEX_BACKUP_MIN_FREE_MB MB must stay free." >&2
    exit 5
  fi
fi

# Every set gets a folder of its own (mkdir without -p). When another run has taken this second's name, the next second's is used.
new_set() { stamp="$(date -u +%Y%m%dT%H%M%SZ)"; set_dir="$out/${db}_${stamp}"; [[ ! -e "$set_dir" ]] && mkdir "$set_dir"; }
new_set || { sleep 1; new_set; } || { sleep 1; new_set; } || { echo "Cannot create $set_dir" >&2; exit 1; }
manifest="$set_dir/manifest.txt"
finished=0
trap '(( finished )) || rm -rf "$set_dir"' EXIT   # an unfinished set is no backup

# Hold one read-only transaction open for the whole dump: pg_dump reads the exported snapshot, and the manifest
# queries run inside the same transaction, so counts and totals describe exactly what is in the dump.
coproc PSQL { psql -d "$db" -X -q -At -v ON_ERROR_STOP=1 2>&1; }
psql_pid=$PSQL_PID   # bash unsets PSQL_PID as soon as psql has ended, which can be before the wait below
exec {to_psql}>&"${PSQL[1]}" {from_psql}<&"${PSQL[0]}"
eval "exec ${PSQL[1]}>&- ${PSQL[0]}<&-"   # keep only our copies, so closing to_psql ends psql
ask() {   # runs SQL in the snapshot transaction and prints its rows
  printf '%s\nSELECT %s;\n' "$1" "'__END__'" >&"$to_psql"
  local line
  while IFS= read -r line <&"$from_psql"; do
    [[ "$line" == "__END__" ]] && return 0
    [[ "$line" == ERROR:* || "$line" == FATAL:* ]] && { echo "psql: $line" >&2; return 1; }
    printf '%s\n' "$line"
  done
  echo "psql ended unexpectedly" >&2; return 1
}
snapshot="$(ask "BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY; SELECT pg_export_snapshot();")"

pg_dump --snapshot="$snapshot" --format=custom --compress=9 --no-owner --no-privileges --dbname="$db" --file="$set_dir/database.dump"

{
  echo "format rajex-backup-1"
  echo "database $db"
  echo "created_utc $stamp"
  echo "server_version $(ask "SHOW server_version;")"
  echo "last_migration $(ask "SELECT max(migration_id) FROM __ef_migrations_history;")"
  ask "SELECT 'count ' || table_name || ' ' || (xpath('/row/c/text()', query_to_xml(format('SELECT count(*) AS c FROM public.%I', table_name), false, true, '')))[1]::text
       FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE' ORDER BY table_name;"
  ask "SELECT 'ledger ' || l.company_id || ' ' || sum(l.debit) || ' ' || sum(l.credit) FROM journal_lines l JOIN journals j ON j.id = l.journal_id
       WHERE j.status IN ('Posted','Reversed') GROUP BY l.company_id ORDER BY l.company_id;"
  ask "SELECT 'trigger ' || c.relname || ' ' || t.tgname FROM pg_trigger t JOIN pg_class c ON c.oid = t.tgrelid WHERE NOT t.tgisinternal ORDER BY 1;"
} > "$manifest"
ask "COMMIT;" > /dev/null
exec {to_psql}>&-
wait "$psql_pid" 2>/dev/null || true

# Attachment files are written before their rows and never changed or deleted, so archiving after the snapshot
# includes every file the dump refers to (and possibly a few newer ones, which is harmless).
if [[ -n "${RAJEX_STORAGE_PATH:-}" ]]; then
  [[ -d "$RAJEX_STORAGE_PATH" ]] || { echo "RAJEX_STORAGE_PATH is not a directory: $RAJEX_STORAGE_PATH" >&2; exit 2; }
  # The application goes on working meanwhile. It adds files, and its health check puts a small one here every few seconds and
  # removes it again. tar then ends with status 1 and says that a folder has changed, which harms nothing: the files of the dump
  # were all there before. Everything else it says is an error, also that a file has changed.
  tar_status=0
  said="$(LC_ALL=C tar -C "$RAJEX_STORAGE_PATH" --exclude='*.tmp-*' --exclude='*.tmp' --exclude='.health-*' -czf "$set_dir/files.tar.gz" . 2>&1)" || tar_status=$?
  while (( tar_status )) && IFS= read -r line; do
    name="${line#tar: }"; name="${name%: file changed as we read it}"
    [[ "$line" == "tar: $name: file changed as we read it" && -d "$RAJEX_STORAGE_PATH/$name" ]] || { printf '%s\n' "$said" >&2; exit 1; }
  done <<< "$said"
  echo "files $(tar -tzf "$set_dir/files.tar.gz" | grep -vc '/$')" >> "$manifest"
else
  echo "files none" >> "$manifest"
fi

pg_restore --list "$set_dir/database.dump" > /dev/null   # the archive is readable
(cd "$set_dir" && sha256sum database.dump manifest.txt $( [[ -f files.tar.gz ]] && echo files.tar.gz ) > SHA256SUMS)
finished=1
echo "Backup set written: $set_dir ($(du -sh "$set_dir" | cut -f1))"

if [[ -n "${RAJEX_BACKUP_KEEP_DAYS:-}" ]]; then
  [[ "$RAJEX_BACKUP_KEEP_DAYS" =~ ^[0-9]+$ && "$RAJEX_BACKUP_KEEP_DAYS" -ge 1 ]] || { echo "RAJEX_BACKUP_KEEP_DAYS must be a whole number >= 1" >&2; exit 2; }
  find "$out" -mindepth 1 -maxdepth 1 -type d -regextype posix-extended -regex ".*/${db}_[0-9]{8}T[0-9]{6}Z" \
    -mtime "+$RAJEX_BACKUP_KEEP_DAYS" ! -path "$set_dir" -print -exec rm -rf {} + | sed 's/^/Removed old backup set: /'
fi
