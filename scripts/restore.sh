#!/usr/bin/env bash
# Restores a backup set into a NEW database (and, when the set has files, a NEW attachment directory). Refuses to touch
# an existing database or a non-empty directory, so a restore can never overwrite live data by accident. Run
# verify-restore.sh on the result before switching the application over.
#
# Usage: PGHOST=… PGUSER=… PGPASSWORD=… ./restore.sh <backup-set-dir> <new-database-name> [new-storage-dir]
#        (a bare .dump file from older backups is also accepted as the first argument)
set -euo pipefail
src="${1:?usage: restore.sh <backup-set-dir|file.dump> <new-database-name> [new-storage-dir]}"
target="${2:?usage: restore.sh <backup-set-dir|file.dump> <new-database-name> [new-storage-dir]}"
storage="${3:-}"
[[ "$target" =~ ^[a-z_][a-z0-9_]{0,62}$ ]] || { echo "Invalid database name: $target" >&2; exit 2; }

if [[ -d "$src" ]]; then
  dump="$src/database.dump"; files="$src/files.tar.gz"
  [[ -f "$src/SHA256SUMS" ]] || { echo "No SHA256SUMS in $src" >&2; exit 3; }
  (cd "$src" && sha256sum --check --quiet SHA256SUMS) || { echo "Checksum mismatch in $src" >&2; exit 3; }
else
  dump="$src"; files=""
  if [[ -f "$dump.sha256" ]]; then sha256sum --check --status "$dump.sha256" || { echo "Checksum mismatch: $dump" >&2; exit 3; }; fi
fi
[[ -f "$dump" ]] || { echo "Backup not found: $dump" >&2; exit 2; }
if [[ -n "$files" && -f "$files" && -z "$storage" ]]; then
  echo "This backup set contains attachment files; give a new storage directory as the third argument." >&2; exit 2
fi
if [[ -n "$storage" && -d "$storage" && -n "$(ls -A "$storage")" ]]; then
  echo "Storage directory '$storage' is not empty; refusing to overwrite." >&2; exit 4
fi

exists=$(psql -X -d postgres -Atc "SELECT 1 FROM pg_database WHERE datname = '$target'")
[[ -z "$exists" ]] || { echo "Database '$target' already exists; refusing to overwrite." >&2; exit 4; }
psql -X -d postgres -qc "CREATE DATABASE \"$target\""
pg_restore --exit-on-error --no-owner --no-privileges --dbname="$target" "$dump"

if [[ -n "$files" && -f "$files" ]]; then
  mkdir -p "$storage"
  tar -C "$storage" -xzf "$files" --no-same-owner
fi
echo "Restored into database '$target'${storage:+ and storage '$storage'}. Run verify-restore.sh before using it."
