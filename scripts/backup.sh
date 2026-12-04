#!/usr/bin/env bash
# Creates a compressed, consistent PostgreSQL backup (custom format) plus a SHA-256 checksum.
# Usage: PGHOST=… PGUSER=… PGPASSWORD=… ./backup.sh <database> [output-dir]
# Credentials come from the standard PG* environment variables or ~/.pgpass — never from arguments.
set -euo pipefail
db="${1:?usage: backup.sh <database> [output-dir]}"
out="${2:-./backups}"
mkdir -p "$out"
file="$out/${db}_$(date -u +%Y%m%dT%H%M%SZ).dump"
pg_dump --format=custom --compress=9 --no-owner --no-privileges --dbname="$db" --file="$file"
sha256sum "$file" > "$file.sha256"
pg_restore --list "$file" > /dev/null   # verifies the archive is readable
echo "Backup written: $file ($(du -h "$file" | cut -f1))"
