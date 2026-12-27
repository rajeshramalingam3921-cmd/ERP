#!/usr/bin/env bash
# Test of the VPS deployment: runs the script that .github/workflows/deploy-vps.yml sends to the server, here on this
# machine's Docker, for a throwaway checkout with the root docker-compose.yml (own Compose project, port 28081, own
# folders). Covers the nightly backup service: first deployment, backup and restore test, the nightly run by itself, a
# broken version, a deployment without changes, and restoring the database the way docs/RUNBOOK.md describes it. Its copies
# outside the server go to a stand-in for Google; at the end the server is lost, and a new one starts from such a copy. Also,
# with a proxy in front as on the server (port 28082): whose address is recorded and counted, and the size limits of the logs.
# The first deployment also takes the rights from the containers of web and API, which run with them until then. Versions that
# do not fit the database, do not start or do not answer, and a connection that breaks, must leave the site as it was. The
# optional services are switched on in .env as docs/OPS_ACTIVATION_CHECKLIST.md says; a stand-in mail server gets the mails.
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
until_true() { local end=$((SECONDS + $1)); while (( SECONDS < end )); do "${@:2}" && return 0; sleep 0.5; done; return 1; }
stack() { (cd "$app" && docker compose --profile backup "$@" < /dev/null); }
inside() { stack exec -T backup "$@"; }
sql() { stack exec -T db psql -U rajex -d "${2:-rajex}" -Atc "$1"; }
sets() { inside sh -c 'ls /backups/sets | wc -l'; }
cleanup() {
  docker rm -f "$COMPOSE_PROJECT_NAME"-{front,mail,google} > /dev/null 2>&1
  stack down -v --remove-orphans > /dev/null 2>&1
  docker run --rm -v "$work:/w" --entrypoint rm postgres:16 -rf /w/pro-erp-backups > /dev/null 2>&1   # files of the container's user
  docker rmi -f "$COMPOSE_PROJECT_NAME"-{api,web}{,:prev-backup,-stops,-good} "$COMPOSE_PROJECT_NAME-backup" > /dev/null 2>&1
  rm -rf "$work"
}
trap cleanup EXIT

# ---- the "server": a checkout of the current files, an .env file and the running site, as before the first backup service
commit() { git -C "$origin" add -A && git -C "$origin" -c user.name=test -c user.email=test@local.test commit -qm "$1" && git -C "$origin" rev-parse HEAD; }
mkdir -p "$origin" "$work/bin"
(cd "$root" && git ls-files -z --cached --others --exclude-standard | tar --null --ignore-failed-read -T - -cf - 2> /dev/null) | tar -C "$origin" -xf -
sed -i -e '/^    <<: \*hardening$/d' -e '/^    tmpfs: /d' "$origin/docker-compose.yml"   # before the containers were protected
git -C "$origin" init -q -b main && commit "as on the server" > /dev/null
git clone -q "$origin" "$app" && git -C "$app" checkout -q --detach
admin_pass="Vps-Test-Pass-2026"
settings() { cat > "$app/.env" <<EOF
POSTGRES_PASSWORD=$(openssl rand -hex 16)
JWT_SIGNING_KEY=$(openssl rand -base64 48)
BOOTSTRAP_ADMIN_EMAIL=vps-admin@local.test
BOOTSTRAP_ADMIN_PASSWORD=$1
WEB_PORT=127.0.0.1:$port
BACKUP_AT_UTC=$(date -u -d "+12 hours" +%H:%M)
EOF
}
settings "$admin_pass"
for i in api web; do docker tag "rajex-$i:$base" "$COMPOSE_PROJECT_NAME-$i"; done
stack up -d --no-build --wait db api web > "$work/out" 2>&1 && pass "the site runs without a backup service" || fail "the site starts" "$(tail -n 20 "$work/out")"
api() { curl -s --max-time 15 -H 'content-type: application/json' "$@"; }
first_id() { grep -o '"id":"[^"]*"' | head -n 1 | cut -d'"' -f4; }
url="http://localhost:$port/api/v1"
until_true 60 curl -sf -o /dev/null --max-time 5 "http://localhost:$port/login" || fail "the web server answers"
token="$(api -d "{\"email\":\"vps-admin@local.test\",\"password\":\"$admin_pass\"}" "$url/auth/login" | sed -n 's/.*"accessToken":"\([^"]*\)".*/\1/p')"
api -H "authorization: Bearer $token" -d '{"code":"VPS1","name":"VPS Test","stateCode":"33","financialYearStartMonth":4,"requireJournalApproval":false}' "$url/companies" > /dev/null
company="$(sql "SELECT id FROM companies WHERE code = 'VPS1'")"
database="$(stack ps -q db)"

