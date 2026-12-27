# Vornlo

Integrated business management for Indian small, medium and large businesses.

> **Name:** the product is called Vornlo (formerly Pro ERP, and before that RAJEX ERP). Internal technical names still use `rajex`: code
> namespaces (`Rajex.*`), `RAJEX_*` settings, database and image names, the sign-in cookie, metric names and the mobile
> app's bundle id (`in.rajex.rajex_mobile`). Changing those would sign every user out, break existing deployment
> configuration and make the phone app a different app to the app stores, so they are kept on purpose.

> **Status: Phases 1–12 delivered — ready for staging/production deployment.**
> Core accounting (GL, contra vouchers, budgets, cash flow, year-end closing, bank reconciliation, cost-centre P&amp;L,
> multi-currency &amp; forex gain/loss, multi-company group consolidation with eliminations), procure-to-pay
> (requisitions, supplier quotations, POs, GRNs, 3-way matched bills with RCM, payments with CTS-2010 cheque printing,
> purchase returns/debit notes, landed cost), order-to-cash (CRM leads/pipeline &amp; AMC service tickets, customers,
> tiered price lists, quotations, sales orders, deliveries, GST/TCS tax invoices, Retail POS with 80mm thermal receipts,
> receipts, overdue bill interest calculation, credit/debit notes, refunds), inventory (multi-warehouse, warehouse bins,
> FIFO/weighted-average, batches/expiry, serial numbers, alternate units, two-step transfers, hard reservations),
> manufacturing &amp; projects (BOMs, production/work orders with WIP accounting, MRP, job work / subcontracting with
> GST ITC-04, project/job costing &amp; milestones), Indian tax compliance (effective-dated GST/TDS, RCM, TCS, GSTR-1
> JSON, GSTR-3B summary, GSTR-2B reconciliation, ITC-04), HR/payroll (attendance, payslips, provisions, full &amp; final
> settlement), fixed assets, Tally-style keyboard shortcuts (`Alt+G`, `F4`–`F9`), bulk CSV &amp; Tally XML import/export,
> multi-level approval workflows, server-side document PDFs, Excel/PDF exports, notifications, SHA-256 verified
> attachments, Flutter mobile app (Dashboard, Approvals, Notifications, CRM &amp; POS), TOTP 2FA and production
> deployment/preflight/backup automation all work end to end. **E-invoice / e-way bill and live bank feeds remain
> provider interfaces (no external provider connected — nothing is simulated).** See [docs/STATUS.md](docs/STATUS.md)
> and [docs/RELEASE_CHECKLIST.md](docs/RELEASE_CHECKLIST.md) for verification details and owner go-live actions.

| Layer | Technology |
|---|---|
| Web | Next.js 15, React 19, TypeScript (`frontend/`) |
| API | ASP.NET Core 8 Web API, C# (`backend/`) |
| Database | PostgreSQL 16, EF Core 8 migrations |
| Auth | JWT access tokens (15 min) + rotating, revocable refresh tokens; RBAC per company/branch |
| Docs | OpenAPI/Swagger at `/swagger` (when enabled) |
| Mobile | Flutter app for Android and iOS (`mobile/`): dashboard, approvals, notifications, attachments |

## Repository layout

```
backend/
  src/Rajex.Domain/          entities, permission catalogue, pure accounting rules
  src/Rajex.Infrastructure/  EF Core DbContext, migrations, business services
  src/Rajex.Api/             controllers, auth, middleware, Program.cs
  tests/Rajex.Tests/         unit + PostgreSQL integration tests
frontend/                    Next.js web app + Playwright e2e tests (frontend/e2e)
mobile/                      Flutter app (Android, iOS) + widget tests
scripts/                     backup.sh, restore.sh, verify-restore.sh, backup-drill.sh, tests/
docs/                        ARCHITECTURE.md, STATUS.md
docker-compose.yml           PostgreSQL + API + web
```

## Running locally

### Prerequisites
- .NET SDK 8.0, Node.js 22, PostgreSQL 16 (or Docker)
- Optional: `dotnet tool install --global dotnet-ef --version 8.0.11` for creating migrations

