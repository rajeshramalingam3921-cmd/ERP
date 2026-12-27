# Vornlo — operations runbook

What to watch, what each alert means, and how to recover. Commands assume the PG* variables (`PGHOST`, `PGUSER`,
`PGPASSWORD`) point at the database server and `RAJEX_STORAGE_PATH` at the attachment folder (`Storage__LocalPath`).
Nothing here deletes data: restores go into **new** databases and folders, and switching over is a configuration change.

## 1. Health endpoints

| Endpoint | Use | Answers |
|---|---|---|
| `GET /health/live` | Liveness probe (restart the container only when this fails) | 200 while the process answers; checks nothing else, so a database outage does not cause restart loops |
| `GET /health/ready` | Readiness probe, load balancer, uptime monitor | 200 `Healthy` or `Degraded` (keep serving, a part is impaired), 503 `Unhealthy` (take out of rotation). JSON lists each check |
| `GET /health` | Older probe kept for compatibility | 200 `{"status":"ok"}` when the database answers |
| `GET /metrics` | Prometheus scrape | Only when `Monitoring__MetricsToken` is set; send `Authorization: Bearer <token>`. 404 otherwise |

Readiness checks (descriptions are fixed texts; error details are only in the log):

| Check | Unhealthy / Degraded means | First action |
|---|---|---|
| `database` | **Unhealthy**: the database does not answer within 5 s | §3.1 |
| `migrations` | **Unhealthy**: this API build expects migrations the database does not have | §3.2 |
| `storage` | **Degraded**: attachment folder not configured or not writable — uploads/downloads fail, everything else works | §3.3 |
| `notification_worker` | **Degraded**: no good worker cycle for 2 min (or 5 polls), or 3 failures in a row — notifications and e-mail are delayed | §3.4 |
| `email_outbox` | **Degraded**: an e-mail failed in the last 24 h, or one is overdue by 30 min | §3.5 |

## 2. Metrics and suggested alerts

| Metric | Meaning | Suggested alert |
|---|---|---|
| `rajex_database_up` | 1 when the database answered the scrape | `== 0` for 2 min → page |
| `rajex_http_requests_total{method,code}` | Requests by status class | `rate(code="5xx") / rate(all) > 2%` for 10 min |
| `rajex_http_request_duration_seconds` | Latency histogram | p95 > 2 s for 15 min |
| `rajex_worker_last_success_age_seconds` | Seconds since the worker's last good cycle | `> 300` (on instances with `rajex_worker_enabled 1`) |
| `rajex_worker_consecutive_failures` | Failed cycles in a row | `>= 3` |
| `rajex_notification_backlog` | Recent audit entries not yet turned into notifications | `> 500` for 10 min |
| `rajex_email_outbox{state="failed_24h"}` | E-mails that gave up after 5 attempts | `> 0` |
| `rajex_email_outbox{state="pending"}` | E-mails waiting | growing for 30 min |
| `rajex_storage_configured` | 1 when attachments are on | `== 0` in production |
| `rajex_process_working_set_bytes`, `rajex_dotnet_gc_heap_bytes`, `rajex_threadpool_queue_length`, `rajex_uptime_seconds` | Process health; uptime resetting means restarts | restarts > 3 in 30 min |

Also alert on: disk usage of the database volume and the attachment volume above 80%, and TLS certificate expiry within 14 days.
The app itself tells administrators when backups or restore drills stop (§3.6b), where the backup service reports to it
(`Backup__StatusFile`, set in both compose files); without that, alert on the backup job not producing a set in 26 h and on the weekly
drill not printing `DRILL PASSED`.

## 3. Recovery procedures

### 3.1 Database not reachable
1. `pg_isready -h $PGHOST` and the database server's own status/logs. Check disk space on the database volume
   (PostgreSQL stops accepting writes when full) and connection limits (`SELECT count(*) FROM pg_stat_activity`).
2. API instances keep running and report 503 on `/health/ready`; they recover by themselves once the database answers.
   An API started while the database is down also starts and waits, unless `Database__MigrateOnStartup` is on (then it
   exits and the container restart policy retries).
