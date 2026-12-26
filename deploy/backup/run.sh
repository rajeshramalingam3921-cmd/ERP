#!/usr/bin/env bash
# Backup sidecar entrypoint.
#   schedule    (default) a backup set every day at RAJEX_BACKUP_AT (UTC, HH:MM, default 20:30 = 02:00 IST) and, once a week
#               on RAJEX_DRILL_WEEKDAY (1-7, Monday = 1, default 7), a restore drill after it. A backup or drill that was
#               missed (first start, server switched off) is made at once. A failed backup is tried again after
#               RAJEX_BACKUP_RETRY_SECONDS (default 1800), a failed drill after a day. When a Google Drive is connected
#               (offsite.sh setup), every backup gets an encrypted copy there, tried again in the same way.
#   backup-now  one backup set now (the deploy scripts run this)
#   drill-now   one restore drill now
#   health      exit 0 when the last backup is younger than 26 h (or the container started less than 26 h ago)
# Sets are in <folder>/sets, those of the drills in <folder>/drills; the folder is /backups in the container. The start
# times (Unix seconds) of the last good backup and the last passed drill are in .last-backup and .last-drill in
# RAJEX_BACKUP_STATUS_DIR (default: the same folder); the API shows them on the system health page.
set -euo pipefail
: "${PGDATABASE:?}"
cmd="${1:-schedule}"
here="$(cd "$(dirname "$0")" && pwd)"
dir="${RAJEX_BACKUP_DIR:-/backups}"
status="${RAJEX_BACKUP_STATUS_DIR:-$dir}"
started_file="${TMPDIR:-/tmp}/.started"

stamp() { echo "$2" > "$status/$1.new" && mv -f "$status/$1.new" "$status/$1"; }   # never half-written for the API
last() { local t=""; t="$(cat "$status/$1" 2>/dev/null)" || true; if [[ "$t" =~ ^[0-9]+$ ]]; then echo "$t"; else echo 0; fi; }
# One backup or drill at a time, also between containers that share the folder (a deploy next to the nightly run).
locked() ( flock -w 3600 9 || { echo "Another backup has been running for an hour; giving up." >&2; exit 1; }; "$@" ) 9> "$dir/.lock"
make_backup() {
  local began; began="$(date -u +%s)"
  RAJEX_BACKUP_KEEP_DAYS="${RAJEX_BACKUP_KEEP_DAYS:-30}" "$here/backup.sh" "$PGDATABASE" "$dir/sets" && stamp .last-backup "$began"
}
make_drill() {
  local began; began="$(date -u +%s)"
  RAJEX_BACKUP_KEEP_DAYS=7 "$here/backup-drill.sh" "$PGDATABASE" "$dir/drills" 2>&1 | tee "$dir/drills/last-drill.log"
  grep -q '^DRILL PASSED' "$dir/drills/last-drill.log" && stamp .last-drill "$began"
}

case "$cmd" in
  backup-now|drill-now|schedule)
    mkdir -p "$dir/sets" "$dir/drills" "$status" "${TMPDIR:-/tmp}" \
      || { echo "User $(id -u) cannot write to the backup folder; give the folder to that user on the host." >&2; exit 1; } ;;
esac
case "$cmd" in
  backup-now) locked make_backup ;;
  drill-now) locked make_drill ;;
  health)
    now=$(date -u +%s); started=$(cat "$started_file" 2>/dev/null || echo "$now")
    (( now - $(last .last-backup) < 93600 || now - started < 93600 )) ;;
  schedule)
    date -u +%s > "$started_file"
    at="${RAJEX_BACKUP_AT:-20:30}"; weekday="${RAJEX_DRILL_WEEKDAY:-7}"; retry="${RAJEX_BACKUP_RETRY_SECONDS:-1800}"
    [[ "$at" =~ ^([01][0-9]|2[0-3]):[0-5][0-9]$ ]] || { echo "RAJEX_BACKUP_AT must be HH:MM (UTC)" >&2; exit 2; }
    [[ "$weekday" =~ ^[1-7]$ ]] || { echo "RAJEX_DRILL_WEEKDAY must be 1 (Monday) to 7 (Sunday)" >&2; exit 2; }
    [[ "$retry" =~ ^[0-9]+$ ]] || { echo "RAJEX_BACKUP_RETRY_SECONDS must be a whole number" >&2; exit 2; }
    trap 'exit 0' TERM INT   # stop at once when the container is stopped (a shell as process 1 ignores the signal otherwise)
    echo "Backups daily at $at UTC; restore drill on weekday $weekday."
    next_backup=0; next_drill=0; next_copy=0
    while true; do
      now=$(date -u +%s)
      # The latest moments at which a backup and a drill were due.
      backup_due=$(date -u -d "$at" +%s); (( backup_due <= now )) || backup_due=$(( backup_due - 86400 ))
      drill_due=$(( backup_due - ($(date -u -d "@$backup_due" +%u) - weekday + 7) % 7 * 86400 ))
      if (( $(last .last-backup) < backup_due && now >= next_backup )); then
        locked make_backup || { echo "BACKUP FAILED at $(date -u); next try in $retry seconds" >&2; next_backup=$(( now + retry )); }
      fi
      if [[ -s "$dir/offsite/address" ]] && (( $(last .last-offsite) < $(last .last-backup) && now >= next_copy )); then
        "$here/offsite.sh" send || { echo "COPY FAILED at $(date -u); next try in $retry seconds" >&2; next_copy=$(( now + retry )); }
      fi
      if (( $(last .last-backup) >= backup_due && $(last .last-drill) < drill_due && now >= next_drill )); then
        locked make_drill || { echo "DRILL FAILED at $(date -u); next try in a day" >&2; next_drill=$(( now + 86400 )); }
      fi
      sleep 20 & wait $!
    done ;;
  *) exec "$@" ;;
esac
