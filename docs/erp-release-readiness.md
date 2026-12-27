# VORNLO ERP — Production Release Readiness & Hardening Assessment

**Target Branch / Commit:** `dev/erp-master-build` at `bf2336f` (post PR #14/#15/#16; 64 EF Core migrations)  
**Assessment Status:** **NO-GO (Pending CI on `main`, Hardening Remediation, Staging UAT & Owner Sign-Off)**  
**Execution Policy:** Read-only assessment; **no deployment, git push, or production mutation was performed.**  
**Source Evidence Inspected (Read-Only):**
- `.github/workflows/ci.yml`, `.github/workflows/deploy-vps.yml`
- `docker-compose.yml`, `deploy/compose.yml`, `deploy/Caddyfile`, `deploy/backup/run.sh`, `deploy/env/production.env.example`, `.env.example`
- `scripts/deploy.sh`, `scripts/preflight-v1.sh`, `scripts/backup.sh`
- `backend/src/Rajex.Api/Program.cs`, `Infrastructure/Middleware.cs`, `Infrastructure/Monitoring.cs`, `Controllers/SystemController.cs`
- `frontend/src/lib/auth.tsx`, `frontend/src/lib/api.ts`, `frontend/next.config.ts`
- `docs/DEPLOYMENT.md`, `docs/RELEASE_CHECKLIST.md`, `docs/RUNBOOK.md`, `docs/ENTERPRISE_UPGRADE.md`, `docs/phase9/security.md`

---

## 1. Production Architecture & CI-Gated Deployment Pipeline

### 1.1 Current Hostinger VPS Production Topology (Multi-App Coexistence)

Production runs on a Hostinger KVM 1 VPS at `/opt/pro-erp` serving `https://vornloerp.com` behind an existing shared Caddy reverse proxy (`deploy-caddy-1`) that **also serves DineCorePOS and Connectmee**.

```mermaid
flowchart LR
    Inet["Internet (HTTPS 443 / HTTP 80)"] --> Caddy["Shared Caddy\ndeploy-caddy-1\n(TLS + Routing)"]
    Caddy -->|DineCorePOS host| DCP["DineCorePOS\n(UNTOUCHED)"]
    Caddy -->|Connectmee host| CM["Connectmee\n(UNTOUCHED)"]
    Caddy -->|vornloerp.com| Web["pro-erp web\nNext.js 15 standalone (:3000)\nRewrites /api/* -> api:8080"]
    Web -->|/api/*| Api["pro-erp api\nASP.NET Core 8 (:8080)\n/health/live, /health/ready, /metrics"]
    Api --> DB["pro-erp db\nPostgreSQL 16 (pgdata)"]
    Api --> Files["Attachment & DP Keys Volume\n/data/attachments (files)"]
    GH["GitHub Actions\nci.yml -> deploy-vps.yml"] -->|SSH + Pre-Deploy pg_dump\nSequential web/api rebuild| Web
    GH -->|No --remove-orphans\nNo db/caddy/other apps touched| Api
```

**Hard Coexistence Guardrails Enforced in `.github/workflows/deploy-vps.yml`:**
- Never touches `db`, `deploy-caddy-1`, `DineCorePOS`, or `Connectmee`.
- Never runs `scripts/deploy.sh` or starts `deploy/compose.yml`'s `proxy` service on this VPS (which would collide on host ports `80`/`443` owned by `deploy-caddy-1`).
- Never passes `--remove-orphans` or `down -v`.
- Builds `web` and `api` **sequentially** via `docker compose build <svc>` and recreates with `docker compose up -d --no-deps <svc>` to stay within KVM 1 RAM limits.
- Leaves untracked host `.env` and `docker-compose.override.yml` intact; aborts immediately if any tracked git file has local edits.

### 1.2 CI-Gated Promotion Pipeline (`.github/workflows/ci.yml` → `deploy-vps.yml`)

1. **Gate 1 — Continuous Integration (`ci.yml` on every push & PR):**
   - `backend`: `dotnet build -warnaserror`, full PostgreSQL 16 unit + integration test suite, `dotnet list package --vulnerable --include-transitive`.
   - `frontend`: `npm ci`, `npm run lint`, `npm run typecheck`, `npm run build`, `npm audit --omit=dev --audit-level=high`.
   - `mobile`: `flutter pub get`, `flutter analyze`, `flutter test`.
   - `e2e` (`ubuntu-24.04` + `postgres:16-alpine`): Release API + production Next.js server, `npm run e2e` (46 Playwright specs), `flutter test test/live`, and `scripts/tests/backup-scripts-test.sh` (28 checks).
   - `deploy`: `scripts/build-images.sh` + `scripts/tests/deploy-test.sh` (29 checks: preflight refusals, first deploy, upgrade with backup, automatic rollback of broken release, restore drill, container hardening).
2. **Gate 2 — VPS Auto-Deploy (`deploy-vps.yml`):**
   - Triggers **only** when `CI` completes with `conclusion == 'success'` on a `push` to `main` (or manual `workflow_dispatch` with `target: auto|web|api|both`).
   - Serialized via `concurrency: { group: deploy-vornlo-vps, cancel-in-progress: false }`.
   - Pins exact CI-verified commit (`DEPLOY_SHA`) and verifies ancestry on `origin/main` (`git merge-base --is-ancestor`).
   - Detects changed paths (`frontend/`, `backend/`, `docker-compose.yml`) so backend/migrations rebuild only when needed, and rebuilds what does not work at the moment.
   - Since 2026-12-27 refuses a version that does not know every migration of the database, or that is older than the one that runs (`docs/DEPLOYMENT.md` §7).
   - Wraps the entire remote SSH script in `{ ... }` with `< /dev/null` on `docker compose exec` and checks for sentinel `"==> Deploy script completed."` (preventing the 2026-12-19 stdin-swallow incident documented in `docs/ENTERPRISE_UPGRADE.md:272-276`).
   - **G1 Health Wait:** Waits up to 3 minutes for the `api` container healthcheck (`GET /health/ready`) to return `healthy` — confirming zero pending EF Core migrations — before declaring success; otherwise prints the API logs, puts back the version before by itself (since 2026-12-27) and exits `1`.
   - Confirms on the server and then at `https://vornloerp.com` that the sign-in page loads (`200`) and that the sign-in service answers behind it (`GET /api/v1/auth/me` → `401` without a session; since 2026-12-27).

---

## 2. Migration & Rollback Verification Strategy

### 2.1 Migration Posture (`bf2336f`)
- **Total Migrations:** **64 EF Core migrations** (`20261204081718_InitialSchema` through `20261220113505_P2MaintenanceCostJournal`), enforcing **124 PostgreSQL integrity triggers** (`ledger_integrity`).
- **Additive & Reversible Policy:** All Phase 3–6, G2–G6, and P2.1–P2.18 migrations are additive (new tables, nullable columns, indexes, check constraints, and guard triggers) and recorded as verified `up → down → up` with zero pending model changes on throwaway PostgreSQL 16 databases (`docs/ENTERPRISE_UPGRADE.md`).
- **Pending-Migration Runtime Guard:** `MigrationsHealthCheck` (`Monitoring.cs:111-127`) returns `Unhealthy` (`HTTP 503` on `/health/ready`) whenever `GetPendingMigrationsAsync()` is non-empty, preventing unmigrated API containers from passing health checks.

### 2.2 Pre-Migration Backup & Verification Gate
- **In `deploy-vps.yml` (Active VPS Pipeline):** After building and before the migrations (a one-shot `--migrate-only` container of the new version since 2026-12-27, while the previous one goes on), the script:
  1. Creates `${APP_DIR}-predeploy-backups` (`chmod 700`).
  2. Streams `pg_dump -U "$POSTGRES_USER" -d "$POSTGRES_DB" --format=custom` into `predeploy_<UTC>_<PREV_SHA>.dump.partial`.
  3. Validates archive readability via `pg_restore --list` and asserts non-empty file size (`-s`).
  4. Atomically renames to `.dump` (`chmod 600`) and prunes sets older than the newest 10.
  5. **Aborts before any migration or replacement if dump or `pg_restore --list` fails.** A version that does not know a migration of the database is refused before that.
- **In `scripts/backup.sh` + `scripts/restore.sh` + `scripts/verify-restore.sh` (Hardened Toolchain):**
  - Exports a single `REPEATABLE READ READ ONLY` PostgreSQL snapshot (`pg_export_snapshot()`) so `database.dump` and `manifest.txt` (exact per-table row counts, per-company posted debit/credit totals, trigger list, last migration ID) represent the exact same point in time, bundled with `files.tar.gz` (attachments + `.dataprotection-keys`) and `SHA256SUMS`.

### 2.3 Rollback Procedures (Two-Tier)

| Failure Scenario | Procedure | Data Impact & Verification |
|---|---|---|
| **Tier 1: Web or API regression after additive migrations succeeded** | On VPS (`/opt/pro-erp`):<br>1. `docker tag pro-erp-web:prev-backup pro-erp-web` (and/or `pro-erp-api:prev-backup pro-erp-api`).<br>2. `docker compose up -d --no-deps web` (and/or `api`).<br>3. Verify `curl -fsSI https://vornloerp.com/login` and API health. | **Zero data loss.** Additive tables/columns are ignored by the prior build. *(Note: `scripts/deploy.sh`, and since 2026-12-27 `deploy-vps.yml` too, do Tier 1 by themselves when the new version does not work.)* |
| **Tier 2: Partial / failed migration or schema rollback required** | 1. Stop `api` container (`docker compose stop api`).<br>2. **Preferred (zero-overwrite):** Restore the pre-deploy dump into a *new* database: a backup set per `docs/RUNBOOK.md` §3.6, on the VPS the dump that the deployment names per §3.7. Never into the existing database: tables that the newer version added would stay, and its migrations would fail on them.<br>3. Retag `pro-erp-api:prev-backup` and start `api`; verify `/health/ready`, sign-in, and Trial Balance. | Restores database to exact pre-deploy snapshot. Any transactions committed after the backup timestamp must be re-entered; communicate recovery point to users. |

---

## 3. Environment & Secrets Checklist (No Secrets Exposed)

> All secret values live strictly outside Git (GitHub Actions Secrets or `chmod 600` server env files). Run `./scripts/preflight-v1.sh <env-file> --production` before go-live.

### 3.1 GitHub Actions Repository Secrets (for `deploy-vps.yml`)
- `VPS_HOST` *(Required)* — Production VPS IP/hostname
- `VPS_USER` *(Required)* — Non-root deploy SSH user (with Docker group access)
- `VPS_SSH_KEY` *(Required)* — Dedicated Ed25519 deploy private key (cleaned up in `if: always()`)
- `VPS_PORT` *(Optional, default `22`)* — SSH port
- `VPS_APP_DIR` *(Optional, default `/opt/pro-erp`)* — ERP Compose directory on VPS

### 3.2 Server Runtime Environment Variables & Validation Rules

| Category | Variable(s) | Required? | Validation / Hardening Requirement |
|---|---|---|---|
| **Core Secrets** | `POSTGRES_PASSWORD`, `JWT_SIGNING_KEY` | **Required** | `POSTGRES_PASSWORD` ≥ 16 chars; `JWT_SIGNING_KEY` ≥ 32 bytes (`openssl rand -base64 48`, enforced at startup by `Program.cs:25-31`); zero `change-me` strings; file permissions `600`. |
| **Bootstrap Admin** | `BOOTSTRAP_ADMIN_EMAIL`, `BOOTSTRAP_ADMIN_PASSWORD` | First start only | Must pass `PasswordService.EnsureStrong` (10–128 chars, ≥3 classes). **Remove both from `.env` immediately after initial bootstrap and rotate password on first login.** |
| **Persistent Volumes** | `Storage__LocalPath` (`/data/attachments`), `DataProtection__KeysPath` (`/data/attachments/.dataprotection-keys`) | **Required** | Must reside on persistent volume backed up with DB. Missing `DataProtection__KeysPath` outside Dev/Test disables 2FA (`503 two_factor.unavailable`). Keys written `0640` group `1654` (`BackupReadableKeyRepository`). |
| **Reverse Proxy & IPs** | `ForwardedHeaders__KnownNetworks`, `ForwardedHeaders__ForwardLimit` | **Required behind Caddy** | Must include the Docker subnet of the container that sends the requests to the API. Both Compose files set it (see **`SEC-2`** below). |
| **Domain & TLS** | `RAJEX_DOMAIN`, `RAJEX_TLS`, `Notifications__AppBaseUrl` | **Required** | `RAJEX_TLS` must be ACME email in production (`internal` refused by `preflight-v1.sh`); `Notifications__AppBaseUrl` (`https://vornloerp.com`) required for clickable password-reset & notification email links. |
| **API Safety Flags** | `ASPNETCORE_ENVIRONMENT=Production`, `Swagger__Enabled=false`, `Logging__Format=json`, `Database__MigrateOnStartup` | **Required** | Keep Swagger off in production; enable JSON console logging; prefer `Database__MigrateOnStartup=false` with one-shot `--migrate-only` container (see **`SEC-1`**). |
| **Monitoring & Backup** | `Monitoring__MetricsToken`, `Backup__StatusFile`, `Backup__DrillStatusFile`, `Backup__OffsiteStatusFile`, `RAJEX_BACKUP_DIR` | Recommended | `MetricsToken` enables Bearer-authenticated `/metrics` (404 when unset; keep internal to Docker network). Mount backup status files read-only for System Health (see **`SEC-5`**). |
| **SMTP Relay (Optional)** | `Email__Smtp__Host`, `Port` (587), `From`, `FromName` (`Vornlo`), `Username`, `Password` | Optional | If `Host` is set, `From` is mandatory (API refuses startup otherwise). Unset = password reset & payslip emails remain queued (`Pending`), honestly reported in UI. |
| **Mobile Policy (Optional)** | `Mobile__MinimumAppVersion`, `RequireAppLock` (`true`), `AppLockMinutes` (`5`), `AllowScreenshots` (`false`) | Optional | Enforced on mobile login/refresh (`426 app.update_required` for older apps). |
| **Demo Intake (Optional)** | `NEXT_PUBLIC_DEMO_API_URL`, `NEXT_PUBLIC_DEMO_EMAIL` | Optional | Build-time Next.js vars (default fallback: `mailto:sales@vornloerp.com`; see `NEXT-PUB-1`). |

---

## 4. Outstanding Defects & Security Hardening Backlog

Every item below was directly verified in source files on `dev/erp-master-build` (`bf2336f`):

| ID | Severity | Area / Source Reference | Factual Finding & Risk | Concrete Remediation |
|---|---|---|---|---|
| **`SEC-1`** | **High** | `docker-compose.yml` (used on VPS by `deploy-vps.yml`) vs `deploy/compose.yml` | The VPS runs root `docker-compose.yml` (a local-trial file per its own header comments L1-3), **missing** key production hardening present in `deploy/compose.yml`: no `read_only: true`, no `cap_drop: [ALL]`, no `security_opt: ["no-new-privileges:true"]`, no `tmpfs`, no JSON log rotation (`max-size`/`max-file` — unbounded disk growth risk on KVM 1), no `Logging__Format: json`, no `shm_size: 256mb` on Postgres, no `backup` sidecar, `Database__MigrateOnStartup` defaults `true` (instead of isolated `--migrate-only`), and `web` publishes `"${WEB_PORT:-3000}:3000"` on `0.0.0.0` unless restricted in host `docker-compose.override.yml`. | Align VPS stack (via hardened `deploy/compose.vps.yml` or audited `docker-compose.override.yml` excluding `proxy`) to apply `read_only`, `cap_drop: [ALL]`, `no-new-privileges`, `tmpfs`, JSON log rotation, `Logging__Format=json`, `127.0.0.1` / internal-network-only `web` binding, and a scheduled backup job/sidecar. **Partly done in the repository on 2026-12-26:** the logs of web, api and db are limited (5 files of 20 MB each), and `web` listens on `127.0.0.1` unless `WEB_PORT` says otherwise (on the VPS it already did). Also in the repository since 2026-12-26, on the VPS too: web and api are `read_only`, with `cap_drop: [ALL]`, `no-new-privileges` and `tmpfs`; the backup service was already. **Still open:** `Logging__Format=json`, `shm_size`, a separate `--migrate-only` step. |
| **`SEC-2`** | **High** | `docker-compose.yml`, `Program.cs:153-169` | Root `docker-compose.yml` omits `ForwardedHeaders__KnownNetworks` and `ForwardedHeaders__ForwardLimit`. In `Program.cs:156-169`, unset `KnownNetworks` trusts **loopback only**. Behind `deploy-caddy-1` → `web` → `api`, `X-Forwarded-For` / `X-Forwarded-Proto` headers are ignored unless manually set in VPS `docker-compose.override.yml`. **Impact:** (1) All users share one proxy container IP against `auth` (20/min), `refresh` (120/min), and `password-reset` (10/hr) rate limiters (false `429` lockouts / easy DoS); (2) `audit_logs.ip_address` and `user_sessions.last_ip` record the internal Docker IP instead of real client IPs; (3) `Request.IsHttps` may evaluate false. | Inspect Docker subnet CIDR(s) shared by `deploy-caddy-1` and `pro-erp` (`docker network inspect`), set `ForwardedHeaders__KnownNetworks=<CIDR1>,<CIDR2>` and `ForwardedHeaders__ForwardLimit=2` in VPS `api` env, and verify real client IP appears in `audit_logs` and `user_sessions` (same check as `docs/RELEASE_CHECKLIST.md` row 11). **Done in the repository on 2026-12-26:** `docker-compose.yml` sets `ForwardedHeaders__KnownNetworks` to the private ranges Docker uses (`TRUSTED_PROXY_NETWORKS`), so the subnets on the VPS need not be known; the limit stays 1, because the web container passes the header of Caddy on without adding to it. Covered by `ClientAddressTests` and `scripts/tests/vps-deploy-test.sh`. **Still open:** the deployment, and a look at the address on the server. |
| **`SEC-3`** | **Medium-High** | `UserAdminService.cs:31-70,146-171`; `Permissions.cs:142-164` | **No static Segregation of Duties (SoD) conflict validation or report.** Administrators can combine conflicting permissions in custom roles (e.g. `payments.create` + `payments.approve` + `suppliers.bank`) or assign conflicting roles (`Accountant` + `Approver`) to a single user without warning or audit report. Built-in templates `Engineering` (`plm.manage` + `plm.approve`) and `HR` (`hr.attendance` + `hr.approve`) also combine maker and checker permissions. | Implement a static SoD conflict ruleset (`SOD-01`–`SOD-16` in `docs/erp-role-permission-matrix.md` §5.2), expose a read-only SoD audit report (`GET /security/sod-conflicts`), and add configurable Warn/Block enforcement in `UserAdminService.SaveRoleAsync` & `SetRolesAsync`. |
| **`SEC-4`** | **Medium** | `frontend/src/lib/auth.tsx:34-39`, `frontend/src/lib/api.ts:29-39`, `frontend/src/app/layout.tsx:28` | Root `AuthProvider` wraps every Next.js route — including public `/`, `/login`, `/forgot-password`, and `/reset-password` — and unconditionally invokes `refreshSession()` (`POST /api/v1/auth/refresh`) on mount. Every anonymous visitor triggers an HTTP `401 Unauthorized` network error in DevTools, pollutes API logs, and consumes the per-IP `refresh` rate limit (120/min — critical if combined with `SEC-2`). | Gate `refreshSession()` on mount: skip on unauthenticated public paths (`/`, `/login`, `/forgot-password`, `/reset-password`) unless a non-sensitive client hint (e.g., `sessionStorage` / lightweight flag cookie set on login and cleared on logout) indicates an active session, or expose a `204`/`200 { authenticated: false }` probe without raising 401 noise. |
| **`SEC-5`** | **Medium** | `SystemController.cs:70-87`, `deploy/compose.yml`, `docker-compose.yml`, `deploy/backup/run.sh:4,13,17` | `SystemController.Backup()` checks `Backup:StatusFile` and `Backup:DrillStatusFile` (Unix timestamps written by `deploy/backup/run.sh` to `/backups/.last-backup` and `/backups/.last-drill`), yet **neither** `deploy/compose.yml` nor root `docker-compose.yml` mounts those files read-only into `api` or sets `Backup__StatusFile` / `Backup__DrillStatusFile`. Consequently, `Administration → System Health` permanently displays `Backup: Unknown`. Additionally, root `docker-compose.yml` has no nightly scheduled backup sidecar or off-site encrypted sync (only pre-deploy DB dumps when `api` rebuilds). | Configure nightly host cron / `rajex-backup` sidecar running `scripts/backup.sh` (with `RAJEX_STORAGE_PATH` for attachments + `.dataprotection-keys`), weekly `scripts/backup-drill.sh`, encrypted off-site sync, and mount `.last-backup` & `.last-drill` read-only into `api` with `Backup__StatusFile` & `Backup__DrillStatusFile` set. **Done in the repository on 2026-12-24** (`backup` service in both compose files, started on the VPS by `deploy-vps.yml`; see `docs/DEPLOYMENT.md` §7). An encrypted copy of every set in the owner's Google Drive was built on 2026-12-26 (`deploy/backup/offsite.sh`). **Still open: the owner has to connect it on the VPS.** |
| **`RBAC-DEF-1`** | **High (Functional / Security)** | `PermissionService.cs:34`; `StockAdjustmentService.cs:138`, `StockTransferService.cs:345`, `LandedCostService.cs:128` | `PermissionService.ResolveAsync` omits `Permissions.InventoryApprove` from the `approvals` array used to compute `Actor.ApprovalLimit` / `HasUnlimitedApproval`. Any custom role granting *only* `inventory.approve` resolves `HasUnlimitedApproval=false, ApprovalLimit=null` and is permanently blocked (`403`) from approving Stock Adjustments, Transit Shortage Write-Offs, or Landed Cost vouchers. | Add `Permissions.InventoryApprove` to `approvals` in `PermissionService.cs:34` and add a dedicated integration test in `InventoryTests.cs` / `AccessControlTests.cs`. |
| **`WF-GAP-1`** | **Medium** | `WorkflowService.cs`, `Phase10Controllers.cs:213-233` | Multi-level `ApprovalWorkflow` release strategies (`Journal`, `PurchaseOrder`, `SupplierInvoice`, `SalesOrder`, `ProductionOrder`) are stored in `document_approval_records` via `/workflows/document/.../decide`, but are **not enforced as blocking preconditions** inside document `ApproveAsync` services and do not verify maker-checker or authoritative DB document amounts. | Either wire `WorkflowService.StatusAsync().AllStepsApproved` (using DB-authoritative amounts + maker-checker) into the 5 document services, or clearly label `/workflows` as advisory until enforced. **Done in the repository on 2026-12-25:** chains decide on the five document types and on purchase order amendments (`docs/erp-approval-matrix.md` §4.2; tests `ApprovalChainTests`, `approval-chain.spec.ts`). |
| **`DATA-KEY-1`** | **Low-Medium** | `Program.cs:80-88`, `docs/phase9/security.md:61-62` | ASP.NET Core Data Protection XML keys (encrypting user TOTP secrets) are persisted unencrypted at rest (`0640`, group `1654`) on `/data/attachments/.dataprotection-keys`. | Treat the `files` volume and backup sets as secrets (encrypt all off-site backup copies) and plan certificate/KMS key protection (`ProtectKeysWithCertificate` / KMS) when scaling hosting. |
| **`NEXT-PUB-1`** | **Low (Non-Blocking)** | `frontend/Dockerfile`, `frontend/src/lib/demoRequest.ts:40-41` | `NEXT_PUBLIC_DEMO_API_URL` and `NEXT_PUBLIC_DEMO_EMAIL` are not passed as Docker `ARG`/`ENV` before `npm run build` in `frontend/Dockerfile` (graceful `mailto:sales@vornloerp.com` fallback works). | Add `ARG`/`ENV` pairs in `frontend/Dockerfile` and `--build-arg` in `scripts/build-images.sh` only if/when live API demo intake is enabled. |

---

## 5. Explicit Go / No-Go Sign-Off Checklist

> **Current Gate Verdict: `NO-GO`** — Branch `dev/erp-master-build` (`bf2336f`) has not been merged to `main`, live VPS hardening (`SEC-1`, `SEC-2`, `SEC-5`) is unverified from this sandbox, `RBAC-DEF-1` is open in source code, and manual staging UAT (`AT-01`–`AT-15`) is `Not Tested`. **Do NOT deploy to production until every mandatory item below is checked and signed.**

### 5.1 Code, Build & CI Gates
- [x] `RBAC-DEF-1` (`PermissionService.cs:34` `inventory.approve` limit resolution) fixed and verified on `dev/erp-master-build` (covered by PostgreSQL integration test in `SodAuditTests.cs`).
- [x] `MOD-1` (`ModuleSwitches.cs` & `CompanyAccessAttribute.cs`) fixed so nested module-owned report routes and `standard-costs` respect `PP`/`QM` switches (covered in `EnterpriseP6Tests.cs`).
- [ ] `SEC-3` partial closure: static 15-rule SoD audit API & UI (`/sod-audit`) implemented and verified on `dev/erp-master-build`; optional hard-blocking on `SaveRoleAsync`/`SetRolesAsync` remains a policy choice for owner approval.
- [x] `SEC-4` (anonymous `POST /api/v1/auth/refresh` 401 on public pages) fixed in `frontend/src/lib/auth.tsx` via non-sensitive client session hint flag (`vornlo.hasSession`).
- [x] Additive EF Core migration `20261220190457_M10_18_EnterpriseModules` verified strictly additive in `Up()` and cleanly reversible via `Down()` (`dotnet ef database update 20261220163640_MyTasks`).
- [ ] PR from `dev/erp-master-build` reviewed, approved, and merged to `main` by repository owner.
- [ ] GitHub Actions `CI` (`ci.yml`) is **100% green** on the exact release commit on `main` across all 5 jobs (`backend`, `frontend`, `mobile`, `e2e`, `deploy`), with 0 warnings (`-warnaserror`), 0 vulnerable NuGet packages, and 0 high/critical runtime `npm audit` findings.
- [ ] Release tag created (e.g., `v2.0.0`) with release notes listing all 20 new migrations added since `v1.1.0` (`P3*` through `M10_18_EnterpriseModules`).

### 5.2 Hostinger VPS Hardening & Coexistence Verification
- [ ] **`SEC-1`:** VPS `/opt/pro-erp` Compose configuration hardened (`read_only`, `cap_drop: [ALL]`, `no-new-privileges`, JSON log rotation, `Logging__Format=json`, `web` not exposed publicly outside Caddy) **without touching `deploy-caddy-1`, `DineCorePOS`, `Connectmee`, or `pgdata`/`files` volumes**. Deployed on 2026-12-26: log rotation (the `db` container gets it when it is replaced by hand, `docs/DEPLOYMENT.md` §7), the `web` port on `127.0.0.1` by default, and `read_only`, `cap_drop: [ALL]`, `no-new-privileges` for web and api (tested on a copy of the VPS stack). In the repository since 2026-12-27: migrations by a one-shot `--migrate-only` container before anything is replaced. Open: `Logging__Format=json`.
- [x] **`SEC-2` (repository):** `ForwardedHeaders__KnownNetworks` set in `docker-compose.yml`; on a copy of the VPS stack with Caddy in front the address of each user is recorded, a claimed one is not, and wrong sign-ins of one user lock nobody else out (`scripts/tests/vps-deploy-test.sh`).
- [x] **`SEC-2` (server):** deployed on 2026-12-26; API answers of the live site carry `Strict-Transport-Security`, so the API believes the proxy (`docs/RUNBOOK.md` §3.9).
- [ ] **`SEC-2` (still open):** a signed-in user sees their own public address (not a `172.…` one) under Account → Signed-in devices on the live site.
- [x] **`SEC-5` (repository):** Nightly scheduled backup (`scripts/backup.sh` covering DB + `/data/attachments` + `.dataprotection-keys`), weekly restore drill (`scripts/backup-drill.sh`), and read-only mount of `.last-backup` / `.last-drill`, so `System Health` reports `Backup: Healthy` (not `Unknown`). Covered by `scripts/tests/vps-deploy-test.sh` and `scripts/tests/backup-scripts-test.sh`.
- [x] **`SEC-5` (server):** the deployment with the `backup` service has run on the VPS (2026-12-25: first backup made, restore drill passed).
- [ ] **`SEC-5` (still open):** `System Health` on the VPS shows `Backup: Healthy` after the first nightly run; the encrypted copy in Google Drive is connected (`docs/DEPLOYMENT.md` §7) and System Health shows its time.
- [ ] `./scripts/preflight-v1.sh <vps-env-file> --production` passes with **0 `[FAIL]`**; `BOOTSTRAP_ADMIN_*` removed; `Swagger__Enabled=false`; `DataProtection__KeysPath` persistent and readable by backup group `1654`.
- [ ] Live `deploy-caddy-1` config for `vornloerp.com` confirmed free of restrictive CSP headers blocking Google Fonts (`DM Sans`/`Manrope`), `/_next/static/media/vornlo-logo.*.png`, or inline theme script.

### 5.3 Staging UAT & Accounting / Tax Professional Review
- [ ] Deployed to an isolated **staging** environment first; never run Playwright E2E against production.
- [ ] All **15 Mandatory Cross-Module Acceptance Tests (`AT-01` – `AT-15`)** in `docs/erp-test-plan.md` executed and marked **`Pass`** with attached evidence (zero open P0/P1 defects).
- [ ] Real SMTP relay tested on staging (password reset email link + payslip email with PII stripped + `email_outbox` health `Healthy`).
- [ ] Flutter mobile release build tested manually on physical Android & iOS devices (2FA login, approval inbox, biometric app lock, Android screenshot block, remote device revocation, `426` min-version check).
- [ ] Qualified Chartered Accountant / Tax Advisor reviewed company GST slabs, HSN length, B2CL threshold, TDS sections/rates, PF/ESI component mappings, depreciation methods/tax blocks, and opening Trial Balance cut-over.
- [ ] **`SEC-3`:** Production users assigned least-privilege separated roles (maker vs approver), `Administrator` restricted to setup/break-glass, company `RequireTwoFactor=true` enabled, and all 4 default-true approval toggles verified `ON`.

### 5.4 Release Approval Sign-Off Table

| Role / Gate Owner | Scope | Decision (`Go` / `No-Go`) | Name & Date |
|---|---|---|---|
| **Release / DevOps Lead** | CI green on `main`, VPS hardening (`SEC-1`/`SEC-2`/`SEC-5`), backup & rollback drill | *(Pending)* | |
| **Application Security Lead** | RBAC/SoD review (`SEC-3`, `RBAC-DEF-1`, `SEC-4`), 2FA/secrets hygiene, `PermissionSweepTests` | *(Pending)* | |
| **QA Lead** | `docs/erp-test-plan.md` `AT-01`–`AT-15` & module UAT sign-off on staging | *(Pending)* | |
| **Finance & Tax Controller** | CoA, GST/TDS/PF/ESI statutory setup, Trial Balance & sub-ledger reconciliation | *(Pending)* | |
| **Business / Product Owner** | Final production deployment authorization (`vornloerp.com`) | *(Pending)* | |