# ---- the deploy script of the workflow. Its web and API images are built already (a version of this test can name another image
# in frontend/image or backend/image, and have one more migration), and https://vornloerp.com is this stack.
migrations=backend/src/Rajex.Infrastructure/Persistence/Migrations
one_more=99990101000000_OneMore
awk '/<<.REMOTE_EOF./ { on = 1; next } /^ *REMOTE_EOF$/ { on = 0 } on' "$root/.github/workflows/deploy-vps.yml" > "$work/remote.sh"
grep -q 'Deploy script completed' "$work/remote.sh" || { echo "No deploy script found in the workflow" >&2; exit 2; }
docker_cli="$(command -v docker)"
cat > "$work/bin/docker" <<EOF
#!/usr/bin/env bash
case "\$*" in
  "compose build web") exec "$docker_cli" tag "\$(cat frontend/image 2> /dev/null || echo "rajex-web:$base")" "$COMPOSE_PROJECT_NAME-web" ;;
  "compose build api") exec "$docker_cli" tag "\$(cat backend/image 2> /dev/null || echo "rajex-api:$base")" "$COMPOSE_PROJECT_NAME-api" ;;
  "compose run "*" api --migrate-only") "$docker_cli" "\$@" || exit
    [[ -e "$migrations/$one_more.cs" ]] || exit 0
    exec "$docker_cli" compose exec -T db psql -U rajex -d rajex -qc "CREATE TABLE IF NOT EXISTS one_more (id int);
      INSERT INTO __ef_migrations_history VALUES ('$one_more', '8.0') ON CONFLICT DO NOTHING" ;;
esac
exec "$docker_cli" "\$@"
EOF
cat > "$work/bin/curl" <<EOF
#!/usr/bin/env bash
[[ ! -e "$work/unreachable" ]] || exit 7
exec "$(command -v curl)" "\${@/#https:\/\/vornloerp.com/http://localhost:$port}"
EOF
chmod +x "$work/bin/docker" "$work/bin/curl"
deploy() { PATH="$work/bin:$PATH" APP_DIR="$app" DEPLOY_TARGET=auto DEPLOY_SHA="$1" bash -s < "$work/remote.sh" > "$work/out" 2>&1; }
said() { if grep -qF -- "$2" "$work/out"; then pass "$1"; else fail "$1 (no '$2')" "$(tail -n 25 "$work/out")"; fi; }

# ---- 1. first deployment of the backup service (a backup, a restore test, and only then the service) and of the protection
cp "$root/docker-compose.yml" "$origin/"; echo "# a change" >> "$origin/scripts/restore.sh"; first="$(commit "first")"
deploy "$first" && pass "first deployment" || fail "first deployment" "$(tail -n 40 "$work/out")"
said "the database was saved before the API was replaced" "Backup verified"
said "the new API is healthy" "API is healthy."
check "the database runs on" "$(stack ps -q db)" "$database"
check "its data are still there" "$(api -H "authorization: Bearer $token" "$url/companies/$company" | grep -o '"name":"VPS Test"' | head -n 1)" '"name":"VPS Test"'
said "the first backup was made" "Backup set written: /backups/sets/rajex_"
said "the backup was restored and verified" "DRILL PASSED"
if grep -qE 'journals=|companies=|row counts' "$work/out"; then fail "no figures in the public log"; else pass "no figures in the public log"; fi
check "the scratch copy is gone" "$(sql "SELECT count(*) FROM pg_database WHERE datname LIKE 'rajex\_drill\_%'")" "0"
check "the deployment is recorded" "$(cat "$app-deploy-state/backup.sha")" "$first"
check "the folder belongs to the service only" "$(stat -c '%a %u' "$app-backups/nightly")" "700 999"
inside /opt/rajex/run.sh health && pass "the service is healthy" || fail "the service is healthy"
service="$(stack ps -q backup)"
check "it leaves no unnamed volumes behind" "$(docker inspect --format '{{range .Mounts}}{{.Type}} {{.Name}}{{"\n"}}{{end}}' "$service" | grep -cE '^volume [0-9a-f]{64}$')" "0"

