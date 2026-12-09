# RAJEX ERP — deployment

One Linux server per environment (staging, production) running Docker Engine with the Compose plugin. Everything an
environment needs is in `deploy/`; secrets live only in its environment file on the server. Nothing in this repository
deploys anywhere by itself: a person runs `scripts/deploy.sh` on the server (or a pipeline they set up does), and
production changes need approval first.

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

## 6. Not covered here (decisions for the hosting choice)
- A managed secret store (the env file is the hand-over point), a container registry, and CI-driven deployment to real
  servers: they need accounts and credentials that only the owner can provide.
- High availability (several API instances behind a load balancer work — notification processing is coordinated by a
  database lock and attachments need shared storage — but a single-server Compose stack has no failover), managed
  PostgreSQL with point-in-time recovery, and off-site backup copying.
- Zero-downtime upgrades: containers are replaced in place, so expect a few seconds of unavailability per deployment.
