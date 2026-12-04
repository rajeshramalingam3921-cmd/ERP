#!/usr/bin/env bash
# Restores a backup into a NEW database. Refuses to touch an existing database, so a restore can
# never overwrite live data by accident. Verify the restored copy, then switch the application over.
# Usage: PGHOST=… PGUSER=… PGPASSWORD=… ./restore.sh <backup.dump> <new-database-name>
set -euo pipefail
file="${1:?usage: restore.sh <backup.dump> <new-database-name>}"
target="${2:?usage: restore.sh <backup.dump> <new-database-name>}"
[[ "$target" =~ ^[a-z_][a-z0-9_]{0,62}$ ]] || { echo "Invalid database name: $target" >&2; exit 2; }
if [[ -f "$file.sha256" ]]; then sha256sum --check --status "$file.sha256" || { echo "Checksum mismatch: $file" >&2; exit 3; }; fi
exists=$(psql -d postgres -Atc "SELECT 1 FROM pg_database WHERE datname = '$target'")
[[ -z "$exists" ]] || { echo "Database '$target' already exists; refusing to overwrite." >&2; exit 4; }
psql -d postgres -qc "CREATE DATABASE \"$target\""
pg_restore --exit-on-error --no-owner --no-privileges --dbname="$target" "$file"
echo "Restored into '$target'. Run verify-restore.sh before using it."
