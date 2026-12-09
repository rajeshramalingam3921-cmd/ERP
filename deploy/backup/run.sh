#!/usr/bin/env bash
# Backup sidecar entrypoint.
#   schedule    (default) nightly backup at RAJEX_BACKUP_AT (UTC, HH:MM, default 20:30 = 02:00 IST) and a restore drill on
#               RAJEX_DRILL_WEEKDAY (1-7, Monday = 1, default 7). Status files: /backups/.last-backup, /backups/.last-drill.
#   backup-now  one backup set now (the deploy script runs this before migrating)
#   drill-now   one restore drill now
#   health      exit 0 when the last backup is younger than 26 h (or the container started less than 26 h ago)
set -euo pipefail
: "${PGDATABASE:?}"
cmd="${1:-schedule}"
dir=/backups
backup() {
  RAJEX_BACKUP_KEEP_DAYS="${RAJEX_BACKUP_KEEP_DAYS:-30}" /opt/rajex/backup.sh "$PGDATABASE" "$dir/sets" && date -u +%s > "$dir/.last-backup"
}
drill() {
  RAJEX_BACKUP_KEEP_DAYS=7 /opt/rajex/backup-drill.sh "$PGDATABASE" "$dir/drills" 2>&1 | tee "$dir/drills/last-drill.log"
  grep -q '^DRILL PASSED' "$dir/drills/last-drill.log" && date -u +%s > "$dir/.last-drill"
}
mkdir -p "$dir/sets" "$dir/drills"
case "$cmd" in
  backup-now) backup ;;
  drill-now) drill ;;
  health)
    now=$(date -u +%s); started=$(cat /tmp/.started 2>/dev/null || echo "$now")
    last=$(cat "$dir/.last-backup" 2>/dev/null || echo 0)
    (( now - last < 93600 || now - started < 93600 )) ;;
  schedule)
    date -u +%s > /tmp/.started
    at="${RAJEX_BACKUP_AT:-20:30}"; weekday="${RAJEX_DRILL_WEEKDAY:-7}"
    [[ "$at" =~ ^([01][0-9]|2[0-3]):[0-5][0-9]$ ]] || { echo "RAJEX_BACKUP_AT must be HH:MM (UTC)" >&2; exit 2; }
    echo "Backups daily at $at UTC; restore drill on weekday $weekday."
    done_day=""
    while true; do
      if [[ "$(date -u +%H:%M)" == "$at" && "$done_day" != "$(date -u +%F)" ]]; then
        done_day="$(date -u +%F)"
        backup || echo "BACKUP FAILED at $(date -u)" >&2
        if [[ "$(date -u +%u)" == "$weekday" ]]; then drill || echo "DRILL FAILED at $(date -u)" >&2; fi
      fi
      sleep 20
    done ;;
  *) exec "$@" ;;
esac
