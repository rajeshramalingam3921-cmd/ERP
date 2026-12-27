# Vornlo — production release checklist

This is the checklist for the first production release. Part A records what was verified in the build environment
(2026-12-09, end of Phase 8). Part B lists what only the owner can do: hosting, keys, accounts, and professional
review. No production deployment has been made. Nothing in Part B has been done, and none of it may be assumed.

## A. Verified in the build environment

Every check below was run on the final code of Phase 8 and its result recorded. The two environments are:

- **Here:** this build machine, using a separate development PostgreSQL 16 and fresh empty databases dropped afterwards.
- **GitHub CI:** `.github/workflows/ci.yml` runs the same checks on every push.

| Check | Command / place | Result |
|---|---|---|
| Backend unit and PostgreSQL integration tests | `cd backend && dotnet test` (needs `RAJEX_TEST_PG`) | 300 passed, 0 failed |
| Backend build, warnings as errors | `dotnet build -warnaserror` | 0 warnings, 0 errors |
| NuGet vulnerability audit | `dotnet list package --vulnerable --include-transitive` | no vulnerable packages |
| Web app lint, type check, production build | `npm run lint`, `npm run typecheck`, `npm run build` | clean, build succeeded |
| npm audit (runtime dependencies) | `npm audit --omit=dev --audit-level=high` | 0 vulnerabilities |
| Browser tests against the published API and web app on an empty database | `npm run e2e` | 19 passed |
| Mobile app static analysis and tests | `flutter analyze`, `flutter test` | no issues; 42 passed |
| Mobile app API code against the running API | `flutter test test/live` | 11 passed |
| Backup → restore → verify drill, with writes continuing during the backup | `scripts/tests/backup-scripts-test.sh` | 28 passed |
| Deployment test in containers: TLS proxy, first deployment, upgrade with pre-deployment backup, automatic rollback of a broken release, restore drill in the stack, container hardening | `scripts/build-images.sh` + `scripts/tests/deploy-test.sh` | 29 passed |
| Real client address seen by the API through Caddy → web → API (used for rate limits, audit and sessions) | sign-in through the web server with a forwarded address | the API recorded the client address, not the proxy's |
| Secrets in source control (full git history) | scan for private keys, provider tokens, credential values | none; only test fixtures, CI-only values and `change-me` placeholders |

Found and fixed during this verification:

- **The GitHub CI e2e job was failing.** Three causes:
  1. GitHub's `ubuntu-latest` moved to 26.04, which has no `postgresql-client-16`. The e2e job is now pinned to 24.04.
  2. The browser suite does everything as one administrator from one machine. It exceeded the rate limits (600 requests
     a minute per user; sign-ins per address), giving intermittent "Too many requests" failures in the sales and
     accounting tests. The test stack now raises its limits. Production keeps the defaults: per signed-in user, and per
     real client address for sign-in (verified above).
  3. The step that prints logs on failure used a `tail` form the newer runner rejects. It now works, and failure
     screenshots and logs are uploaded as an artifact.

- **GitHub CI is green again:** run 48350087409 on commit `9c424ad` passed every job (backend, frontend, mobile, e2e
  with the browser suite, mobile live tests and backup drill, and deploy). Check the run of the release commit too
  (item B1).

Not verifiable here:

- Building or running the mobile app on a device. The Android SDK download is blocked by this environment's network
  policy, and iOS needs macOS with Xcode.
- Anything on real servers, domains or providers.

## A1. Phases 9–12 Enterprise Upgrades verified

Following Phase 8, Phases 9–12 added full TallyPrime & SAP enterprise workflows (Contra, Refunds, Landed Cost, 2FA, GSTR-1/3B/2B, RCM/TCS, Price Lists, Bulk CSV & Tally XML Import/Export, Document PDFs, Cost-Centre P&L, Multi-Currency/Forex, Manufacturing BOM/Work Orders/MRP, Warehouse Bins, Multi-Level Workflows, Retail POS + 80mm thermal PDF, CRM Leads/Pipeline & AMC Service Tickets, CTS-2010 Cheque PDF, Overdue Interest, Job Work / GST ITC-04, Project/Job Costing, Multi-Company Group Consolidation, Playwright E2E coverage, and Mobile CRM/POS screens):

- `dotnet build backend/Rajex.sln -warnaserror`: **0 warnings, 0 errors**
- `dotnet ef migrations has-pending-model-changes`: **0 pending changes** (`Phase10TallySap`, `Phase11PosCrm`, `Phase12Enterprise`)
- Backend PostgreSQL 16 integration + unit suite: **375 passed, 0 failed, 0 skipped**
- Web (`npm run lint && npm run typecheck && npm run build`): **clean** (136+ routes)
- Preflight helper added: `./scripts/preflight-v1.sh deploy/env/production.env --production`

## B. Before go-live: owner actions

Tick each item only when it has been done and checked on the real system.

### B1. Code and CI
- [ ] The latest GitHub CI run on the release commit is green in all jobs: backend, frontend, mobile, e2e, deploy.
- [ ] The release branch is reviewed and merged by you. Merging was not done here and needs your approval.
- [ ] Run `./scripts/preflight-v1.sh deploy/env/production.env --production` on the host and resolve every `[FAIL]`.
- [ ] A release tag is made (for example `v1.0.0`). Images are built from it with `scripts/build-images.sh v1.0.0 --push`
      to your registry.

### B2. Hosting, network and secrets
- [ ] A server (or managed PostgreSQL 16 plus an application host) is chosen. Size: 2 vCPU / 4 GB RAM minimum for a
      small company, plus disk for the database, attachments and local backup sets.
