#!/usr/bin/env bash
# Test of the VPS deployment: runs the script that .github/workflows/deploy-vps.yml sends to the server, here on this
# machine's Docker, for a throwaway checkout with the root docker-compose.yml (own Compose project, port 28081, own
# folders). Covers the nightly backup service: first deployment, backup and restore test, the nightly run by itself, a
# broken version, a deployment without changes, and restoring the database the way docs/RUNBOOK.md describes it.
# Everything it creates is removed at the end.
#
# Usage: scripts/tests/vps-deploy-test.sh <built-tag>     (images from scripts/build-images.sh <built-tag>)
set -uo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
base="${1:?usage: vps-deploy-test.sh <built-tag>}"
export COMPOSE_PROJECT_NAME=rajex-vpstest
port=28081
for i in api web; do docker image inspect "rajex-$i:$base" > /dev/null || { echo "rajex-$i:$base not built" >&2; exit 2; }; done
[[ -z "$(docker ps -aq --filter "label=com.docker.compose.project=$COMPOSE_PROJECT_NAME")" ]] || { echo "Another run is active" >&2; exit 2; }
work="$(mktemp -d "${TMPDIR:-/tmp}/rajex-vpstest.XXXXXX")"
origin="$work/origin"; app="$work/pro-erp"
passed=0; failed=0
pass() { echo "PASS  $1"; passed=$((passed + 1)); }
fail() { echo "FAIL  $1"; failed=$((failed + 1)); [[ -z "${2:-}" ]] || sed 's/^/      /' <<< "$2"; }
check() { if [[ "$2" == "$3" ]]; then pass "$1"; else fail "$1 (got '$2', expected '$3')"; fi; }
stack() { (cd "$app" && docker compose --profile backup "$@" < /dev/null); }
inside() { stack exec -T backup "$@"; }
sql() { stack exec -T db psql -U rajex -d "${2:-rajex}" -Atc "$1"; }
sets() { inside sh -c 'ls /backups/sets | wc -l'; }
cleanup() {
  stack down -v --remove-orphans > /dev/null 2>&1
  docker run --rm -v "$work:/w" --entrypoint rm postgres:16 -rf /w/pro-erp-backups > /dev/null 2>&1   # files of the container's user
  docker rmi -f "$COMPOSE_PROJECT_NAME-api" "$COMPOSE_PROJECT_NAME-web" "$COMPOSE_PROJECT_NAME-backup" > /dev/null 2>&1
  rm -rf "$work"
}
trap cleanup EXIT

# ---- the "server": a checkout of the current files, an .env file and the running site, as before the first backup service
commit() { git -C "$origin" add -A && git -C "$origin" -c user.name=test -c user.email=test@local.test commit -qm "$1" && git -C "$origin" rev-parse HEAD; }
mkdir -p "$origin" "$work/bin"
(cd "$root" && git ls-files -z --cached --others --exclude-standard | tar --null --ignore-failed-read -T - -cf - 2> /dev/null) | tar -C "$origin" -xf -
git -C "$origin" init -q -b main && commit "as on the server" > /dev/null
git clone -q "$origin" "$app" && git -C "$app" checkout -q --detach
admin_pass="Vps-Test-Pass-2026"
cat > "$app/.env" <<EOF
POSTGRES_PASSWORD=$(openssl rand -hex 16)
JWT_SIGNING_KEY=$(openssl rand -base64 48)
BOOTSTRAP_ADMIN_EMAIL=vps-admin@local.test
BOOTSTRAP_ADMIN_PASSWORD=$admin_pass
WEB_PORT=$port
BACKUP_AT_UTC=$(date -u -d "+12 hours" +%H:%M)
EOF
for i in api web; do docker tag "rajex-$i:$base" "$COMPOSE_PROJECT_NAME-$i"; done
stack up -d --no-build --wait db api web > "$work/out" 2>&1 && pass "the site runs without a backup service" || fail "the site starts" "$(tail -n 20 "$work/out")"

# ---- the deploy script of the workflow. Its web and API images are built already, and it must not depend on the live site.
awk '/<<.REMOTE_EOF./ { on = 1; next } /^ *REMOTE_EOF$/ { on = 0 } on' "$root/.github/workflows/deploy-vps.yml" > "$work/remote.sh"
grep -q 'Deploy script completed' "$work/remote.sh" || { echo "No deploy script found in the workflow" >&2; exit 2; }
docker_cli="$(command -v docker)"
cat > "$work/bin/docker" <<EOF
#!/usr/bin/env bash
case "\$*" in "compose build web"|"compose build api") exec "$docker_cli" tag "rajex-\$3:$base" "$COMPOSE_PROJECT_NAME-\$3" ;; esac
exec "$docker_cli" "\$@"
EOF
printf '#!/bin/sh\nexit 0\n' > "$work/bin/curl"
chmod +x "$work/bin/docker" "$work/bin/curl"
deploy() { PATH="$work/bin:$PATH" APP_DIR="$app" DEPLOY_TARGET=auto DEPLOY_SHA="$1" bash -s < "$work/remote.sh" > "$work/out" 2>&1; }
said() { if grep -qF -- "$2" "$work/out"; then pass "$1"; else fail "$1 (no '$2')" "$(tail -n 25 "$work/out")"; fi; }