# ---- 2. nobody can change the programs in the containers or gain rights in them, and they do their work all the same
for part in web:/app/server.js api:/app/Rajex.Api.dll backup:/opt/rajex/run.sh; do
  s="${part%%:*}"
  rights="$(stack exec -T "$s" sh -c 'grep -E "^(Uid|CapBnd|NoNewPrivs):" /proc/1/status' | tr -s '\t\n' ' ')"
  [[ "$rights" =~ ^Uid:\ [1-9][0-9]*\ .*CapBnd:\ 0+\ NoNewPrivs:\ 1 ]] && pass "$s runs without special rights" || fail "$s runs without special rights" "$rights"
  # The file belongs to one of the two; the other one is stopped by the file's own mode already.
  tried="$(for user in "$(stack exec -T "$s" id -u)" 0; do stack exec -T --user "$user" "$s" sh -c "echo >> ${part#*:} && echo CHANGED"; done 2>&1)"
  grep -qi 'read-only file system' <<< "$tried" && ! grep -q CHANGED <<< "$tried" && pass "neither its user nor root can change its program" \
    || fail "neither its user nor root can change its program" "$tried"
done
# What they do write: the API keeps a large file in /tmp on its way in, the web server keeps the pictures it has made smaller.
head -c 6800000 /dev/urandom | base64 > "$work/large.txt"   # 9 MB
branch="$(sql "SELECT id FROM branches WHERE company_id = '$company' LIMIT 1")"
request="$(api -H "authorization: Bearer $token" -d "{\"branchId\":\"$branch\",\"requisitionDate\":\"$(date -u +%F)\",\"lines\":[{\"description\":\"Paper\",\"quantity\":1,\"uom\":\"box\",\"estimatedRate\":95}]}" \
  "$url/companies/$company/purchase-requisitions" | first_id)"
files="$url/companies/$company/attachments"
curl -s --max-time 60 -H "authorization: Bearer $token" -F entityType=PurchaseRequisition -F "entityId=$request" -F "file=@$work/large.txt;type=text/plain" "$files" > "$work/out"
large="$(first_id < "$work/out")"
same() { curl -s --max-time 60 -H "authorization: Bearer $token" "$files/$large/download" | cmp -s - "$work/large.txt"; }
same && pass "a large file comes in and goes out unchanged" || fail "a large file comes in and goes out unchanged" "$(head -c 500 "$work/out")"
picture="$(curl -s --max-time 15 "http://localhost:$port/" | grep -oE '/_next/static/media/[A-Za-z0-9._-]+\.(png|jpg)' | head -n 1 | sed 's#/#%2F#g')"
kept() { curl -s -o /dev/null -D- --max-time 30 "http://localhost:$port/_next/image?url=$picture&w=640&q=75" | tr -d '\r' | sed -n 's/^x-nextjs-cache: //Ip'; }
check "a picture is prepared once and then kept" "$(kept) $(kept)" "MISS HIT"
check "nothing else tried to write" "$(stack logs web api 2>&1 | grep -ciE 'read-only file system|EROFS|permission denied|no space left')" "0"

# ---- 3. what the application shows, and what it can reach
health="$(api -H "authorization: Bearer $token" "$url/companies/$company/system/health")"
grep -qE '"backup":\{"status":"Healthy","lastBackupAt":"20[^"]*","lastRestoreDrillAt":"20' <<< "$health" && pass "system health shows the backup and the restore test" \
  || fail "system health shows the backup and the restore test" "$(grep -o '"backup":.*' <<< "$health")"
grep -q '"offsiteCopyStatus":"NotConfigured"' <<< "$health" && pass "and that nothing is kept outside the server" || fail "and that nothing is kept outside the server" "$(grep -o '"backup":.*' <<< "$health")"
stack exec -T api sh -c 'ls /backups' > /dev/null 2>&1 && fail "the API cannot see the backup sets" || pass "the API cannot see the backup sets"
stack exec -T api sh -c 'echo 1 > /backup-status/.last-backup' > /dev/null 2>&1 && fail "the API cannot change the status" || pass "the API cannot change the status"
# Setting up two-factor sign-in makes the API store its key ring; an attachment is a file of the API's user.
secret="$(api -H "authorization: Bearer $token" -d "{\"password\":\"$admin_pass\"}" "$url/auth/2fa/setup" | sed -n 's/.*"secret":"\([A-Z2-7 ]*\)".*/\1/p' | tr -d ' ')"
[[ -n "$secret" ]] && pass "two-factor set-up" || fail "two-factor set-up"
stack exec -T api sh -c 'mkdir -p /data/attachments/vps && echo "an attachment" > /data/attachments/vps/file'

# ---- 4. the users' own addresses, with a proxy in front as on the server; every 127.0.0.x is a user of its own
printf '{\n admin off\n auto_https off\n}\n:%s {\n reverse_proxy 127.0.0.1:%s\n}\n' "$((port + 1))" "$port" > "$work/Caddyfile"
docker run -d --name "$COMPOSE_PROJECT_NAME-front" --network host -v "$work/Caddyfile:/etc/caddy/Caddyfile:ro" caddy:2-alpine > /dev/null
front="http://127.0.0.1:$((port + 1))/api/v1"
for _ in $(seq 1 30); do curl -s -o /dev/null --max-time 5 "$front/auth/login" && break; sleep 1; done
login() { api -o /dev/null -w '%{http_code}' --interface "$1" -d "{\"email\":\"vps-admin@local.test\",\"password\":\"$2\"}" "${@:3}" "$front/auth/login"; }
recorded() { sql "SELECT ip_address FROM audit_logs WHERE action = 'auth.login' ORDER BY id DESC LIMIT 1"; }
check "a user signs in through the proxy" "$(login 127.0.0.2 "$admin_pass")" "200"
check "their own address is recorded" "$(recorded)" "127.0.0.2"
check "a user who claims another address signs in" "$(login 127.0.0.3 "$admin_pass" -H 'X-Forwarded-For: 203.0.113.9')" "200"
check "the claim is not recorded" "$(recorded)" "127.0.0.3"
wrong="$(for _ in $(seq 1 25); do api -o /dev/null -w '%{http_code}\n' --interface 127.0.0.4 -d '{"email":"nobody@local.test","password":"wrong"}' "$front/auth/login"; done | sort | uniq -c | xargs)"
[[ "$wrong" == *" 429" ]] && pass "many wrong sign-ins are stopped ($wrong)" || fail "many wrong sign-ins are stopped ($wrong)"
check "and lock nobody else out" "$(login 127.0.0.5 "$admin_pass")" "200"
check "https in front of the site is recognised" "$(api -o /dev/null -D- -H 'X-Forwarded-Proto: https' "$url/companies" | grep -ci '^strict-transport-security:')" "1"
grep -v '^WEB_PORT=' "$app/.env" > "$work/env"
check "without a setting only this machine reaches the site" "$(cd "$app" && docker compose --env-file "$work/env" config | grep -c 'host_ip: 127.0.0.1')" "1"
for s in db api web backup; do
  limit="$(docker inspect --format '{{index .HostConfig.LogConfig.Config "max-size"}} x {{index .HostConfig.LogConfig.Config "max-file"}}' "$(stack ps -q "$s")")"
  [[ "$limit" =~ ^[0-9]+m\ x\ [0-9]+$ ]] && pass "the log of $s is limited ($limit)" || fail "the log of $s is limited (got '$limit')"
done

# ---- 5. a broken version neither replaces the running service nor touches the site; the next run repeats only this part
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
said "and only that: web" "Skipping web rebuild"
said "and API are left alone" "Skipping api rebuild"
inside sh -c 'tar -tzf "$(ls -d /backups/sets/* | tail -n 1)/files.tar.gz"' > "$work/files"
grep -q 'dataprotection-keys/key-' "$work/files" && grep -q 'vps/file' "$work/files" && pass "the set has the key ring and the attachments" || fail "the set has the key ring and the attachments" "$(cat "$work/files")"

# ---- 6. nothing changed: the service is left alone; removed by hand: it comes back
service="$(stack ps -q backup)"
echo "A line." >> "$origin/README.md"; docs="$(commit "only documentation")"
deploy "$docs" && pass "a deployment without backup changes" || fail "a deployment without backup changes" "$(tail -n 40 "$work/out")"
said "leaves the service alone" "Skipping the backup service"
check "and running" "$(stack ps -q backup)" "$service"
stack rm -sf backup > /dev/null 2>&1
deploy "$docs" && pass "the same deployment after the service was removed" || fail "the same deployment after the service was removed" "$(tail -n 40 "$work/out")"
check "brings it back" "$(stack ps --status running -q backup | wc -l)" "1"
said "without rebuilding the site" "Skipping web rebuild"

# ---- 7. a version that does not work is not left on the server: the site goes on, or gets back the version it had
printf 'FROM rajex-api:%s\nENTRYPOINT ["sh", "-c", "case $1 in --migrate-only) exec dotnet Rajex.Api.dll $1 ;; esac; echo this version does not start; exit 1", "api"]\n' "$base" \
  | docker build -q -t "$COMPOSE_PROJECT_NAME-api-stops" - > /dev/null
printf 'FROM rajex-web:%s\nCMD ["sh", "-c", "exit 1"]\n' "$base" | docker build -q -t "$COMPOSE_PROJECT_NAME-web-stops" - > /dev/null
for i in api web; do printf 'FROM rajex-%s:%s\nLABEL org.opencontainers.image.version=good\n' "$i" "$base" | docker build -q -t "$COMPOSE_PROJECT_NAME-$i-good" - > /dev/null; done
refused() { deploy "$1" && fail "$2 fails the deployment" "$(tail -n 25 "$work/out")" || pass "$2 fails the deployment"; }
deployed() { deploy "$1" && pass "$2" || fail "$2" "$(tail -n 40 "$work/out")"; }
site() { stack ps -q web; stack ps -q api; git -C "$app" rev-parse HEAD; }   # the containers, and the version of the checkout
runs() { docker inspect --format '{{index .Config.Labels "org.opencontainers.image.version"}}' "$(stack ps -q web)" "$(stack ps -q api)" | xargs; }
images() { docker image inspect --format '{{.Id}}' "$1-web$2" "$1-api$2"; }
signs_in() { check "users sign in" "$(login 127.0.0.6 "$admin_pass")" "200"; }
as_it_was() { git -C "$origin" rm -rqf backend frontend && git -C "$origin" checkout -q "$docs" -- backend frontend; }   # the last good program
newest="$(sql 'SELECT max(migration_id) FROM __ef_migrations_history')"
before="$(site)"
for part in cs Designer.cs; do mv "$origin/$migrations/$newest.$part" "$origin/$migrations/${newest/_/_Renamed}.$part"; done
refused "$(commit "another name for a migration that is deployed")" "a version that does not know a change of the database"
said "and names the change" "does not know: $newest."
check "nothing was replaced" "$(site)" "$before"
as_it_was; echo "a change" > "$origin/backend/note.txt"; impossible="$(commit "a migration that is impossible in this database")"
row="$(sql "DELETE FROM __ef_migrations_history WHERE migration_id = '$newest' RETURNING quote_literal(migration_id) || ', ' || quote_literal(product_version)" | head -n 1)"
refused "$impossible" "a migration that is impossible"
sql "INSERT INTO __ef_migrations_history VALUES ($row)" > /dev/null
said "with the reason" "already exists"
check "nothing was replaced then either" "$(site)" "$before"
signs_in

as_it_was; echo "$COMPOSE_PROJECT_NAME-api-stops" > "$origin/backend/image"; echo "a change" > "$origin/frontend/note.txt"; echo "// one more" > "$origin/$migrations/$one_more.cs"
refused "$(commit "an API that does not start")" "an API that does not start"
said "with its own words" "this version does not start"
said "the site gets its version back" "The site works again, with the version it had"
signs_in
check "the web server went on all the time" "$(stack ps -q web)" "$(head -n 1 <<< "$before")"
check "the version before runs" "$(runs)" "$base $base"
check "the checkout is the one from before" "$(git -C "$app" rev-parse HEAD)" "$docs"
check "and so are the images" "$(images "$COMPOSE_PROJECT_NAME" "")" "$(images rajex ":$base")"
check "the failure is remembered" "$(cat "$app-deploy-state/api.sha")" "$first"
said "what stays in the database is named" "has changed the database, and that stays: $one_more."
dump="$(sed -n 's/.*The database as it was: //p' "$work/out")"     # docs/RUNBOOK.md §3.7: only when the version before cannot work with the change
stack exec -T db createdb -U rajex rajex_restored > "$work/out" 2>&1
(cd "$app" && docker compose exec -T db pg_restore -U rajex -d rajex_restored --exit-on-error) < "$dump" >> "$work/out" 2>&1 \
  && pass "the copy of the database from before can be restored" || fail "the copy of the database from before can be restored" "$(cat "$work/out")"
stack stop api > /dev/null 2>&1
sql 'ALTER DATABASE rajex RENAME TO rajex_damaged' postgres > /dev/null && sql 'ALTER DATABASE rajex_restored RENAME TO rajex' postgres > /dev/null
stack up -d --no-build --no-deps --wait api > /dev/null 2>&1
signs_in
check "and has nothing of the change" "$(sql "SELECT to_regclass('one_more') IS NULL, max(migration_id) FROM __ef_migrations_history")" "t|$newest"
sql 'DROP DATABASE rajex_damaged' postgres > /dev/null

as_it_was; echo "$COMPOSE_PROJECT_NAME-web-stops" > "$origin/frontend/image"; before="$(stack ps -q api)"
refused "$(commit "a web server that does not start")" "a web server that does not start"
said "the site gets its version back" "The site works again, with the version it had"
signs_in
check "the API went on all the time" "$(stack ps -q api)" "$before"
check "the version before runs" "$(runs)" "$base $base"
check "and nothing is said about the database" "$(grep -c 'changed the database' "$work/out")" "0"

# The night of 26 December 2026: the next version has the program of the last good one, so nothing seems to have changed, but
# the container of the failed one is still there.
as_it_was; same_again="$(commit "the program of the last good version")"
docker tag "$COMPOSE_PROJECT_NAME-api-stops" "$COMPOSE_PROJECT_NAME-api"; stack up -d --no-build --no-deps api > /dev/null 2>&1; sleep 2
# It starts again and again; between two starts its name may not be known, and then no answer comes in time: ask once more.
down=000; for _ in 1 2 3 4; do down="$(login 127.0.0.6 "$admin_pass")"; [[ "$down" != 000 ]] && break; done
check "the API is down" "$down" "500"
deployed "$same_again" "a deployment without a change repairs it"
signs_in

echo "$COMPOSE_PROJECT_NAME-api-good" > "$origin/backend/image"; echo "$COMPOSE_PROJECT_NAME-web-good" > "$origin/frontend/image"; good="$(commit "a good version")"
PATH="$work/bin:$PATH" APP_DIR="$app" DEPLOY_TARGET=auto DEPLOY_SHA="$good" bash -s < "$work/remote.sh" 2>&1 | sed '/Waiting for the API container/q' > "$work/out"
said "the connection breaks while the API is replaced" "Waiting for the API container"
check "the version before runs again" "$(runs)" "$base $base"
check "the checkout and the records are the ones from before" "$(git -C "$app" rev-parse HEAD) $(cat "$app-deploy-state/api.sha")" "$same_again $same_again"
signs_in
touch "$work/unreachable"; flock "$app-deploy-state/lock" sleep 3 & sleep 0.5
refused "$good" "a site that cannot be reached from outside"
said "it waited for the deployment that was still running" "Waiting for it"
said "it says that the version itself works" "works on this server, but not at https://vornloerp.com"
check "and leaves it there" "$(runs) $(git -C "$app" rev-parse HEAD) $(cat "$app-deploy-state/api.sha")" "good good $good $good"
rm "$work/unreachable"
deployed "$good" "the same deployment, with the site reachable"
said "it was checked from outside" "Live verification PASSED"
before="$(site)"
deployed "$same_again" "an older version whose checks ended later"
said "is not deployed" "already has a newer version"
check "the newer one stays" "$(site)" "$before"

# ---- 8. optional services, switched on in .env and with the command of docs/OPS_ACTIVATION_CHECKLIST.md. The mail server is a
# stand-in on the network of the containers; only that the API trusts its certificate is a setting of this test.
handed_on() { docker compose --env-file /dev/null -f "$root/$1" config --no-interpolate --format json | jq -r '.services.api.environment | keys[]' | sort; }
check "docker-compose.yml hands on every setting that deploy/compose.yml does, but two that are not for this server" \
  "$(comm -23 <(handed_on deploy/compose.yml) <(handed_on docker-compose.yml) | xargs)" "ForwardedHeaders__ForwardLimit Logging__Format"
for file in .env.example docs/OPS_ACTIVATION_CHECKLIST.md; do
  names="$(grep -oE '^(# )?[A-Z][A-Z0-9_]+=' "$root/$file" | tr -d '#= ' | sort -u)"
  without="$(for name in $names; do grep -qE "[$][{]$name[}:-]" "$root/docker-compose.yml" || echo "$name"; done | xargs)"
  [[ -n "$names" && -z "$without" ]] && pass "every setting in $file has an effect" || fail "every setting in $file has an effect" "$without"
done
services() { api -H "authorization: Bearer $token" "$url/companies/$company/admin/integrations" | jq -c '[.emailConfigured, .storageProvider, .gstPortalConfigured, .aiConfigured]'; }
put_into_effect() { stack run --rm --no-deps -T api --migrate-only > "$work/out" 2>&1 && stack up -d --no-deps --wait api >> "$work/out" 2>&1; }
check "without settings they are off" "$(services)" '[false,"Local directory",false,false]'
mail_password='Pa$$word #1 "x"'; mkdir "$work/mails"
openssl req -x509 -newkey rsa:2048 -nodes -days 2 -subj "/CN=Stand-in for a mail server" -keyout "$work/mail.key" -out "$work/mail.pem" -addext "subjectAltName=DNS:smtp.provider.test" 2> /dev/null
docker run -d --name "$COMPOSE_PROJECT_NAME-mail" --user "$(id -u):$(id -g)" --network "${COMPOSE_PROJECT_NAME}_default" --network-alias smtp.provider.test \
  -e MAIL_USER=no-reply@vornloerp.com -e MAIL_PASSWORD="$mail_password" -v "$root/scripts/tests:/tests:ro" -v "$work/mail.pem:/mail.pem:ro" -v "$work/mail.key:/mail.key:ro" \
  -v "$work/mails:/mails" node:22-alpine node /tests/smtp-stand-in.mjs 587 /mail.pem /mail.key /mails > /dev/null
printf 'services:\n  api:\n    environment: { SSL_CERT_FILE: /mail.pem }\n    volumes: ["%s:/mail.pem:ro"]\n' "$work/mail.pem" > "$app/docker-compose.override.yml"
cp "$app/.env" "$work/env"
cat >> "$app/.env" <<EOF
SMTP_HOST=smtp.provider.test
SMTP_PORT=587
SMTP_FROM=no-reply@vornloerp.com
SMTP_USERNAME=no-reply@vornloerp.com
SMTP_PASSWORD='$mail_password'
STORAGE_PROVIDER=S3
S3_ENDPOINT=https://s3.provider.test
S3_BUCKET=test-bucket
S3_ACCESS_KEY='test-key'
S3_SECRET_KEY='test-secret'
AI_PROVIDER=Gemini
AI_API_KEY='test-key'
AI_MODEL=test-model
GST_PORTAL_NAME=Test GSP
GST_PORTAL_BASE_URL=https://gsp.provider.test
GST_PORTAL_CLIENT_ID='test-client'
GST_PORTAL_CLIENT_SECRET='test-secret'
EOF
put_into_effect && pass "settings in .env are put into effect" || fail "settings in .env are put into effect" "$(tail -n 25 "$work/out")"
check "the application has them" "$(services)" '[true,"S3 (test-bucket)",true,true]'
same && pass "a file from before is still there" || fail "a file from before is still there"
api -d '{"email":"vps-admin@local.test"}' "$url/auth/password-reset/request" > /dev/null
until_true 60 test -s "$work/mails/1.txt" && pass "a forgotten password: the mail arrives" || fail "a forgotten password: the mail arrives" "$(stack logs --no-color --tail 20 api)"
check "it has the sender of the site" "$(grep -cE '^From: "?Vornlo ERP"? <no-reply@vornloerp.com>' "$work/mails/1.txt")" "1"
reset="$(grep -oE 'https://vornloerp\.com/reset-password#token=[A-Za-z0-9_-]+' "$work/mails/1.txt" | head -n 1 | sed 's/.*token=//')"
admin_pass="Vps-Test-Pass-2027"
check "and the link sets a new password" "$(api -o /dev/null -w '%{http_code}' -d "{\"token\":\"$reset\",\"newPassword\":\"$admin_pass\"}" "$url/auth/password-reset/confirm")" "204"
signs_in
token="$(api -d "{\"email\":\"vps-admin@local.test\",\"password\":\"$admin_pass\"}" "$url/auth/login" | sed -n 's/.*"accessToken":"\([^"]*\)".*/\1/p')"
sed -i '/^SMTP_FROM=/d' "$app/.env"; before="$(site)"
put_into_effect && fail "a missing setting stops the command" || pass "a missing setting stops the command"
said "with the reason" "Email:Smtp:From must be a valid address"
echo "a change" > "$origin/backend/for-a-server-with-wrong-settings.txt"
refused "$(commit "a version for a server with a missing setting")" "a missing setting"
said "with the reason" "Email:Smtp:From must be a valid address"
check "and nothing was replaced" "$(site)" "$before"
signs_in
cp "$work/env" "$app/.env"; rm "$app/docker-compose.override.yml"
put_into_effect && check "without the settings they are off again" "$(services)" '[false,"Local directory",false,false]' || fail "without the settings they are off again" "$(tail -n 25 "$work/out")"
same && pass "and the file is there" || fail "and the file is there"

# ---- 9. the encrypted copy outside the server. Google is a stand-in on the network of the containers; only the certificate that
# the backup service trusts is a setting of this test. The administrator uses an authenticator app from here on.
code() {   # the six digits that the app shows now
  local key hash at
  key="$(printf %s "$secret" | base32 -d | od -An -v -tx1 | tr -d ' \n')"
  hash="$(printf "$(printf '%016x' $(( $(date +%s) / 30 )) | sed 's/../\\x&/g')" | openssl dgst -sha1 -mac HMAC -macopt "hexkey:$key" | sed 's/.* //')"
  at=$(( 16#${hash:39:1} * 2 )); printf '%06d' $(( (16#${hash:at:8} & 0x7fffffff) % 1000000 ))
}
api -H "authorization: Bearer $token" -d "{\"code\":\"$(code)\"}" "$url/auth/2fa/enable" | grep -q recovery && pass "two-factor sign-in is switched on" || fail "two-factor sign-in is switched on"
drive="$work/drive"; mkdir "$drive"
openssl req -x509 -newkey rsa:2048 -nodes -days 2 -subj "/CN=Stand-in for Google" -keyout "$work/google.key" -out "$work/google.pem" \
  -addext "subjectAltName=DNS:script.google.com,DNS:script.googleusercontent.com" 2> /dev/null
docker run -d --name "$COMPOSE_PROJECT_NAME-google" --user "$(id -u):$(id -g)" --network "${COMPOSE_PROJECT_NAME}_default" --network-alias script.google.com \
  --network-alias script.googleusercontent.com -v "$root:/erp:ro" -v "$work/google.pem:/google.pem:ro" -v "$work/google.key:/google.key:ro" -v "$drive:/drive" \
  node:22-alpine node /erp/scripts/tests/google-stand-in.mjs 443 /google.pem /google.key /drive > /dev/null
printf 'services:\n  backup:\n    environment: { CURL_CA_BUNDLE: /backups/google.pem }\n' > "$app/docker-compose.override.yml"
stack up -d --no-build --no-deps backup > /dev/null 2>&1
typed() { (cd "$app" && docker compose --profile backup exec -T backup "$@"); }     # like inside, with something typed in
typed sh -c 'cat > /backups/google.pem' < "$work/google.pem"
google_up() { docker logs "$COMPOSE_PROJECT_NAME-google" 2>&1 | grep -q 'on port'; }
until_true 60 google_up || fail "the stand-in for Google starts" "$(docker logs "$COMPOSE_PROJECT_NAME-google" 2>&1 | tail -n 10)"
connect() {   # the set-up; the passphrase is typed as it was shown
  rm -f "$work/keys"; mkfifo "$work/keys"
  typed /opt/rajex/offsite.sh setup < "$work/keys" > "$work/out" 2>&1 & local setting_up=$!
  exec 8> "$work/keys"; echo "$address" >&8
  until_true 20 grep -q 'Type it in' "$work/out"
  passphrase="$(sed -n 's/^    \([A-Z0-9-]*\)$/\1/p' "$work/out")"; (echo "$passphrase" >&8) 2> /dev/null     # it may have ended already
  exec 8>&-; wait "$setting_up"
}
address="https://script.google.com/macros/s/AKfycbx_secret-address_0123456789/exec"
connect && pass "Google Drive is connected" || fail "Google Drive is connected" "$(cat "$work/out")"
copied() { ls "$drive" | grep -q "^$1\."; }
copied "$(inside sh -c 'ls /backups/sets | tail -n 1')" && pass "the newest backup is there" || fail "the newest backup is there" "$(ls "$drive")"
check "the address and the passphrase are for the service only" "$(inside stat -c '%a %u' /backups/offsite)" "700 999"
copies() { api -H "authorization: Bearer $token" "$url/companies/$company/system/health" | grep -o '"lastOffsiteCopyAt":.*"offsiteCopyStatus":"[A-Za-z]*"'; }
[[ "$(copies)" == '"lastOffsiteCopyAt":"20'*'"Healthy"' ]] && pass "system health shows the copy" || fail "system health shows the copy" "$(copies)"

# ---- 10. the nightly run, by itself, at the time set in .env (here the next full minute that is at least 15 seconds away)
nightly=$(( ($(date -u +%s) + 75) / 60 * 60 ))
sed -i "s/^BACKUP_AT_UTC=.*/BACKUP_AT_UTC=$(date -u -d "@$nightly" +%H:%M)/" "$app/.env"
stack up -d --no-build --no-deps backup > /dev/null 2>&1
before="$(sets)"
while (( $(date -u +%s) < nightly + 45 )) && [[ "$(sets)" == "$before" ]]; do sleep 3; done
sleep 2
late="$(inside sh -c 'ls /backups/sets | tail -n 1')"
[[ "$(sets)" == "$((before + 1))" && "$late" > "rajex_$(date -u -d "@$((nightly - 1))" +%Y%m%dT%H%M%SZ)" ]] && pass "the nightly backup runs by itself ($late)" \
  || fail "the nightly backup runs by itself (nightly time $(date -u -d "@$nightly" +%T), newest set $late)" "$(stack logs --no-color --tail 20 backup)"
until_true 30 copied "$late" && pass "and is copied to Google Drive" || fail "and is copied to Google Drive" "$(stack logs --no-color --tail 20 backup)"
stack logs --no-color backup > "$work/out" 2>&1
if grep -qF -e "${address:?}" -e "${passphrase:?}" "$work/out"; then fail "neither the address nor the passphrase is in the log"; else pass "neither the address nor the passphrase is in the log"; fi

# ---- 11. restoring the nightly set, as in docs/RUNBOOK.md §3.6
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

# ---- 12. the server is lost: docs/RUNBOOK.md §3.6c, step by step, with the copy in Google Drive and the passphrase on paper
mkdir "$work/downloaded" && cp "$drive/$late".* "$work/downloaded/"; file="$(ls "$work/downloaded" | tail -n 1)"
[[ "$file" == *.002-of-002 ]] && pass "with the large file the copy has two parts" || fail "with the large file the copy has two parts" "$(ls "$work/downloaded")"
stack down -v > /dev/null 2>&1; docker run --rm -v "$work:/w" --entrypoint rm postgres:16 -rf /w/pro-erp-backups; rm -rf "$app-deploy-state"
settings "Another-Pass-2027"     # nothing of the old .env is needed
empty() {
  stack up -d --no-build --wait db api web && stack build -q backup \
    && stack run --rm --no-deps -T --user root --cap-add CHOWN --cap-add FOWNER --entrypoint sh backup \
      -c 'chown 999:999 /backups /backup-status && chmod 700 /backups && chmod 755 /backup-status' \
    && stack up -d backup
}
empty > "$work/out" 2>&1 && pass "a new, empty server" || fail "a new, empty server" "$(tail -n 40 "$work/out")"
docker run --rm -v "$work/downloaded:/copy:ro" -v "$app-backups/nightly:/nightly" --entrypoint cp postgres:16 -r /copy/. /nightly/     # as root, like scp
typed /opt/rajex/offsite.sh open "/backups/$file" <<< "$passphrase" > "$work/out" 2>&1 && pass "the copy opens" || fail "the copy opens" "$(cat "$work/out")"
restore() {   # the steps of §3.6 with the set $1 and all its files
  inside /opt/rajex/restore.sh "/backups/sets/$1" rajex_restored /backups/restored \
    && inside /opt/rajex/verify-restore.sh rajex_restored --manifest "/backups/sets/$1/manifest.txt" --storage /backups/restored && stack stop api \
    && sql 'ALTER DATABASE rajex RENAME TO rajex_empty' postgres && sql 'ALTER DATABASE rajex_restored RENAME TO rajex' postgres \
    && docker run --rm -v "${COMPOSE_PROJECT_NAME}_files:/files" -v "$app-backups/nightly/sets/$1:/set:ro" postgres:16-alpine tar -xzf /set/files.tar.gz -C /files \
    && stack up -d --no-build --wait api
}
restore "$late" > "$work/out" 2>&1 && ! grep -q '^FAIL' "$work/out" && pass "it is restored" || fail "it is restored" "$(cat "$work/out")"
challenge="$(api -d "{\"email\":\"vps-admin@local.test\",\"password\":\"$admin_pass\"}" "$url/auth/login" | sed -n 's/.*"challengeToken":"\([^"]*\)".*/\1/p')"
token="$(api -d "{\"challengeToken\":\"$challenge\",\"code\":\"$(code)\"}" "$url/auth/2fa/verify" | sed -n 's/.*"accessToken":"\([^"]*\)".*/\1/p')"
[[ -n "$token" ]] && pass "the administrator signs in with the old password and the authenticator app" || fail "the administrator signs in with the old password and the authenticator app"
check "the company is there" "$(api -H "authorization: Bearer $token" "$url/companies/$company" | grep -o '"name":"VPS Test"' | head -n 1)" '"name":"VPS Test"'
check "and the attachment" "$(stack exec -T api cat /data/attachments/vps/file 2>&1)" "an attachment"
same && pass "and the large file" || fail "and the large file"

echo "$passed passed, $failed failed"
[[ $failed -eq 0 ]]
