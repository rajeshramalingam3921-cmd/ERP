#!/usr/bin/env bash
# End-to-end test of scripts/deploy.sh on this machine's Docker, in a throwaway environment "deploytest" (own Compose
# project, ports 28080/28443, network 172.28.10.0/24, temporary backup folder). Everything it creates — containers,
# volumes, the env file, state files and the extra image tags — is removed at the end.
#
# Usage: scripts/tests/deploy-test.sh <built-tag>     (images from scripts/build-images.sh <built-tag>)
set -uo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
base="${1:?usage: deploy-test.sh <built-tag>}"
name=deploytest
envfile="$root/deploy/env/$name.env"
[[ -e "$envfile" ]] && { echo "$envfile exists; refusing to overwrite it" >&2; exit 2; }
work="$(mktemp -d "${TMPDIR:-/tmp}/rajex-deploytest.XXXXXX")"
run="$(date -u +%H%M%S)"
A="dt-a-$run"; B="dt-b-$run"; BAD="dt-bad-$run"
passed=0; failed=0
pass() { echo "PASS  $1"; passed=$((passed + 1)); }
fail() { echo "FAIL  $1"; failed=$((failed + 1)); }
compose() { RAJEX_TAG="${1}" docker compose -p "rajex-$name" -f "$root/deploy/compose.yml" --env-file "$envfile" "${@:2}"; }
cleanup() {
  compose "$A" down -v --remove-orphans > /dev/null 2>&1
  docker run --rm -v "$work:/w" --entrypoint rm "rajex-backup:$base" -rf /w/backups > /dev/null 2>&1   # files owned by the container user
  rm -rf "$work" "$envfile" "$root/deploy/state/$name.tag" "$root/deploy/state/$name.history"
  for t in "$A" "$B" "$BAD"; do docker rmi -f "rajex-api:$t" "rajex-web:$t" "rajex-backup:$t" > /dev/null 2>&1; done
}
trap cleanup EXIT
for i in api web backup; do docker image inspect "rajex-$i:$base" > /dev/null || { echo "rajex-$i:$base not built" >&2; exit 2; }; done
for t in "$A" "$B"; do for i in api web backup; do docker tag "rajex-$i:$base" "rajex-$i:$t"; done; done
# A release whose API never becomes ready (listens on the wrong port); migrations still run fine.
printf 'FROM rajex-api:%s\nENV ASPNETCORE_URLS=http://+:9999\n' "$base" | docker build -q -t "rajex-api:$BAD" - > /dev/null
docker tag "rajex-web:$base" "rajex-web:$BAD"; docker tag "rajex-backup:$base" "rajex-backup:$BAD"

admin_pass="Deploy-Test-Pass-2026"
write_env() {
  cat > "$envfile" <<EOF
RAJEX_DOMAIN=rajex-deploytest.localhost
RAJEX_TLS=internal
HTTP_PORT=28080
HTTPS_PORT=28443
POSTGRES_PASSWORD=$1
JWT_SIGNING_KEY=$(openssl rand -base64 48)
BOOTSTRAP_ADMIN_EMAIL=deploy-admin@local.test
BOOTSTRAP_ADMIN_PASSWORD=$admin_pass
RAJEX_BACKUP_DIR=$work/backups
RAJEX_SUBNET=172.28.10.0/24
EOF
  chmod 600 "$envfile"
}
api() { curl -sk --max-time 15 --resolve rajex-deploytest.localhost:28443:127.0.0.1 "$@"; }
B_URL="https://rajex-deploytest.localhost:28443"
companies() { compose "$A" exec -T db psql -U rajex -d rajex -Atc "SELECT count(*) FROM companies"; }

# 1. Preflight refusals change nothing.
write_env "change-me"
"$root/scripts/deploy.sh" "$name" "$A" > "$work/out" 2>&1 && fail "refuses change-me values" || { grep -q "change-me" "$work/out" && pass "refuses change-me values" || fail "refuses change-me values (wrong reason)"; }
write_env "$(openssl rand -hex 16)"
"$root/scripts/deploy.sh" "$name" "no-such-tag" > "$work/out" 2>&1 && fail "refuses a missing image" || { grep -q "not found" "$work/out" && pass "refuses a missing image" || fail "refuses a missing image (wrong reason)"; }
[[ -z "$(docker ps -aq --filter "label=com.docker.compose.project=rajex-$name")" ]] && pass "preflight failures started nothing" || fail "preflight failures started containers"

# 2. First deployment: no backup (empty database), migrations, all healthy.
if "$root/scripts/deploy.sh" "$name" "$A" > "$work/out" 2>&1 && grep -q "DEPLOYED $A" "$work/out"; then pass "first deployment"; else fail "first deployment"; tail -n 30 "$work/out"; fi
grep -q "Empty database: first deployment" "$work/out" && pass "first deployment skips the backup" || fail "first deployment backup handling"
token="$(api -H 'content-type: application/json' -d "{\"email\":\"deploy-admin@local.test\",\"password\":\"$admin_pass\"}" "$B_URL/api/v1/auth/login" | sed -n 's/.*"accessToken":"\([^"]*\)".*/\1/p')"
[[ -n "$token" ]] && pass "sign-in through the TLS proxy" || fail "sign-in through the TLS proxy"
code="DT$run"
api -o /dev/null -w '%{http_code}' -H "authorization: Bearer $token" -H 'content-type: application/json' \
  -d "{\"code\":\"$code\",\"name\":\"Deploy Test $code\",\"stateCode\":\"33\",\"financialYearStartMonth\":4,\"requireJournalApproval\":false}" "$B_URL/api/v1/companies" > "$work/code"
