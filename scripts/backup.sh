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
set -euo pipefail
db="${1:?usage: backup.sh <database> [output-dir]}"
out="${2:-./backups}"
[[ "$db" =~ ^[A-Za-z_][A-Za-z0-9_]{0,62}$ ]] || { echo "Invalid database name: $db" >&2; exit 2; }
stamp="$(date -u +%Y%m%dT%H%M%SZ)"
set_dir="$out/${db}_${stamp}"
mkdir -p "$set_dir"
manifest="$set_dir/manifest.txt"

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
  tar -C "$RAJEX_STORAGE_PATH" --exclude='*.tmp-*' -czf "$set_dir/files.tar.gz" .
  echo "files $(tar -tzf "$set_dir/files.tar.gz" | grep -vc '/$')" >> "$manifest"
else
  echo "files none" >> "$manifest"
fi

pg_restore --list "$set_dir/database.dump" > /dev/null   # the archive is readable
(cd "$set_dir" && sha256sum database.dump manifest.txt $( [[ -f files.tar.gz ]] && echo files.tar.gz ) > SHA256SUMS)
echo "Backup set written: $set_dir ($(du -sh "$set_dir" | cut -f1))"

if [[ -n "${RAJEX_BACKUP_KEEP_DAYS:-}" ]]; then
  [[ "$RAJEX_BACKUP_KEEP_DAYS" =~ ^[0-9]+$ && "$RAJEX_BACKUP_KEEP_DAYS" -ge 1 ]] || { echo "RAJEX_BACKUP_KEEP_DAYS must be a whole number >= 1" >&2; exit 2; }
  find "$out" -mindepth 1 -maxdepth 1 -type d -regextype posix-extended -regex ".*/${db}_[0-9]{8}T[0-9]{6}Z" \
    -mtime "+$RAJEX_BACKUP_KEEP_DAYS" ! -path "$set_dir" -print -exec rm -rf {} + | sed 's/^/Removed old backup set: /'
fi