3. If the database is lost or corrupted, restore (§3.6).

### 3.2 Migrations pending
The API was deployed before its migrations were applied. Either apply them (reviewed script:
`dotnet ef migrations script --idempotent`, after a backup — see README) or roll back to the previous image (§3.7).
Never edit the migration history table by hand.

**A migration that was deployed is never renamed, changed or removed**, also not a minute later. The database knows it by its name: under
another one the next version makes the same change a second time, fails (`42P07: relation … already exists`) and stops on every start. That
is why nobody could sign in for 30 minutes on 26 December 2026. What is wrong in it is corrected by a new migration.

### 3.3 Attachment storage
Check that `Storage__LocalPath` is set, the volume is mounted, writable by the API user, and not full. Files are never
overwritten or deleted by the application, so a full disk is the usual cause. After fixing, the check turns Healthy on
the next probe. A download that fails with `attachment.integrity` means a stored file no longer matches its SHA-256:
restore that file from the latest backup set (`files.tar.gz`, path = the attachment's storage key) — never re-upload
over it.

With an object store (`Storage__Provider=S3`) the users read "The file storage of this server refused the request or did not
answer", and the log has the store's own reason, for example `The file store refused a PUT: HTTP 403 AccessDenied.` Files saved
before the store was switched on are still read from the volume.

### 3.4 Notification worker stalled
1. Search the log for `Background round failed` (each has the exception). The name of the job follows: Notifications, E-mail,
   Webhooks or Scheduled reports. They run independently, so a mail server that hangs does not hold up the others. The check and
   the metrics look at the notifications only. For mails see §3.5; a scheduled report that could not run has the reason in its
   history (Reports & Analytics → Scheduled reports → History), and the next one runs all the same.
2. Only one instance processes at a time (database lock); if every instance shows the check Degraded, the cause is shared
   (database, SMTP). Restarting the API is safe: processing is idempotent and resumes from the audit log; entries older
   than `Notifications__LookbackMinutes` (15) are not picked up after a long outage — approvals are still visible in the
   approval queues, only the notification is missed.

### 3.5 E-mail failures
`Notifications` page → channel status shows sent/waiting/failed counts; the outbox row keeps the last error. Fix the SMTP
settings or credentials (secret store; on the VPS `.env`, `docs/OPS_ACTIVATION_CHECKLIST.md`), then the waiting messages go out on
the next cycles. Failed messages are not resent automatically. `The mail server … did not answer within 30 seconds` means a wrong
name or port, or a firewall in between.

### 3.6 Restore from backup
1. Pick the backup set (`<db>_<UTC timestamp>/`), copy it to the restore host, and confirm `SHA256SUMS` passes (the restore
   script checks it again).
2. `scripts/restore.sh <set> rajex_restored_<date> /data/attachments-restored_<date>` — new database and empty folder only.
3. `scripts/verify-restore.sh rajex_restored_<date> --manifest <set>/manifest.txt --storage /data/attachments-restored_<date>`
   must print only `OK` lines.
4. Stop the API, point `ConnectionStrings__Default` and `Storage__LocalPath` at the restored copies, start it, check
   `/health/ready`, sign in and open the trial balance.
5. Tell users the recovery point (the set's timestamp): anything entered after it must be re-entered. Keep the damaged
   database untouched until the cause is understood.

**On the VPS** (`docs/DEPLOYMENT.md` §7) the backup service has the scripts and the sets. Steps 1–3, with the site running:
```bash
cd /opt/pro-erp
dc() { docker compose --profile backup "$@"; }
dc exec backup ls /backups/sets                          # choose a set; the time in its name is UTC
set=rajex_20261224T203015Z
dc exec backup /opt/rajex/restore.sh /backups/sets/$set rajex_restored /backups/restored
dc exec backup /opt/rajex/verify-restore.sh rajex_restored --manifest /backups/sets/$set/manifest.txt --storage /backups/restored
```
Only `OK` lines? Then switch over. The site is down until the last command has finished:
```bash
dc stop api
dc exec db psql -U rajex -d postgres -c 'ALTER DATABASE rajex RENAME TO rajex_damaged'
dc exec db psql -U rajex -d postgres -c 'ALTER DATABASE rajex_restored RENAME TO rajex'
dc up -d --wait api
```
When attachment files are lost or damaged as well (downloads fail, §3.3), put the set's files back before the last command.
Stored files never change, so this adds what is missing and leaves newer files alone:
```bash
docker run --rm -v pro-erp_files:/files -v /opt/pro-erp-backups/nightly/sets/$set:/set:ro postgres:16-alpine \
  tar -xzf /set/files.tar.gz -C /files
```
Afterwards remove `/opt/pro-erp-backups/nightly/restored`, and `rajex_damaged` once it is no longer needed.

### 3.6b No backup on the VPS
Everyone who may open System health is told in the app (🔔) when no backup has completed in 26 hours, when no restore drill has passed in
9 days, when the last copy in Google Drive is older than 50 hours, or when the app cannot see one of these times. System health then shows
Stale or Unknown, and `dc ps` the service as unhealthy when it is the backup.
The app tells nobody when it is down itself: watch `/health/ready` from outside (§1). `dc logs --tail 50 backup` names the reason:
- **Not enough disk space**: see what fills the disk (`df -h`, `docker system df`) and free some. Old sets are removed only
  after a new one was made, so when they are the reason, move the oldest ones elsewhere and lower `BACKUP_KEEP_DAYS`.
- **The database did not answer**: §3.1.
- **`file changed as we read it`**: somebody or something was writing to the file it names. The application never changes a file that
  it has stored, so find out what does. (That a folder changes is normal and does not stop a backup.)
- The service tries again every 30 minutes. At once, by hand: `dc exec backup /opt/rajex/run.sh backup-now`.
- **DRILL FAILED**: the backups are made but one could not be restored or did not match. Read
  `/opt/pro-erp-backups/nightly/drills/last-drill.log`; repeat with `dc exec backup /opt/rajex/run.sh drill-now`. Do not
  change or migrate anything until a drill passes.
- **COPY FAILED**: the backups are made, but their copy does not reach Google Drive (`docs/DEPLOYMENT.md` §7). The line before it says why:
  - `storage quota`: that Google Drive is full.
  - `asks for a sign-in`, `not the answer of the script`: the deployment was changed or removed, or its permission was withdrawn. Open the
    project on <https://script.google.com>, run `doGet` in the editor once (Google asks for the permission again if it is missing), and look at
    Deploy → Manage deployments. With another URL: `dc exec backup /opt/rajex/offsite.sh setup`; the passphrase stays.
  - `Could not resolve host`, `timed out`: this server does not reach Google.

  At once, by hand: `dc exec backup /opt/rajex/offsite.sh send`.
- The service is missing (`dc ps -a` does not list it): `dc up -d --build backup`, or run the deploy workflow with `backup`.
- A drill that was cut off (power loss) can leave a database `rajex_drill_…` and a folder `nightly/tmp/rajex-drill-files.…`;
  both can be removed.

### 3.6c The VPS is lost
What is needed: the copies in Google Drive, their passphrase, and a new server. What was entered after the last copy has to be entered again.
1. **New server** with Docker Engine and Compose; the repository in `/opt/pro-erp`; a new `.env` made from `.env.example` (nothing of the old one
   is needed: new values for `POSTGRES_PASSWORD` and `JWT_SIGNING_KEY`). An empty system and the backup service:
   ```bash
   cd /opt/pro-erp
   dc() { docker compose --profile backup "$@"; }
   dc up -d --build --wait db api web
   dc build backup
   dc run --rm --no-deps -T --user root --cap-add CHOWN --cap-add FOWNER --entrypoint sh backup \
     -c 'chown 999:999 /backups /backup-status && chmod 700 /backups && chmod 755 /backup-status'
   dc up -d backup
   ```
2. **The copy**: in Google Drive, folder `Vornlo backup copies`, download the newest `rajex_….tar.gpg`, or all its parts, and put it into
   `/opt/pro-erp-backups/nightly/` (`scp rajex_20261224T203015Z.* root@<server>:/opt/pro-erp-backups/nightly/`). Then, with its whole name (of
   a copy in parts, the name of one of them), and the passphrase when it asks:
   ```bash
   dc exec backup /opt/rajex/offsite.sh open /backups/rajex_20261224T203015Z.1a2b3c4d.tar.gpg
   ```
3. **Restore** the set as in §3.6, "On the VPS", with the attachment files. Everybody signs in with their old password, and the authenticator apps
   go on working. What §3.6 renames to `rajex_damaged` is only the empty database of step 1.
4. **Go on**: point the domain to the new server, with a proxy for https in front of the site's port (`WEB_PORT` in `.env`), and put its address
   and key into the repository secrets `VPS_HOST` and `VPS_SSH_KEY` for the next deployments. `dc exec backup /opt/rajex/offsite.sh setup`, with
   the URL from Deploy → Manage deployments of the script, continues the copies; the passphrase stays. Remove the downloaded files from
   `/opt/pro-erp-backups/nightly/`.

A copy also opens without any of our scripts, on every computer with `gpg` and `tar`: `cat rajex_….tar.gpg* | gpg --decrypt | tar -xf -`.

### 3.7 Roll back a deployment
`scripts/deploy.sh` rolls back by itself when a new version does not become healthy. To roll back later by hand, deploy the
previous tag again: `scripts/deploy.sh <env> <previous tag>` (it takes a fresh backup first). If the release applied migrations, check whether they are
backward compatible (they add tables/columns; the older build ignores them). If not, restore the pre-deployment backup
(§3.6) — the deploy procedure takes one before migrating.

**On the VPS** a version that does not work is not left there. The run on GitHub fails, the site goes on with the version it had, and the log
of the run says why:

| In the log | What it means, and what to do |
|---|---|
| `the database has changes that this version does not know: …` | Nothing was built or replaced. The migrations it names were deployed once and are missing in this version, or have another name (§3.2). Give them back their files and names, and deploy again |
| `the new version cannot make its changes in the database, or refuses a setting in .env` | Nothing was replaced. The reason is above that line. A migration that failed has changed nothing and may be corrected. A line such as `Email:Smtp:From must be a valid address` names a setting: correct it in `.env` (`docs/OPS_ACTIVATION_CHECKLIST.md`) and deploy again |
| `the new version of the API does not work`, `the site does not work on this server` | The version before was started again. The reason is above that line, from the log of the new version |
| `The new version has changed the database, and that stays: …` | Usually nothing to do: migrations add tables and columns, and the version before ignores them. These migrations are deployed now, so the next version has to have them as they are (§3.2) |
| `the version before does not work either` | The site is down. `docker compose ps` and `docker compose logs --tail 60 api` say why. When it cannot work with what the new version has changed in the database, restore the copy from before (below) |
| `works on this server, but not at https://vornloerp.com` | The new version runs. Look at the shared Caddy, the domain and the certificate |
| `another deployment has been running on this server for more than 15 minutes` | Nothing was changed. `fuser -v /opt/pro-erp-deploy-state/lock` shows it |

*The database as it was before a deployment* — the log names the copy (`The database as it was: …`). It goes into a new database, never into
the one that is there: the tables of the new version would stay, and the next deployment would stop at them.
```bash
cd /opt/pro-erp
copy=/opt/pro-erp-predeploy-backups/predeploy_20261226T183542Z_0a1b2c3d4e5f.dump
docker compose exec -T db createdb -U rajex rajex_restored
docker compose exec -T db pg_restore -U rajex -d rajex_restored --exit-on-error < $copy
```
Without an error, switch over with the second block of §3.6, "On the VPS". What was entered after the copy has to be entered again.

*Back to the version before the last deployment*, when it worked at first and turned out to be wrong later:
```bash
docker tag pro-erp-api:prev-backup pro-erp-api && docker compose up -d --no-deps api     # for the web server the same with web
```
It runs until the next version of this part is deployed.

### 3.8 Accounts and keys
- A user locked out after repeated failures is unlocked automatically after `Jwt__LockoutMinutes` (15).
- Rotating `Jwt__SigningKey` signs everyone out (access tokens become invalid; sessions refresh into new tokens only after
  signing in again). Change it in the secret store and restart all instances together.
- Lost or stolen phone: the user signs it out under **Account → Signed-in devices** (or an administrator uses
  **Users → Devices → Sign out of all devices**); its tokens stop working within seconds. Ask the user to change their
  password if the device was unlocked. Audit entries: `auth.session_revoked`, `user.sessions_revoked`.
- Forcing an app update: set `Mobile__MinimumAppVersion` and restart; older apps are told to update at their next refresh.
- Requiring the app lock: set `Mobile__RequireAppLock=true` (and `Mobile__AppLockMinutes`) and restart; apps apply it the next
  time they start with a connection. Phones without a screen lock then cannot open the app until one is set. This is a
  device-side measure: if a phone may be in the wrong hands, sign its session out (above) — that is enforced by the server.
- Suspected credential leak: rotate the key, deactivate the affected users in Users & roles, review `Audit log`.

### 3.9 "Too many requests" for everybody, or the same address for all users
The API does not see the users' own addresses, only the address of a proxy or container (Account → Signed-in devices → Last address:
`172.…`, `192.168.…` or `10.…`). All users then share one sign-in limit, and one of them, or a stranger, can use it up for everybody.
1. `docker compose exec api printenv ForwardedHeaders__KnownNetworks` has to list the network of the container that sends the
   requests (`docker network inspect <network>` shows it). It comes from `docker-compose.yml`, `TRUSTED_PROXY_NETWORKS` in `.env` or
   `docker-compose.override.yml`; `docker compose up -d --no-deps api` applies a change.
2. The proxy in front has to send `X-Forwarded-For` with the address of the user as the last entry (Caddy does by itself). When Caddy
   itself only sees a `172.…` address, Docker hides the callers from it: that is a setting of Docker or of the proxy container.
3. From outside, without signing in: an API answer over https carries `Strict-Transport-Security` only when the API believes the proxy
   (`curl -sI https://<site>/api/v1/companies`).

### 3.10 An upload fails with "Read-only file system" or "No space left on device"
The containers can write to their volumes and to temporary folders in memory only (`docs/DEPLOYMENT.md` §7). The API keeps files
larger than 64 KB in `/tmp` while they come in, and removes them when the request ends.
1. `docker compose exec api df -h /tmp /data/attachments` shows how full both are. `/tmp` full: many large uploads at the same moment;
   try again, or restart the API, which empties it. The volume full: the disk of the server is full (`df -h`, `docker system df`).
2. "Read-only file system" for `/tmp`: the container runs without its temporary folder, for example because of a changed
   `docker-compose.override.yml`. `docker compose config api` shows what applies; `docker compose up -d --no-deps api` applies a correction.

## 4. Logs
On the VPS Docker keeps at most 5 files of 20 MB per container (`docker-compose.yml`): `docker compose logs --tail 200 api`.

One line per request: method, route template (not the raw path — ids and query strings are not logged), status and
duration, inside the `CorrelationId` scope; the same id is returned in `X-Correlation-Id`, in every error response
(`correlationId`), and shown in the web app as "Reference: …" on server errors, so a support report can be traced. Requests slower than `Monitoring__SlowRequestMs` (2000) are warnings.
`Logging__Format=json` writes one JSON object per line for a log collector. Passwords, tokens and request bodies are never
logged.

## 5. Routine
| When | What |
|---|---|
| Nightly | `scripts/backup.sh` (with `RAJEX_STORAGE_PATH`; the `backup` service does it), copy the set off the server (the service does this too, once a Google Drive is connected) |
| Weekly | `scripts/backup-drill.sh` (the `backup` service does it); look at Administration → System health: backup Healthy, drill not older than a week, last copy outside the server not older than a day |
| Monthly | Review alerts and failed e-mails; check disk growth; apply OS and image updates |
| Twice a year | Download a copy from Google Drive and open it on another computer with the passphrase you have written down (§3.6c) |
| Before each release | Backup, apply migrations, deploy, check `/health/ready`, smoke test; keep the previous image tag |