- [ ] The production host name and DNS records are set, and the certificate e-mail is set (`RAJEX_DOMAIN`, and `RAJEX_TLS` = your e-mail for Let's Encrypt).
- [ ] Secrets are kept in a secret manager or a root-only env file, never in git:
      - `POSTGRES_PASSWORD`;
      - `JWT_SIGNING_KEY`, generated with `openssl rand -base64 48`;
      - the first administrator's password, changed after the first sign-in;
      - `METRICS_TOKEN`;
      - SMTP credentials, if used.
- [ ] Mobile settings in `deploy/env/production.env` are decided:
      - `MOBILE_REQUIRE_APP_LOCK` (`true` in the example);
      - `MOBILE_APP_LOCK_MINUTES`;
      - `MOBILE_ALLOW_SCREENSHOTS`;
      - `MOBILE_MIN_APP_VERSION`.
- [ ] Firewall: only ports 80 and 443 are open to the internet, plus SSH limited to your addresses.

### B3. Staging first
- [ ] The staging server is prepared per `docs/DEPLOYMENT.md` §1, then deployed with `scripts/deploy.sh staging <tag>`.
      Its health check and smoke test should pass.
- [ ] The browser suite is run against staging on a fresh staging database. Use `E2E_BASE_URL=https://<staging>` and the
      staging administrator. Never run it against production: it creates test companies.
- [ ] The mobile app is built with `--dart-define=RAJEX_API_URL=https://<staging>`, installed on at least one Android and
      one iOS phone, and checked by hand:
      - sign-in;
      - dashboard;
      - approve and reject;
      - opening an attachment;
      - notifications;
      - app lock with fingerprint/face and with the PIN;
      - screenshots blocked (Android);
      - app-switcher cover;
      - being signed out from the web app's Users → Devices;
      - "Update required" after raising `MOBILE_MIN_APP_VERSION`.
- [ ] A backup drill is run inside the staging stack (`... exec backup /opt/rajex/run.sh drill-now`, see `docs/DEPLOYMENT.md` §4): back up, restore into a
      scratch database, verify.

### B4. Data and rules (needs professional review)
- [ ] Each company's GST setup is entered and reviewed by a tax professional against current official rules: rate slabs,
      HSN/SAC length, B2CL limit, place-of-supply rules, LUT.
- [ ] TDS sections, rates and thresholds are entered and reviewed.
- [ ] Payroll statutory settings are entered and reviewed: PF and ESI rates and ceilings, professional-tax slabs and
      salary TDS.
- [ ] Depreciation rates and the tax-block setup are entered and reviewed. The tax depreciation report is simplified;
      see `docs/STATUS.md` §9.
- [ ] Opening balances are imported and the trial balance agrees with the previous system on the cut-over date.
- [ ] Users and roles are created. Maker-checker (journal approval by a second person) is turned on where your policy
      needs it.

### B5. Integrations (stay off until done)
How each of them is switched on: `docs/OPS_ACTIVATION_CHECKLIST.md`.
- [ ] **E-invoice / e-way bill:** an authorised GSP/IRP provider is chosen, the general connection (`GstPortal__*`) is fitted to its
      interface and the current schema, credentials are stored as secrets, and sandbox end-to-end tests pass. Until then the app
      refuses honestly and submits nothing.
- [ ] **E-mail:** an SMTP relay is configured (`SMTP_*`, `APP_BASE_URL`), the outbox health check is green, and the mail for a
      forgotten password is received.
- [ ] **AI service:** off, unless the owner has decided that company figures may go to the provider.
- [ ] **Push notifications** for the mobile app are not built. They need a provider such as Firebase Cloud Messaging and
      its credentials. Until then the app shows notifications when opened.

### B6. Operations
- [ ] Monitoring connects `/health/ready`, `/metrics` (with the token) and the JSON logs to your alerting, using the
      rules in `docs/RUNBOOK.md` §2.
- [ ] Backups are set up:
      - the nightly backup sidecar runs and is healthy;
      - backup sets are copied off-site and encrypted: a Google Drive is connected (`docs/DEPLOYMENT.md` §7) and its passphrase
        written down, or another storage of your choice is arranged;
      - whether to add point-in-time recovery (WAL archiving) is decided;
      - the weekly restore drill result is checked.
- [ ] People are named for the runbook procedures: outage, restore, rollback, lost phone and key rotation.

### B7. Mobile store release
- [ ] The Android signing keystore and iOS signing team are yours, kept outside the repository, with passwords in your
      build system's secrets.
- [ ] Release builds use the production `RAJEX_API_URL` (https). Store listings are created, with privacy details:
      the app stores only its sign-in token on the device.
- [ ] Internal testing tracks (Play Console internal testing, TestFlight) are used before public release.

## C. Go-live day
1. Announce a short freeze. Take a fresh backup of the old system's data as needed.
2. Deploy: `scripts/deploy.sh production <tag>`. It refuses placeholder secrets, takes a pre-deployment backup, migrates,
   starts, waits for health and runs a smoke test through TLS. On failure it rolls back automatically and names the
   backup set.
3. Sign in as the first administrator, change the password, create the companies and enter the reviewed settings (B4).
4. Check the readiness endpoint, the metrics scrape and that the first nightly backup set appears.
5. Keep the previous image tag. A manual rollback is `scripts/deploy.sh production <previous-tag>`; see `docs/RUNBOOK.md`.

## D. First week
- Every day, watch the readiness checks, the e-mail outbox and the notification worker. Also confirm the nightly backup
  set and check the restore-drill result weekly.
- Reconcile the trial balance, the GST registers and the stock valuation against expectations at the end of the first week.
- Review the audit log for sign-in failures and administrator actions.
