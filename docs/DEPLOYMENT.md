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
4. Create the backup folder named in `RAJEX_BACKUP_DIR` on a disk with room for 30 days of sets, and arrange copying it off
   the server (another region or provider). Backup sets are not encrypted: encrypt them in the off-site copy.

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
| Backups | The backup sidecar writes a set nightly (`BACKUP_AT_UTC`, default 20:30 UTC = 02:00 IST), keeps `BACKUP_KEEP_DAYS`, runs a restore drill weekly into a scratch database and reports unhealthy when the last backup is older than 26 hours. On demand: `docker compose -p rajex-<env> -f deploy/compose.yml --env-file deploy/env/<env>.env exec backup /opt/rajex/run.sh backup-now` (or `drill-now`) |

## 5. Tests of the deployment itself
- `scripts/tests/deploy-test.sh <tag>` runs a throwaway environment on the local Docker: preflight refusals, first
  deployment, sign-in and data through the TLS proxy, upgrade with a backup set, a deliberately broken release that must
  be rolled back automatically with data intact, the restore drill inside the stack, and the hardening checks (29 checks).
  CI runs it on every push (`deploy` job).
- The full browser suite has been run against the containerised stack over HTTPS
  (`E2E_BASE_URL=https://… E2E_IGNORE_HTTPS_ERRORS=1` for a private test certificate).

- `scripts/tests/vps-deploy-test.sh <tag>` does the same for §7: it runs the script of `deploy-vps.yml` against a throwaway
  checkout and stack, with the nightly backup service, a broken backup version and a restore (same CI job).

## 6. Not covered here (decisions for the hosting choice)
- A managed secret store (the env file is the hand-over point), a container registry, and CI-driven deployment to real
  servers: they need accounts and credentials that only the owner can provide.
- High availability (several API instances behind a load balancer work — notification processing is coordinated by a
  database lock and attachments need shared storage — but a single-server Compose stack has no failover), managed
  PostgreSQL with point-in-time recovery, and off-site backup copying.
- Zero-downtime upgrades: containers are replaced in place, so expect a few seconds of unavailability per deployment.

## 7. The VPS behind vornloerp.com
One server, shared with other applications, runs the root `docker-compose.yml` from the checkout `/opt/pro-erp` (project
`pro-erp`). `.github/workflows/deploy-vps.yml` updates it over SSH after CI passed on `main`, or by hand (Actions → Deploy →
`auto`, `web`, `api`, `both` or `backup`). It rebuilds only what changed since the last deployment **that worked**, takes and
checks a database dump before the API is rebuilt (`/opt/pro-erp-predeploy-backups/`, the newest ten), and checks the live
pages. `.env` and `docker-compose.override.yml` on the server are never touched.

**Addresses of the users** — the shared Caddy writes the address of each user into `X-Forwarded-For`, the web container hands it
on, and the API believes it because it comes from one of Docker's private networks. The sign-in limit then counts every address
by itself, and the audit log and the device list record it.
- **The site's port has to stay closed** to everybody but Caddy, as it is (`WEB_PORT` in `.env`; `docker compose port web 3000`
  names a `127.0.0.1` address): the web container does not check the header, so whoever reaches the port directly can claim any
  address. Set `TRUSTED_PROXY_NETWORKS=` (empty) in `.env` when it is ever opened without a proxy in front.
- **To check**: sign in and look at Account → Signed-in devices → Last address. It has to be your own public address. An address
  that starts with `172.`, `192.168.` or `10.` belongs to a container: `docs/RUNBOOK.md` §3.9.
- API answers over https now also tell the browser to use https only for this name, for 30 days (`Strict-Transport-Security`).

**Logs** — Docker keeps 5 files of 20 MB for each of the containers web, api and db (backup: 3 of 10 MB) and drops the oldest.
The deployment replaces web and api. It never touches the database container, which gets its limit when somebody replaces it at a
quiet moment, with a few seconds without database and no change to the data: `docker compose up -d --no-deps db`.

**Nightly backup** — the `backup` service (`deploy/backup/`, the same as in the stack above):
| | |
|---|---|
| What | Database, attachments and the key ring that protects two-factor secrets, as one checked set |
| When | Every night at 20:30 UTC (02:00 in India); a missed night is made up for when the server is back |
| Where | `/opt/pro-erp-backups/nightly/sets/rajex_<UTC time>/`, readable for user 999 and root only |
| Kept | 30 days. Sets are removed only after a new one was made |
| Restore drill | Once a week, in the night from Sunday to Monday: restores a fresh set into a scratch database and folder, compares row counts, ledger totals, triggers and file hashes, and removes the copy. The report is `/opt/pro-erp-backups/nightly/drills/last-drill.log` |
| Disk | No backup when it could leave less than 2 GB free: the database and the other applications need that space |
| Shown in | Administration → System health: Healthy, or Stale when the last backup is older than 26 hours or the last restore drill older than 9 days |
| Warning | A notification in the app (🔔) to everyone who may open System health, when one of the two is Stale or the app cannot see it; not in the first 2 hours after the app starts, and again after a week while it lasts. What to do: `docs/RUNBOOK.md` §3.6b |

The deployment sets the service up after the site has been checked: it builds the new version, makes a backup with it, and only
then replaces the running one; it also runs a restore drill. If any of that fails, the deployment is reported as failed, the
site keeps running, and the next deployment repeats this part. Times, retention and the disk limit can be changed in `.env`
(`.env.example`, "Nightly backup service"), then `docker compose --profile backup up -d backup`.

**These sets are on the same server as the database.** They help against mistakes, a bad release and a damaged database, not
against the loss of the server. A copy somewhere else, encrypted, still has to be arranged.