### Option A — Docker Compose
```bash
cp .env.example .env        # then edit every value; generate JWT_SIGNING_KEY with: openssl rand -base64 48
docker compose up --build
# open http://localhost:3000 and sign in with BOOTSTRAP_ADMIN_EMAIL / BOOTSTRAP_ADMIN_PASSWORD
```
After the first start, remove `BOOTSTRAP_ADMIN_PASSWORD` from `.env` (the admin is only created when the database has no users).
The site answers on this computer only; for others put a proxy with TLS in front of it, or open the port with `WEB_PORT` (`.env.example`).

### Option B — run the processes directly
```bash
# 1. API (Development applies migrations on startup and enables Swagger at http://localhost:5080/swagger)
cd backend
export ConnectionStrings__Default="Host=localhost;Database=rajex_dev;Username=<user>;Password=<password>"
export Bootstrap__AdminEmail="admin@example.com" Bootstrap__AdminPassword="<strong password>"
dotnet run --project src/Rajex.Api

# 2. Web (proxies /api to the API)
cd frontend
npm install
RAJEX_API_URL=http://localhost:5080 npm run dev    # http://localhost:3000
```
Outside Development the API **refuses to start** without `Jwt__SigningKey` (≥ 32 bytes).

### Demo data
```bash
DEMO_ADMIN_PASSWORD='<admin password>' python3 scripts/demo-data.py --email admin@example.com --code DEMO
```
Creates one new company with nine months of made-up transactions in every department (purchase to payment, order to cash,
production, quality, payroll, assets, CRM, projects, safety and so on) and a sign-in for each department. Everything goes
through the API, so approvals, stock and ledger rules apply as for a real user. It takes one to two minutes, prints what
worked per department, never changes another company and refuses servers other than localhost unless told otherwise.

## Tests

```bash
# Backend: unit tests always run; integration tests need a PostgreSQL server login.
# Each run creates a uniquely named throwaway database and drops it afterwards — it never touches existing databases.
cd backend
RAJEX_TEST_PG="Host=localhost;Username=postgres;Password=<password>;Database=postgres" dotnet test

# Frontend static checks and build
cd frontend && npm run lint && npm run typecheck && npm run build

# End-to-end (needs a running API + web on an empty test database, see .github/workflows/ci.yml)
E2E_ADMIN_EMAIL=... E2E_ADMIN_PASSWORD=... E2E_COMPANY_CODE=E2E1 npm run e2e

# Mobile app (Flutter 3.50, see mobile/README.md)
cd mobile && flutter analyze && flutter test
```
CI (`.github/workflows/ci.yml`) runs all of the above plus NuGet and npm vulnerability audits.

## Configuration

