#!/usr/bin/env bash
# Restore drill: takes a backup set of <database>, restores it into a new scratch database (rajex_drill_<timestamp>) and
# a new scratch directory, verifies it against the backup's manifest, and reports. The source is only read.
# Afterwards the scratch database and directory THIS RUN created are removed, unless --keep is given. Run it on a
# schedule (e.g. weekly) and keep the reports: a backup is trusted only once a restore of it has been verified.
#
# Usage: PGHOST=… PGUSER=… PGPASSWORD=… [RAJEX_STORAGE_PATH=/data/attachments] ./backup-drill.sh <database> [backup-dir] [--keep]
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
db="${1:?usage: backup-drill.sh <database> [backup-dir] [--keep]}"
out="./backups"; keep=0
for a in "${@:2}"; do [[ "$a" == "--keep" ]] && keep=1 || out="$a"; done

scratch_db="rajex_drill_$(date -u +%Y%m%d%H%M%S)_$$_$RANDOM"   # two drills may start in the same second
scratch_dir="$(mktemp -d "${TMPDIR:-/tmp}/rajex-drill-files.XXXXXX")"
created_db=0
cleanup() {
  if [[ $keep -eq 0 ]]; then
    # Only ever the scratch database this run created (name prefix checked again for safety).
    if [[ $created_db -eq 1 && "$scratch_db" == rajex_drill_* ]]; then psql -X -d postgres -qc "DROP DATABASE IF EXISTS \"$scratch_db\""; fi
    rm -rf "$scratch_dir"
  else
    echo "Kept scratch database '$scratch_db' and directory '$scratch_dir'."
  fi
}
trap cleanup EXIT

started=$(date +%s)
echo "== Backup of '$db'"
backup_out="$(RAJEX_BACKUP_COPIES=2 "$here/backup.sh" "$db" "$out")"
echo "$backup_out"
set_dir="$(sed -n 's/^Backup set written: \(.*\) (.*$/\1/p' <<< "$backup_out")"
[[ -d "$set_dir" ]] || { echo "Backup did not produce a set" >&2; exit 1; }

echo "== Restore into '$scratch_db'"
rmdir "$scratch_dir"   # restore.sh creates it; it must not already hold files
created_db=1
"$here/restore.sh" "$set_dir" "$scratch_db" "$scratch_dir" || { rc=$?; [[ $rc != 4 ]] || created_db=0; exit "$rc"; }   # 4: refused, nothing created
mkdir -p "$scratch_dir"

echo "== Verify"
storage_args=()
[[ -f "$set_dir/files.tar.gz" ]] && storage_args=(--storage "$scratch_dir")
if "$here/verify-restore.sh" "$scratch_db" --manifest "$set_dir/manifest.txt" "${storage_args[@]}"; then
  echo "DRILL PASSED: $set_dir restored and verified in $(( $(date +%s) - started ))s"
else
  echo "DRILL FAILED: $set_dir — see the checks above" >&2
  exit 1
fi
