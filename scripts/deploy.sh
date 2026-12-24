#!/usr/bin/env bash
# Deploys image version <tag> to an environment (staging, production, or another name with deploy/env/<name>.env):
#   1. preflight: environment file complete (no "change-me" values), images present, Compose file valid
#   2. backup set of the current database and attachments (skipped only when the database has no tables yet)
#   3. migrations applied by a one-shot container of the NEW version
#   4. new containers started; waits until every service reports healthy
#   5. smoke test through the TLS proxy: /health/ready Healthy or Degraded, sign-in page served
#   On a failure in 4–5 the previous version is started again and checked. Migrations are not reverted (they only add);
#   the pre-deployment backup set is named for a restore if one is needed (docs/RUNBOOK.md §3.6–3.7).
# Never run against production without the change being approved.
# Usage: scripts/deploy.sh <environment> <tag>
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
envname="${1:?usage: deploy.sh <environment> <tag>}"
tag="${2:?usage: deploy.sh <environment> <tag>}"
[[ "$envname" =~ ^[a-z][a-z0-9-]{0,30}$ ]] || { echo "Invalid environment name: $envname" >&2; exit 2; }
[[ "$tag" =~ ^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$ ]] || { echo "Invalid tag: $tag" >&2; exit 2; }
envfile="$root/deploy/env/$envname.env"
state="$root/deploy/state"; mkdir -p "$state"
project="rajex-$envname"
log() { echo "[$(date -u +%H:%M:%S)] $*"; }
die() { echo "DEPLOY FAILED: $*" >&2; exit 1; }

# ---- 1. preflight
[[ -f "$envfile" ]] || die "missing $envfile (copy deploy/env/$envname.env.example)"
if [[ "$(stat -c %a "$envfile")" != 600 && "$(stat -c %a "$envfile")" != 400 ]]; then echo "Warning: $envfile should be chmod 600." >&2; fi
grep -qi 'change-me' "$envfile" && die "$envfile still contains change-me values"
set -a; . "$envfile"; set +a
for v in RAJEX_DOMAIN RAJEX_TLS POSTGRES_PASSWORD JWT_SIGNING_KEY RAJEX_BACKUP_DIR; do [[ -n "${!v:-}" ]] || die "$v is not set in $envfile"; done
(( ${#JWT_SIGNING_KEY} >= 32 )) || die "JWT_SIGNING_KEY must be at least 32 characters"
(( ${#POSTGRES_PASSWORD} >= 16 )) || die "POSTGRES_PASSWORD must be at least 16 characters"
[[ "$envname" == production && "$RAJEX_TLS" == internal ]] && die "production must not use RAJEX_TLS=internal"
reg="${RAJEX_REGISTRY:-}"
for i in api web backup; do
  docker image inspect "${reg}rajex-$i:$tag" > /dev/null 2>&1 || { [[ -n "$reg" ]] && docker pull -q "${reg}rajex-$i:$tag" > /dev/null; } \
    || die "image ${reg}rajex-$i:$tag not found (scripts/build-images.sh $tag)"
done
mkdir -p "$RAJEX_BACKUP_DIR"
compose() { RAJEX_TAG="$1" docker compose -p "$project" -f "$root/deploy/compose.yml" --env-file "$envfile" "${@:2}"; }
compose "$tag" config -q || die "compose configuration invalid"
prev="$(cat "$state/$envname.tag" 2>/dev/null || true)"
log "Deploying $tag to $envname (project $project); previous version: ${prev:-none}"

# ---- 2. pre-deployment backup
compose "$tag" up -d --wait db
tables="$(compose "$tag" exec -T db psql -U rajex -d rajex -Atc "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public'")"
backup_set=""
if [[ "$tables" -gt 0 ]]; then
  # The backup container writes as uid 999 (postgres); make sure the host folder and the status volume accept it.
  compose "$tag" run --rm --no-deps --user root --cap-add CHOWN --cap-add DAC_OVERRIDE --entrypoint chown backup -R 999:999 /backups /backup-status
  out="$(compose "${prev:-$tag}" run --rm --no-deps backup backup-now)" || die "pre-deployment backup failed; nothing was changed"
  echo "$out"
  backup_set="$(sed -n 's/^Backup set written: \(.*\) (.*$/\1/p' <<< "$out" | sed "s#^/backups#$RAJEX_BACKUP_DIR#")"
  log "Pre-deployment backup: $backup_set"
else
  log "Empty database: first deployment, no backup needed"
  compose "$tag" run --rm --no-deps --user root --cap-add CHOWN --cap-add DAC_OVERRIDE --entrypoint chown backup -R 999:999 /backups /backup-status
fi

# ---- 3. migrations
log "Applying migrations with $tag"
compose "$tag" run --rm migrate || die "migrations failed; the previous version is still running. Backup: ${backup_set:-none}"

# ---- 4–5. start and check
smoke() {
  local base="https://$RAJEX_DOMAIN:${HTTPS_PORT:-443}" opts=(-sS --max-time 10 --resolve "$RAJEX_DOMAIN:${HTTPS_PORT:-443}:127.0.0.1")
  [[ "$RAJEX_TLS" == internal ]] && opts+=(-k)
  local ready; ready="$(curl "${opts[@]}" "$base/health/ready")" || return 1
  grep -Eq '"status":"(Healthy|Degraded)"' <<< "$ready" || { echo "readiness: $ready" >&2; return 1; }
  [[ "$(curl "${opts[@]}" -o /dev/null -w '%{http_code}' "$base/login")" == 200 ]] || return 1
  log "Smoke test passed: $(grep -o '"status":"[A-Za-z]*"' <<< "$ready" | head -1)"
}
start() { compose "$1" up -d --wait --wait-timeout "${RAJEX_WAIT_SECONDS:-240}" --remove-orphans api web proxy backup; }
if start "$tag" && smoke; then
  echo "$tag" > "$state/$envname.tag"
  echo "$(date -u +%FT%TZ) $tag ok backup=${backup_set:-none}" >> "$state/$envname.history"
  log "DEPLOYED $tag to $envname"
  exit 0
fi

echo "$(date -u +%FT%TZ) $tag failed backup=${backup_set:-none}" >> "$state/$envname.history"
compose "$tag" ps -a >&2 || true
compose "$tag" logs --tail 40 api web proxy >&2 || true
if [[ -n "$prev" ]]; then
  log "Rolling back to $prev"
  if start "$prev" && smoke; then
    die "$tag did not become healthy; ROLLED BACK to $prev, which is serving. Migrations of $tag stay applied (additive). Pre-deployment backup: ${backup_set:-none}"
  fi
  die "$tag failed and the rollback to $prev is not healthy either. Follow docs/RUNBOOK.md §3.6 with backup ${backup_set:-none}"
fi
die "$tag did not become healthy and there is no previous version to roll back to"