| Setting (env var) | Purpose |
|---|---|
| `ConnectionStrings__Default` | PostgreSQL connection string (required) |
| `Jwt__SigningKey` | HMAC key for access tokens, ≥ 32 bytes (required outside Development) |
| `Database__MigrateOnStartup` | Apply migrations at startup (`true` in Development/Compose). When it is off, apply new migrations (e.g. Phase 4's `InventoryModule` and `InventoryIntegrityGuards`, Phase 5's `TaxConfiguration` … `EInvoiceIntegration`, Phase 6's `HrMasters` … `FixedAssets`, Phase 7's `Budgets`, `YearEndClosingAndCashFlow`, `BankReconciliation`, `Notifications` and `Attachments`) to an existing database before starting a newer API — they add tables, columns, triggers and permissions, classify account 5100 as cost of goods sold, add account 5110 Inventory Adjustments, mark accounts 1170/2130 as TDS receivable/payable and back-fill GST treatment and document GSTIN snapshots for existing companies |
| `Bootstrap__AdminEmail` / `Bootstrap__AdminPassword` | Create the first system administrator on an empty database |
| `Notifications__WorkerEnabled` / `PollSeconds` / `ConditionScanMinutes` | Background notification worker (default on, every 15 s; low-stock check hourly) |
| `Notifications__AppBaseUrl` | Public web address used for links in notification e-mails (no link without it) |
| `Email__Smtp__Host` / `Port` / `EnableSsl` / `From` / `FromName` / `TimeoutSeconds` | SMTP relay for all e-mail; STARTTLS on port 587 (465 is refused), 30 s for each mail. **Unset = e-mail off**: nothing is queued or sent. The API refuses to start if a host is set without a valid `From` |
| `Email__Smtp__Username` / `Email__Smtp__Password` | SMTP credentials — from the secret store only, never committed |
| `Storage__LocalPath` | Directory for document attachments (a mounted, backed-up volume in production). **Unset outside Development/Testing = attachments off** (uploads answer 503 `storage.not_configured`); Development and Testing default to `App_Data/attachments` under the API's content root |
| `Storage__Provider` / `Storage__S3__Endpoint` / `Bucket` / `Region` / `AccessKey` / `SecretKey` / `KeyPrefix` | `S3` puts new files into an S3-compatible store (default `Local`: the directory). Files from before are still read from `Storage__LocalPath`. The backup scripts do not cover the store |
| `AI__Provider` / `ApiKey` / `Model` / `BaseUrl` | `Gemini` or `OpenAi` (any service with that interface) for free questions to the assistant and for reading bills that are PDFs or photos. **Unset = nothing is sent outside.** What is sent: `docs/OPS_ACTIVATION_CHECKLIST.md` |
| `GstPortal__ProviderName` / `BaseUrl` / `ClientId` / `ClientSecret` | General connection to a gateway for GST e-invoices and e-way bills; not tried with any provider. **Unset = nothing is submitted** |
| `Attachments__MaxBytes` | Largest attachment accepted, in bytes (default 10 MB; 1 KB–31 MB) |
| `Monitoring__MetricsToken` | Bearer token for `GET /metrics` (Prometheus format). **Unset = no metrics endpoint** (404). From the secret store |
| `Monitoring__SlowRequestMs` / `WorkerStallSeconds` | Slow-request warning threshold (2000 ms); worker reported stalled after this many seconds without a good cycle (120) |
| `Logging__Format` | `json` = one JSON log object per line (for log collectors); default is plain console text |
| `ForwardedHeaders__KnownNetworks` / `KnownProxies` / `ForwardLimit` | Proxies whose `X-Forwarded-For/Proto` are trusted (CIDR list / IP list; default loopback only, limit 1). Behind a proxy that is not named here every user has the proxy's address and shares one sign-in limit. Both Compose files set it: `deploy/compose.yml` to its private network (limit 2), the root `docker-compose.yml` to the private ranges Docker uses (`TRUSTED_PROXY_NETWORKS`) |
| `Jwt__RefreshReuseGraceSeconds` | Seconds a just-rotated refresh token may still refresh once (default 30, max 120, 0 = off), so reloads and parallel tabs do not sign users out |
| `Jwt__WebSessionDays` / `Jwt__MobileSessionDays` / `Jwt__MobileRefreshTokenDays` | Absolute session lifetime for browsers (30) and the app (90); lifetime of each app refresh token (30) |
| `Jwt__MaxSessionsPerUser` | Live sessions (browsers + devices) per user, default 20; beyond it the least recently used ends. 0 = no limit |
| `Mobile__MinimumAppVersion` | Oldest mobile app version allowed to sign in or refresh (e.g. `1.2.0`); older apps get 426. Empty = any |
| `Mobile__RequireAppLock` | `true`: the app must be unlocked with the phone's fingerprint, face or screen lock, and users cannot turn the lock off (default `false`: on by default, user may turn it off) |
| `Mobile__AppLockMinutes` | Longest time the app stays unlocked while away or untouched, 1–60 (default 5); users may choose less |
| `Mobile__AllowScreenshots` | `true` allows screenshots and screen recording of the app on Android (default `false`) |
| `Swagger__Enabled` | Expose `/swagger` (default: Development only) |
| `RateLimits__AuthPerMinute` / `RefreshPerMinute` / `GlobalPerMinute` | Rate limits: 20 sign-ins and 120 refreshes per client address (IPv6: per /64 network), 600 requests per signed-in user (per address before sign-in), per minute. Test stacks that run the whole browser suite as one user raise them (see CI) |
| `RAJEX_API_URL` (web) | API base URL the web server proxies `/api` to (build time) |