# ---- 1. first deployment of the service: a backup, a restore test, and only then the service
echo "# a change" >> "$origin/scripts/restore.sh"; first="$(commit "first")"
deploy "$first" && pass "first deployment" || fail "first deployment" "$(tail -n 40 "$work/out")"
said "web is left alone" "Skipping web rebuild"
said "API is left alone" "Skipping api rebuild"
said "the first backup was made" "Backup set written: /backups/sets/rajex_"
said "the backup was restored and verified" "DRILL PASSED"
if grep -qE 'journals=|companies=|row counts' "$work/out"; then fail "no figures in the public log"; else pass "no figures in the public log"; fi
check "the scratch copy is gone" "$(sql "SELECT count(*) FROM pg_database WHERE datname LIKE 'rajex\_drill\_%'")" "0"
check "the deployment is recorded" "$(cat "$app-deploy-state/backup.sha")" "$first"
check "the folder belongs to the service only" "$(stat -c '%a %u' "$app-backups/nightly")" "700 999"
inside /opt/rajex/run.sh health && pass "the service is healthy" || fail "the service is healthy"
service="$(stack ps -q backup)"
check "it leaves no unnamed volumes behind" "$(docker inspect --format '{{range .Mounts}}{{.Type}} {{.Name}}{{"\n"}}{{end}}' "$service" | grep -cE '^volume [0-9a-f]{64}$')" "0"

# ---- 2. what the application shows, and what it can reach
api() { curl -s --max-time 15 -H 'content-type: application/json' "$@"; }
url="http://localhost:$port/api/v1"
token="$(api -d "{\"email\":\"vps-admin@local.test\",\"password\":\"$admin_pass\"}" "$url/auth/login" | sed -n 's/.*"accessToken":"\([^"]*\)".*/\1/p')"
api -H "authorization: Bearer $token" -d '{"code":"VPS1","name":"VPS Test","stateCode":"33","financialYearStartMonth":4,"requireJournalApproval":false}' "$url/companies" > /dev/null
company="$(sql "SELECT id FROM companies WHERE code = 'VPS1'")"
health="$(api -H "authorization: Bearer $token" "$url/companies/$company/system/health")"
grep -qE '"backup":\{"status":"Healthy","lastBackupAt":"20[^"]*","lastRestoreDrillAt":"20' <<< "$health" && pass "system health shows the backup and the restore test" \
  || fail "system health shows the backup and the restore test" "$(grep -o '"backup":.*' <<< "$health")"
stack exec -T api sh -c 'ls /backups' > /dev/null 2>&1 && fail "the API cannot see the backup sets" || pass "the API cannot see the backup sets"
stack exec -T api sh -c 'echo 1 > /backup-status/.last-backup' > /dev/null 2>&1 && fail "the API cannot change the status" || pass "the API cannot change the status"
# Setting up two-factor sign-in makes the API store its key ring; an attachment is a file of the API's user.
api -H "authorization: Bearer $token" -d "{\"password\":\"$admin_pass\"}" "$url/auth/2fa/setup" | grep -q secret && pass "two-factor set-up" || fail "two-factor set-up"
stack exec -T api sh -c 'mkdir -p /data/attachments/vps && echo "an attachment" > /data/attachments/vps/file'

