# Vornlo — deployment

One Linux server per environment (staging, production) running Docker Engine with the Compose plugin. Everything an
environment needs is in `deploy/`; secrets live only in its environment file on the server. A person runs
`scripts/deploy.sh` on the server (or a pipeline they set up does), and production changes need approval first. The VPS
behind vornloerp.com is different: it runs the root `docker-compose.yml` and is updated from GitHub — see §7.

```
                    ┌──────────── server (one per environment) ─────────────┐
internet ─443/80──► │ proxy (Caddy, TLS) ─► web (Next.js) ─► api (ASP.NET) ─► db (PostgreSQL 16)
                    │                    └► api /health/ready                 ▲
                    │ backup sidecar: nightly backup set + weekly restore drill ┘ → RAJEX_BACKUP_DIR
                    └────────────────────────────────────────────────────────┘
```

## 1. Server preparation (once per environment)
1. A Linux host (2 vCPU / 4 GB RAM / 40 GB disk is enough to start) with Docker Engine 24+ and Compose v2.
2. DNS: an A/AAAA record for the environment's host name pointing at the server; ports 80 and 443 open (port 80 is needed
   for automatic certificates). Close every other inbound port except SSH.
3. Clone the repository (or copy `deploy/` and `scripts/`) to e.g. `/srv/rajex`, then:
   ```bash
   cp deploy/env/production.env.example deploy/env/production.env   # or staging
   chmod 600 deploy/env/production.env
   ```
   Fill in every value. Generate secrets with `openssl rand -base64 48`. Set `BOOTSTRAP_ADMIN_*` for the first deployment
   only and remove them afterwards. `RAJEX_TLS` is an e-mail address for automatic certificates (Let's Encrypt);
   `internal` (private CA) is refused for production.
4. Create the backup folder named in `RAJEX_BACKUP_DIR` on a disk with room for 30 days of sets. The sets are not encrypted,
   and they are lost with the server: connect a Google Drive that gets an encrypted copy of each (§7, "A copy in Google
   Drive"), or arrange another way to copy them, encrypted, off the server.

## 2. Build the images
```bash
scripts/build-images.sh 2026.12.1                       # rajex-api, rajex-web, rajex-backup :2026.12.1
RAJEX_REGISTRY=registry.example.com/rajex/ scripts/build-images.sh 2026.12.1 --push   # with a registry
```
Use one version tag per release (never `latest`), built from a committed state; the git commit is recorded in each image.
Behind a TLS-inspecting proxy, `RAJEX_BUILD_CA=<CA bundle>` makes it available to the download steps only.

## 3. Deploy
```bash
scripts/deploy.sh staging 2026.12.1
```
What it does, in order — it stops at the first failure:
1. **Preflight**: environment file present and complete, no `change-me` values, key and password lengths, images present
   (or pulled from `RAJEX_REGISTRY`), Compose configuration valid. A failure here changes nothing.
2. **Backup**: a backup set of the current database and attachments, written to `RAJEX_BACKUP_DIR/sets` (skipped only for
   the first deployment into an empty database). A failed backup stops the deployment.
3. **Migrations** by a one-shot container of the new version (`--migrate-only`). The API containers themselves never
   migrate (`Database__MigrateOnStartup=false`).
4. **Start** the new containers and wait until every service reports healthy.
5. **Smoke test** through the TLS proxy: `/health/ready` is Healthy or Degraded and the sign-in page loads.

If step 4 or 5 fails, the previous version is started again and checked; the script exits with an error naming the
pre-deployment backup set. Migrations stay applied (they only add tables and columns, so the previous version runs on
them); if a release ever needs a restore, follow `docs/RUNBOOK.md` §3.6. Each attempt is appended to
`deploy/state/<environment>.history`; the version serving is in `deploy/state/<environment>.tag`.

Release routine: deploy to **staging**, run the browser tests against it
(`E2E_BASE_URL=https://<staging host> npm run e2e` with a staging test account), check the release notes, get approval,
then deploy the same tag to **production**.

## 4. What the stack enforces
| Area | How |
|---|---|
| TLS | Caddy terminates HTTPS with automatic certificates and HSTS; HTTP redirects to HTTPS. Only the proxy publishes ports |
| Containers | Read-only root filesystems, all Linux capabilities dropped (the proxy keeps only the one to bind ports 80/443), `no-new-privileges`, non-root users for api (1654), web (1000) and backup (999); writable paths are the data volumes and in-memory `/tmp` |
| Network | One private network; the database is not reachable from outside. The API trusts `X-Forwarded-*` only from that network (`ForwardedHeaders__KnownNetworks`), so client IPs in the audit log and rate limits cannot be spoofed |
| Health | Docker health checks on every service; `depends_on` waits for health; `restart: unless-stopped` |
| Logs | JSON lines, rotated (5 × 20 MB per container); `docker compose -p rajex-<env> logs api` |
| Monitoring | `/health/ready` is reachable through the proxy for an uptime monitor; `/metrics` only inside the network (set `METRICS_TOKEN` and scrape `api:8080/metrics` from a container on it) — see `docs/RUNBOOK.md` |
| Backups | The backup sidecar writes a set nightly (`BACKUP_AT_UTC`, default 20:30 UTC = 02:00 IST), keeps `BACKUP_KEEP_DAYS`, runs a restore drill weekly into a scratch database and reports unhealthy when the last backup is older than 26 hours. A Google Drive that is connected (§7) gets an encrypted copy of every set. On demand: `docker compose -p rajex-<env> -f deploy/compose.yml --env-file deploy/env/<env>.env exec backup /opt/rajex/run.sh backup-now` (or `drill-now`) |

## 5. Tests of the deployment itself
- `scripts/tests/deploy-test.sh <tag>` runs a throwaway environment on the local Docker: preflight refusals, first
  deployment, sign-in and data through the TLS proxy, upgrade with a backup set, a deliberately broken release that must
  be rolled back automatically with data intact, the restore drill inside the stack, and the hardening checks (30 checks).
  CI runs it on every push (`deploy` job).
- The full browser suite has been run against the containerised stack over HTTPS
  (`E2E_BASE_URL=https://… E2E_IGNORE_HTTPS_ERRORS=1` for a private test certificate).

- `scripts/tests/vps-deploy-test.sh <tag>` does the same for §7: it runs the script of `deploy-vps.yml` against a throwaway
  checkout and stack, with the protection of the containers, the nightly backup service, its copies outside the server, a broken
  backup version, a restore, and a new server that starts from such a copy (same CI job). Versions that do not fit the database, do
  not start, or lose their connection in the middle have to leave the site as it was.
- `scripts/tests/offsite-copy-test.sh <database>` tests the copies themselves, and `node --test
  scripts/tests/google-script-test.mjs` the script on Google's side (CI job "e2e"). Google is a stand-in in all of these
  tests: it runs the real script with an imitation of the Google services.

## 6. Not covered here (decisions for the hosting choice)
- A managed secret store (the env file is the hand-over point), a container registry, and CI-driven deployment to real
  servers: they need accounts and credentials that only the owner can provide.
- High availability (several API instances behind a load balancer work — notification processing is coordinated by a
  database lock and attachments need shared storage — but a single-server Compose stack has no failover), and managed
  PostgreSQL with point-in-time recovery.
- Zero-downtime upgrades: containers are replaced in place, so expect a few seconds of unavailability per deployment.

## 7. The VPS behind vornloerp.com
One server, shared with other applications, runs the root `docker-compose.yml` from the checkout `/opt/pro-erp` (project
`pro-erp`). `.github/workflows/deploy-vps.yml` updates it over SSH after CI passed on `main`, or by hand (Actions → Deploy →
`auto`, `web`, `api`, `both` or `backup`). It rebuilds what changed since the last deployment **that worked**, and what does not
work at the moment. `.env` and `docker-compose.override.yml` on the server are never touched.

**The steps of a deployment** — a version that does not work is not left on the server:
1. **Does it fit the database?** It has to know every migration that the database has. If one is missing, because it was renamed or
   removed or because the version is older, the deployment stops here. A migration that was deployed keeps its file and its name.
2. **Build** the web server and the API. This takes minutes, and the site goes on meanwhile.
3. **Copy of the database** in `/opt/pro-erp-predeploy-backups/` (the newest ten are kept), and a check that it can be read.
4. **Migrations** by a one-shot container of the new version, while the version before goes on. If they fail, it is not replaced.
5. **Replace** the API and wait until it is healthy, then replace the web server.
6. **Check** on the server that the sign-in page loads and that the sign-in service answers behind it, then the same and the home
   page from outside, at `https://vornloerp.com`. Only then does the deployment count as successful.

If step 5 or the check on the server fails, the version before is started again by itself and checked in the same way. What step 4 has
changed in the database stays, as in the stack above. Every failure ends with a failed run on GitHub, whose log says what happened:
`docs/RUNBOOK.md` §3.7. Two deployments never run at the same time, also when the connection to the first one broke: it goes back to the
version before, and the second one waits for it.

**Settings** — `.env` on the server. The API gets only those that `docker-compose.yml` names under `api: environment:`; a new one has to
be added there too (the test of the deployment compares that list with `deploy/compose.yml`). E-mail, an AI service and the other
optional services are off until their settings are there: `docs/OPS_ACTIVATION_CHECKLIST.md`.

**Addresses of the users** — the shared Caddy writes the address of each user into `X-Forwarded-For`, the web container hands it
on, and the API believes it because it comes from one of Docker's private networks. The sign-in limit then counts every address
by itself, and the audit log and the device list record it.
- **The site's port has to stay closed** to everybody but Caddy, as it is (`WEB_PORT` in `.env`; `docker compose port web 3000`
  names a `127.0.0.1` address): the web container does not check the header, so whoever reaches the port directly can claim any
  address. Set `TRUSTED_PROXY_NETWORKS=` (empty) in `.env` when it is ever opened without a proxy in front.
- **To check**: sign in and look at Account → Signed-in devices → Last address. It has to be your own public address. An address
  that starts with `172.`, `192.168.` or `10.` belongs to a container: `docs/RUNBOOK.md` §3.9.
- API answers over https now also tell the browser to use https only for this name, for 30 days (`Strict-Transport-Security`).

**Protection of the containers** — web, api and backup run as ordinary users, without any of the special rights of Linux, and
cannot gain some. Their file systems are read-only, so nobody who breaks into one can change the program or leave something behind
in it. They write to their volumes (attachments, backup sets) and to small temporary folders in memory only: `/tmp` (api 256 MB, web
64 MB) and the pictures the web server has prepared (64 MB), which are empty again after every restart. A change made by hand inside
a container is therefore refused: it has to come from GitHub, or for a setting from `.env` or `docker-compose.override.yml`. The
database container is the PostgreSQL image as it is, and publishes no port.

**Logs** — Docker keeps 5 files of 20 MB for each of the containers web, api and db (backup: 3 of 10 MB) and drops the oldest.
The deployment replaces web and api. It never touches the database container, which gets its limit when somebody replaces it at a
quiet moment, with a few seconds without database and no change to the data: `docker compose up -d --no-deps db`.

**Nightly backup** — the `backup` service (`deploy/backup/`, the same as in the stack above):
| | |
|---|---|
| What | Database, attachments and the key ring that protects two-factor secrets, as one checked set |
| When | Every night at 20:30 UTC (02:00 in India); a missed night is made up for when the server is back |
| Where | `/opt/pro-erp-backups/nightly/sets/rajex_<UTC time>/`, readable for user 999 and root only; and encrypted in your Google Drive, once it is connected (below) |
| Kept | 30 days. Sets are removed only after a new one was made |
| Restore drill | Once a week, in the night from Sunday to Monday: restores a fresh set into a scratch database and folder, compares row counts, ledger totals, triggers and file hashes, and removes the copy. The report is `/opt/pro-erp-backups/nightly/drills/last-drill.log` |
| Disk | No backup when it could leave less than 2 GB free: the database and the other applications need that space |
| Shown in | Administration → System health: Healthy, or Stale when the last backup is older than 26 hours, the last restore drill older than 9 days, or the last copy outside the server older than 50 hours |
| Warning | A notification in the app (🔔) to everyone who may open System health, when one of these is Stale or the app cannot see it; not in the first 2 hours after the app starts, and again after a week while it lasts. What to do: `docs/RUNBOOK.md` §3.6b |

The deployment sets the service up after the site has been checked: it builds the new version, makes a backup with it, and only
then replaces the running one; it also runs a restore drill. If any of that fails, the deployment is reported as failed, the
site keeps running, and the next deployment repeats this part. Times, retention and the disk limit can be changed in `.env`
(`.env.example`, "Nightly backup service"), then `docker compose --profile backup up -d backup`.

**A copy in Google Drive** — the sets are on the same server as the database. They help against mistakes, a bad release and a
damaged database, not against the loss of the server. For that the service can put an encrypted copy of every set into your own
Google Drive. A small script in your Google account receives it. It may touch only the files it has made itself, and neither
Google nor anybody who gets into the account can open a copy. Until this is set up, System health says "Not configured". Once:
1. Sign in to the Google account that shall keep the copies, open <https://script.google.com>, choose **New project** and name it
   `Vornlo backup copies`.
2. **Project Settings** (⚙): tick **Show "appsscript.json" manifest file in editor**.
3. **Editor** (`< >`): replace all of `Code.gs` and all of `appsscript.json` with the files of the same name in
   `deploy/backup/google-drive/`, and save both.
4. **Deploy → New deployment → ⚙ Web app**, execute as **Me**, who has access **Anyone**, then **Deploy** and **Authorize access**.
   Google may say that it has not verified this app; it is your own script: **Advanced → Go to Vornlo backup copies**. Allow it to
   use the files it makes (tick the box, if there is one).
5. Copy the **web app URL**, which ends in `/exec`. Opened in a browser it shows `{"ok":true,"service":"vornlo-backup-copies","copies":0}`.
   Keep it to yourself: whoever knows it can put files into that folder, but neither read nor change the copies.
6. On the server:
   ```bash
   cd /opt/pro-erp && docker compose --profile backup exec backup /opt/rajex/offsite.sh setup
   ```
   It asks for the URL, shows a passphrase, asks for it again and sends the first copy. **Write the passphrase down, on paper or
   in a password manager.** Nobody can open the copies without it, and when they are needed this server is gone. If something goes
   wrong it says what, and nothing is changed.

| | |
|---|---|
| In Google Drive | Folder `Vornlo backup copies`: one file `rajex_<UTC time>.<check>.tar.gpg` for each copy, a larger one in parts of 4 MB (`….001-of-007`). The folder can be renamed and moved |
| Encryption | AES-256 (`gpg`), with a random passphrase of 25 characters that Google never gets. Every copy is opened again and compared before it is sent |
| Kept there | Every copy of the last 35 days, and for a year the first one of each month; never fewer than the newest 35. The others go to the trash, which Google empties after 30 days |
| It fails | It is tried again every 30 minutes; after 50 hours without a copy the app warns: `docs/RUNBOOK.md` §3.6b |
| The server is lost | `docs/RUNBOOK.md` §3.6c |

Later, with `docker compose --profile backup exec backup` in front as in step 6:
- `cat /backups/offsite/passphrase` shows the passphrase again, as long as the server is there.
- `/opt/rajex/offsite.sh setup` with another URL changes to that one. The passphrase stays the same.
- `/opt/rajex/offsite.sh off` ends the copies. Those in Google Drive stay.
- A new passphrase, because somebody else knows the old one: `offsite.sh off`, `rm /backups/offsite/passphrase`, `offsite.sh
  setup`. The copies made before still open with the old one only.
- When `Code.gs` changes: paste the new one, then **Deploy → Manage deployments → ✎ → Version: New version**. The URL stays.
- Another server (the stack above, a test server) needs a script project of its own: the rules for old copies count per project.