[[ "$(cat "$work/code")" =~ ^20[01]$ ]] && pass "data created through the API" || fail "data created through the API (HTTP $(cat "$work/code"))"
before="$(companies)"

# 3. Upgrade: pre-deployment backup set, new version serving.
if "$root/scripts/deploy.sh" "$name" "$B" > "$work/out" 2>&1 && grep -q "DEPLOYED $B" "$work/out"; then pass "upgrade deployment"; else fail "upgrade deployment"; tail -n 30 "$work/out"; fi
set_dir="$(sed -n 's/.*Pre-deployment backup: //p' "$work/out")"
[[ -n "$set_dir" && -f "$set_dir/manifest.txt" ]] && pass "upgrade took a backup set first" || fail "upgrade took a backup set first"
[[ "$(cat "$root/deploy/state/$name.tag")" == "$B" ]] && pass "state records the deployed version" || fail "state records the deployed version"
[[ "$(docker inspect --format '{{.Config.Image}}' "rajex-$name-api-1")" == "rajex-api:$B" ]] && pass "api runs the new image" || fail "api runs the new image"

# 4. A broken release is rolled back automatically and no data is lost.
RAJEX_WAIT_SECONDS=60 "$root/scripts/deploy.sh" "$name" "$BAD" > "$work/out" 2>&1
status=$?
[[ $status -ne 0 ]] && pass "broken release reported as failed" || fail "broken release reported as failed"
grep -q "ROLLED BACK to $B" "$work/out" && pass "rolled back to the previous version" || { fail "rolled back to the previous version"; tail -n 30 "$work/out"; }
[[ "$(docker inspect --format '{{.Config.Image}}' "rajex-$name-api-1")" == "rajex-api:$B" ]] && pass "api runs the previous image again" || fail "api runs the previous image again"
[[ "$(cat "$root/deploy/state/$name.tag")" == "$B" ]] && pass "state still names the previous version" || fail "state still names the previous version"
api "$B_URL/health/ready" | grep -Eq '"status":"(Healthy|Degraded)"' && pass "service ready after rollback" || fail "service ready after rollback"
[[ "$(companies)" == "$before" ]] && pass "data intact after rollback ($before companies)" || fail "data intact after rollback"
grep -q " $BAD failed " "$root/deploy/state/$name.history" && pass "history records the failed attempt" || fail "history records the failed attempt"

# 5. Backups inside the stack: restore drill, and the sidecar's health check.
compose "$B" exec -T backup /opt/rajex/run.sh drill-now > "$work/out" 2>&1
grep -q "DRILL PASSED" "$work/out" && pass "restore drill inside the stack" || { fail "restore drill inside the stack"; tail -n 20 "$work/out"; }
compose "$B" exec -T backup /opt/rajex/run.sh health && pass "backup sidecar healthy" || fail "backup sidecar healthy"
company="$(compose "$B" exec -T db psql -U rajex -d rajex -Atc "SELECT id FROM companies LIMIT 1")"
api -H "authorization: Bearer $token" "$B_URL/api/v1/companies/$company/system/health" > "$work/out"
grep -qE '"backup":\{"status":"Healthy","lastBackupAt":"20[^"]*","lastRestoreDrillAt":"20' "$work/out" && pass "system health shows the backup and the drill" \
  || { fail "system health shows the backup and the drill"; grep -o '"backup":.*' "$work/out"; }

# 6. Hardening as deployed.
for s in api web proxy backup; do
  ro="$(docker inspect --format '{{.HostConfig.ReadonlyRootfs}} {{.HostConfig.CapDrop}}' "rajex-$name-$s-1")"
  [[ "$ro" == "true [ALL]" ]] && pass "$s: read-only root, all capabilities dropped" || fail "$s hardening ($ro)"
done
for s in api web backup; do
  u="$(docker exec "rajex-$name-$s-1" id -u)"
  [[ "$u" != 0 ]] && pass "$s runs as a non-root user ($u)" || fail "$s runs as root"
done
ports="$(docker ps --filter "label=com.docker.compose.project=rajex-$name" --format '{{.Names}} {{.Ports}}' | grep -- '->' | cut -d' ' -f1 | sort -u | tr '\n' ' ')"
[[ "$ports" == "rajex-$name-proxy-1 " ]] && pass "only the proxy publishes ports" || fail "published ports: $ports"
api -o /dev/null -w '%{http_code}' "$B_URL/metrics" | grep -q 404 && pass "metrics not reachable from outside" || fail "metrics reachable from outside"

echo "$passed passed, $failed failed"
[[ $failed -eq 0 ]]