Secrets are only ever read from the environment / secret store. Nothing secret is committed.

## Database migrations
```bash
cd backend
RAJEX_DB="<connection string>" dotnet ef migrations add <Name> -p src/Rajex.Infrastructure -s src/Rajex.Infrastructure -o Persistence/Migrations
RAJEX_DB="<connection string>" dotnet ef database update -p src/Rajex.Infrastructure -s src/Rajex.Infrastructure
```
For production, generate a reviewed SQL script (`dotnet ef migrations script --idempotent`) and apply it in a
maintenance window after taking a backup — do not rely on `MigrateOnStartup`.

## Deployment
Staging and production run the Compose stack in `deploy/` (TLS proxy, backups, hardened containers) through
`scripts/build-images.sh <tag>` and `scripts/deploy.sh <environment> <tag>`, which backs up, migrates, checks health and
rolls back automatically on failure. Server preparation and the release routine: [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md).
Before the first production release, work through [docs/RELEASE_CHECKLIST.md](docs/RELEASE_CHECKLIST.md) (what is verified, and what only you can do).
The mobile app's sign-in, sessions and version checks: [docs/MOBILE_API.md](docs/MOBILE_API.md).
The root `docker-compose.yml` is the local trial stack, and also what runs on the VPS behind vornloerp.com, where
`.github/workflows/deploy-vps.yml` updates it after CI passed on `main` ([docs/DEPLOYMENT.md §7](docs/DEPLOYMENT.md)).

## Monitoring
`/health/live` (process up), `/health/ready` (database, pending migrations, attachment storage, notification worker,
e-mail outbox; 200 Healthy/Degraded, 503 Unhealthy) and `/metrics` (with `Monitoring__MetricsToken`). What each check and
metric means, suggested alerts and recovery steps: [docs/RUNBOOK.md](docs/RUNBOOK.md).

## Backup and restore
```bash
export PGHOST=... PGUSER=... PGPASSWORD=...
export RAJEX_STORAGE_PATH=/data/attachments              # the API's Storage__LocalPath, so files are backed up too
scripts/backup.sh rajex ./backups                        # backup set: dump + files + manifest + SHA256SUMS
scripts/restore.sh ./backups/rajex_<ts> rajex_restored /data/attachments-restored   # only into a NEW database and empty folder
scripts/verify-restore.sh rajex_restored --manifest ./backups/rajex_<ts>/manifest.txt --storage /data/attachments-restored
scripts/backup-drill.sh rajex ./backups                  # all three into a scratch copy, then removes the copy
```
- The manifest (row counts per table, ledger totals per company, triggers, last migration) is taken from the **same
  database snapshot** as the dump, so a restore is checked against exactly what was backed up, even while users work.
- `verify-restore.sh` also checks that every posted journal balances, stock balances equal the stock ledger, integrity
  triggers exist, and every attachment file is present with its recorded SHA-256.
- `restore.sh` refuses an existing database, a non-empty folder, or a set whose checksums do not match.
- `RAJEX_BACKUP_KEEP_DAYS=N` makes `backup.sh` remove this database's backup sets older than N days (off by default).
- `RAJEX_BACKUP_MIN_FREE_MB=N` makes no backup when it could leave less than N MB free on that disk (off by default).
- Schedule `backup.sh` (e.g. nightly) and `backup-drill.sh` (e.g. weekly); copy backup sets off the server. The `backup`
  service of both Compose files does the scheduling (`deploy/backup/run.sh`) and, once a Google Drive is connected, puts an
  encrypted copy of every set there (`deploy/backup/offsite.sh`, [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md) §7).
  `scripts/tests/backup-scripts-test.sh <database>` tests the scripts themselves (CI runs it on the e2e database).