# ---- 3. a broken version neither replaces the running service nor touches the site; the next run repeats only this part
before="$(sets)"
sed -i 's/^pg_dump /false \&\& pg_dump /' "$origin/scripts/backup.sh"; broken="$(commit "broken backup script")"
deploy "$broken" && fail "a broken version fails the deployment" || pass "a broken version fails the deployment"
check "the running service stays" "$(stack ps -q backup)" "$service"
check "a failed backup leaves nothing behind" "$(sets)" "$before"
check "the failure is remembered" "$(cat "$app-deploy-state/backup.sha")" "$first"
git -C "$origin" checkout -q "$first" -- scripts/backup.sh
sed -i '2i exit 1' "$origin/scripts/verify-restore.sh"; unverified="$(commit "backups that do not pass the restore test")"
deploy "$unverified" && fail "a failed restore test fails the deployment" || pass "a failed restore test fails the deployment"
said "and says so" "the restore test did not pass"
check "the service runs and has its backup" "$(stack ps --status running -q backup | wc -l) $(sets)" "1 $((before + 1))"
check "this failure is remembered too" "$(cat "$app-deploy-state/backup.sha")" "$first"
git -C "$origin" checkout -q "$first" -- scripts/verify-restore.sh; echo "# fixed" >> "$origin/scripts/backup.sh"; fixed="$(commit "fixed")"
deploy "$fixed" && pass "the next deployment" || fail "the next deployment" "$(tail -n 40 "$work/out")"
check "it repeated the backup part" "$(cat "$app-deploy-state/backup.sha")" "$fixed"
said "and only that" "Skipping web rebuild"
inside sh -c 'tar -tzf "$(ls -d /backups/sets/* | tail -n 1)/files.tar.gz"' > "$work/files"
grep -q 'dataprotection-keys/key-' "$work/files" && grep -q 'vps/file' "$work/files" && pass "the set has the key ring and the attachments" || fail "the set has the key ring and the attachments" "$(cat "$work/files")"

# ---- 4. nothing changed: the service is left alone; removed by hand: it comes back
service="$(stack ps -q backup)"
echo "A line." >> "$origin/README.md"; docs="$(commit "only documentation")"
deploy "$docs" && pass "a deployment without backup changes" || fail "a deployment without backup changes" "$(tail -n 40 "$work/out")"
said "leaves the service alone" "Skipping the backup service"
check "and running" "$(stack ps -q backup)" "$service"
stack rm -sf backup > /dev/null 2>&1
deploy "$docs" && pass "the same deployment after the service was removed" || fail "the same deployment after the service was removed" "$(tail -n 40 "$work/out")"
check "brings it back" "$(stack ps --status running -q backup | wc -l)" "1"
said "without rebuilding the site" "Skipping web rebuild"

# ---- 5. the nightly run, by itself, at the time set in .env (here the next full minute that is at least 15 seconds away)
nightly=$(( ($(date -u +%s) + 75) / 60 * 60 ))
sed -i "s/^BACKUP_AT_UTC=.*/BACKUP_AT_UTC=$(date -u -d "@$nightly" +%H:%M)/" "$app/.env"
stack up -d --no-build --no-deps backup > /dev/null 2>&1
before="$(sets)"
while (( $(date -u +%s) < nightly + 45 )) && [[ "$(sets)" == "$before" ]]; do sleep 3; done
sleep 2
late="$(inside sh -c 'ls /backups/sets | tail -n 1')"
[[ "$(sets)" == "$((before + 1))" && "$late" > "rajex_$(date -u -d "@$((nightly - 1))" +%Y%m%dT%H%M%SZ)" ]] && pass "the nightly backup runs by itself ($late)" \
  || fail "the nightly backup runs by itself (nightly time $(date -u -d "@$nightly" +%T), newest set $late)" "$(stack logs --no-color --tail 20 backup)"

# ---- 6. restoring the nightly set, as in docs/RUNBOOK.md §3.6
sql "UPDATE companies SET name = 'damaged after the backup'" > /dev/null
stack exec -T api sh -c 'rm /data/attachments/vps/file; echo "added after the backup" > /data/attachments/vps/newer'
inside /opt/rajex/restore.sh "/backups/sets/$late" rajex_restored /backups/restored > "$work/out" 2>&1 \
  && inside /opt/rajex/verify-restore.sh rajex_restored --manifest "/backups/sets/$late/manifest.txt" --storage /backups/restored > "$work/out" 2>&1 \
  && ! grep -q '^FAIL' "$work/out" && pass "the nightly set restores into a new database" || fail "the nightly set restores into a new database" "$(cat "$work/out")"
stack stop api > /dev/null 2>&1
sql 'ALTER DATABASE rajex RENAME TO rajex_damaged' postgres > /dev/null && sql 'ALTER DATABASE rajex_restored RENAME TO rajex' postgres > /dev/null
docker run --rm -v "${COMPOSE_PROJECT_NAME}_files:/files" -v "$app-backups/nightly/sets/$late:/set:ro" postgres:16-alpine tar -xzf /set/files.tar.gz -C /files
stack up -d --no-build --wait api > /dev/null 2>&1
check "the application works on the restored database" "$(api -H "authorization: Bearer $token" "$url/companies/$company" | grep -o '"name":"VPS Test"' | head -n 1)" '"name":"VPS Test"'
check "a lost attachment is back, a newer one is still there" "$(stack exec -T api sh -c 'cat /data/attachments/vps/file /data/attachments/vps/newer; stat -c %u /data/attachments/vps/file' 2>&1 | tr '\n' ' ')" \
  "an attachment added after the backup 1654 "

echo "$passed passed, $failed failed"
[[ $failed -eq 0 ]]
