# VORNLO ERP — Existing System Architecture & Baseline Audit

| Audit Field | Verified Value |
|---|---|
| **Audit Date** | 2026-12-20 |
| **Repository** | `rajeshramalingam3921-cmd/ERP` (`/home/antigravity/rajeshramalingam3921-cmd/ERP`) |
| **Git Branch / Commit** | `dev/erp-master-build` at `bf2336f` (post PR #13 `G1–G6` & PR #14–#16 `P2.1–P2.18`) |
| **Audit Method** | Direct read-only inspection of source files on disk (`frontend/`, `backend/`, `mobile/`, `deploy/`, `.github/workflows/`, `docs/`) |
| **Preserved Reference Docs** | `docs/ARCHITECTURE.md` (core architecture), `docs/STATUS.md` (Phases 1–10 log), `docs/ENTERPRISE_UPGRADE.md` (Phases 1–7 + G1–G6 + P2.1–P2.18 log), `docs/DEPLOYMENT.md`, `docs/RUNBOOK.md`, `docs/RELEASE_CHECKLIST.md` |
| **Supersedes Stale Counts In** | `docs/MENU_AUDIT.md` (which captured commit `0b1112e` prior to PR #13–#16) |

---

## 1. Executive Summary

VORNLO ERP is a multi-tenant, Indian-statutory-aware manufacturing and financial ERP built on **ASP.NET Core 8**, **EF Core 8 + PostgreSQL 16**, **Next.js 15 / React 19 / TypeScript**, and a **Flutter** companion mobile client. At commit `bf2336f`, all P1 workflow blockers (`G1–G6`) and all 18 P2 functional items (`P2.1–P2.18`) identified in the earlier `0b1112e` audit have been implemented, backed by PostgreSQL integrity triggers, backend integration tests, and Playwright E2E specs.

Key architectural takeaways verified directly from source:
1. **Zero placeholder or UI-only screens:** All **202** company-scoped functional `page.tsx` routes under `frontend/src/app/c/[companyId]/` are backed by real ASP.NET Core endpoints (the only non-API pages are `/` landing, `/c/[companyId]` server redirect, and `/c/[companyId]/modules` catalogue view). Unbuilt capabilities (**22** items) are explicitly declared as unlinked `planned` text entries in `frontend/src/lib/modules.ts`.
2. **Server-authoritative security & data integrity:** Every company controller enforces `[Authorize, CompanyAccess]` (order `-3000`, running before model validation so cross-tenant probes return `404`), `Actor.Require(...)` over **65** permissions across **17** template roles, and **124** distinct PostgreSQL `CREATE TRIGGER` integrity-guard definitions across **64** EF Core migrations.
3. **Remaining architectural gaps post PR #16:**
   - **Global Shell:** No global top-bar Branch/Plant filter, read-only Financial Year chip (no global FY switcher), no dedicated Web global Approvals Inbox (unified `/approvals` API is mobile-only today), Command Palette searches navigation/vouchers only (not live records), `?` modal covers keyboard shortcuts only (no SOP/Help docs), and UI localization is hardcoded to `en-IN`.
   - **Functional:** EXEC operational KPIs (production/quality/maintenance) not yet on main Dashboard; PP finite capacity planning & production scheduling; ADM static Segregation-of-Duties (SoD) conflict audit matrix; MM Service Procurement / Service Entry Sheets (SES); WM true bin-level stock ledger (`stock_balances` is item × warehouse today).
   - **Security / Ops Hardening:** VPS deployment workflow (`deploy-vps.yml`) runs root `docker-compose.yml` rather than hardened `deploy/compose.yml` (`SEC-1`; web and api hardened in the root file since 2026-12-26), omitted `ForwardedHeaders__KnownNetworks` behind shared Caddy (`SEC-2`, set since 2026-12-26), `ModuleSwitches.cs` does not yet gate newer PR #15/#16 optional segments (`standard-costs`, `material-reservations`, `reports/production-yield`, `reports/batch-genealogy`, `reports/rejection-rate`), `AuthProvider` triggers anonymous `/auth/refresh` 401s on `/` and `/login` (`SEC-4`), and **18 / 131** unique company menu routes lack Playwright UI E2E specs (covered by backend integration tests only).

---

## 2. Current Technology Stack

### 2.1 Backend API & Persistence (`backend/`)
| Component | Verified Package / Version | Source Evidence |
|---|---|---|
| Runtime & Framework | .NET 8 / ASP.NET Core 8 (`net8.0`, nullable enabled, CI builds `-warnaserror`) | `backend/src/Rajex.Api/Rajex.Api.csproj`, `.github/workflows/ci.yml` |
| ORM & Database | EF Core 8 (`8.0.11`) + `Npgsql.EntityFrameworkCore.PostgreSQL` (`8.0.11`) + `EFCore.NamingConventions` (`8.0.3`, snake_case) on **PostgreSQL 16** (`postgres:16-alpine`) | `backend/src/Rajex.Infrastructure/Rajex.Infrastructure.csproj`, `deploy/compose.yml` |
| Auth & Crypto | `Microsoft.AspNetCore.Authentication.JwtBearer` (`8.0.11`), rotating `HttpOnly; Secure; SameSite=Strict` refresh cookie (`rajex_rt`), TOTP 2FA (`QRCoder` `1.9.0`), ASP.NET Core Data Protection key ring (`BackupReadableKeyRepository`), `Microsoft.Extensions.Identity.Core` (`8.0.11`) | `backend/src/Rajex.Api/Program.cs`, `backend/src/Rajex.Api/Controllers/AuthController.cs` |
| Document Generation | `PDFsharp-MigraDoc` (`6.2.4`) with embedded TTF fonts (`Documents/Fonts/*.ttf`), custom `XlsxWriter`, `CsvExport`, Tally XML serializer | `backend/src/Rajex.Infrastructure/Rajex.Infrastructure.csproj`, `backend/src/Rajex.Infrastructure/Services/` |
| API Spec & Observability | `Swashbuckle.AspNetCore` (`6.6.2`, disabled in Production via `Swagger__Enabled=false`), RFC 7807 ProblemDetails (`ErrorHandlingMiddleware`), `X-Correlation-Id`, structured JSON logging (`Logging__Format=json`), `/health`, `/health/live`, `/health/ready`, `/metrics` (bearer token gated) | `backend/src/Rajex.Api/Program.cs`, `backend/src/Rajex.Api/Infrastructure/Middleware.cs` |
| Architecture Layers | 3 projects: `Rajex.Domain` (pure domain models & rules, 0 external packages), `Rajex.Infrastructure` (DbContext, 64 migrations, 120 service files), `Rajex.Api` (36 controller files, auth, middleware) | `backend/Rajex.sln` |

### 2.2 Web Frontend (`frontend/`)
| Component | Verified Package / Version | Source Evidence |
|---|---|---|
| Framework | Next.js `15.5.29` (App Router, `standalone` server output) | `frontend/package.json`, `frontend/next.config.ts` |
| UI Runtime | React `19.1.0`, `react-dom` `19.1.0`, TypeScript `^5` | `frontend/package.json` |
| Styling & Typography | Single custom CSS design system (`frontend/src/app/globals.css`, 345 lines; navy/gold theme + light/dark `data-theme` attribute) + landing CSS module (`frontend/src/components/vornlo/vornlo.module.css`); Google Fonts `DM Sans` & `Manrope` via `<link>` in `app/layout.tsx` | `frontend/src/app/globals.css`, `frontend/src/app/layout.tsx` |
| API Transport | Same-origin Next.js rewrite `/api/:path* → ${RAJEX_API_URL}/api/:path*`; in-memory JWT access token + `HttpOnly` refresh cookie (`frontend/src/lib/api.ts`, `auth.tsx`) | `frontend/next.config.ts`, `frontend/src/lib/auth.tsx` |
| Testing & Linting | Playwright `^1.63.0` (`npm run e2e`), ESLint `^9` + `eslint-config-next` `15.5.29`, `tsc --noEmit` | `frontend/package.json` |

### 2.3 Mobile Companion App (`mobile/`)
| Component | Verified Details | Source Evidence |
|---|---|---|
| Framework | Flutter (`sdk: ^3.14.2`; CI runs Flutter `3.50.2` stable) | `mobile/pubspec.yaml`, `.github/workflows/ci.yml` |
| Capabilities | 10 screens under `mobile/lib/screens/`: Login (`login_screen.dart`), Company picker (`company_screen.dart`), Home shell (`home_screen.dart`), Executive Dashboard (`dashboard_screen.dart`), Unified Approvals Inbox (`approvals_screen.dart`, `approval_detail_screen.dart`), Notifications (`notifications_screen.dart`), Field CRM & Retail POS (`crm_pos_screen.dart`), Device sessions (`devices_screen.dart`), App-lock / Biometrics / Screenshot guard (`security_screen.dart`) | `mobile/lib/screens/`, `mobile/lib/api/rajex_api.dart` |
| Mobile Auth | Token-in-body flow (`/api/v1/auth/mobile/login`, `/mobile/refresh`, `/mobile/2fa/verify`), device installation tracking, `flutter_secure_storage`, `local_auth`, pre-login policy endpoint `/api/v1/mobile/config` | `backend/src/Rajex.Api/Controllers/AuthController.cs`, `MobileController.cs` |

### 2.4 Production & CI/CD Setup (Read-Only Inspection)
| Layer | Verified Repository Configuration | Architectural Note |
|---|---|---|
| **CI Pipeline** | `.github/workflows/ci.yml` runs 5 jobs on every push/PR: `backend` (`dotnet build -warnaserror`, full PostgreSQL 16 test suite, NuGet vulnerability scan), `frontend` (`lint`, `typecheck`, `build`, `npm audit`), `mobile` (`flutter analyze`, `flutter test`), `e2e` (live API + Next.js + Playwright 46 specs + Flutter live API test + backup/restore drill), and `deploy` (3-image build + 29-check containerized deploy/rollback test) | Strong automated CI gate. |
| **VPS Production Deploy** | `.github/workflows/deploy-vps.yml` triggers ONLY after `CI` succeeds on `main` (`workflow_run`), deploys the exact CI-tested commit SHA (`DEPLOY_SHA`) to Hostinger KVM 1 VPS (`/opt/pro-erp`), takes and `pg_restore --list`-verifies a pre-migration `pg_dump` before any API rebuild, tags `:prev-backup` images, rebuilds sequentially (`web`, then `api`), waits up to 5 minutes for API container `healthy` (`/health/ready` confirms 0 pending migrations), and verifies `https://vornloerp.com/` & `/login` return HTTP 200 (since 2026-12-27 it also refuses a version that does not fit the database, goes back by itself and asks the sign-in service: `docs/DEPLOYMENT.md` §7) without touching shared `deploy-caddy-1`, `DineCorePOS`, `Connectmee`, or `db` volumes. | **SEC-1 / SEC-2 finding:** The live VPS directory `/opt/pro-erp` uses root `docker-compose.yml` (which lacks `deploy/compose.yml`'s `read_only`, `cap_drop: [ALL]`, `no-new-privileges`, and separate `--migrate-only` container; `ForwardedHeaders__KnownNetworks` and log limits were added on 2026-12-26). |
| **Hardened Reference Stack** | `deploy/compose.yml` + `deploy/Caddyfile` + `scripts/deploy.sh` provide a fully hardened 5-service stack (`db`, one-shot `migrate`, `api`, `web`, `proxy` Caddy 2 with automatic TLS & HSTS, and nightly `backup` sidecar with weekly restore drill). | Tested in CI (`deploy` job), but not yet adopted as the active Hostinger VPS compose topology because `deploy-caddy-1` owns ports 80/443 on the shared host. |

---

## 3. Exact Verified Codebase Census (`bf2336f` vs Stale `MENU_AUDIT.md`)

| Metric | Stale `MENU_AUDIT.md` (`0b1112e`) | Verified Actual (`bf2336f`) | Exact Source Path / Method |
|---|---:|---:|---|
| Menu modules in catalogue | 20 | **20** | `frontend/src/lib/modules.ts` |
| Total menu entries (linked + planned) | 140 | **157** | `frontend/src/lib/modules.ts` |
| Linked menu entries | 117 | **135** (**131** unique `href`s) | 3 shared routes: `supply-chain` (`IM`/`SCM`/`AI`), `boms` (`PP`/`PLM`), `timesheets` (`HR`/`PS`) |
| Unlinked `planned` entries | 23 | **22** | `PM` spare-parts reservation removed in `P2.16` |
| Total Next.js `page.tsx` files | ~184 (178 company + 6 root) | **209** | **6** root + **1** `/c/[companyId]` redirect + **202** company functional pages |
| Orphan company pages (outside `modules.ts`) | 0 | **0** | Every company route matches a `modules.ts` entry (or is the `/c/[companyId]` redirect) |
| Frontend `layout.tsx` / component files | — | **2** layouts / **48** component files | `frontend/src/app/**/layout.tsx`, `frontend/src/components/**/*` |
| Backend controller files | 30 | **36** | `backend/src/Rajex.Api/Controllers/*.cs` |
| Backend controller classes / HTTP actions | 87 classes | **98** classes / **768** `[Http*]` actions | Direct AST/regex scan of all 36 controller files |
| Backend Domain / Infrastructure service files | — | **65** Domain / **120** Service `.cs` files | `backend/src/Rajex.Domain/`, `backend/src/Rajex.Infrastructure/Services/` |
| `RajexDbContext` partials / `DbSet<>` entities | — | **9** partial files / **214** `DbSet<>` | `backend/src/Rajex.Infrastructure/Persistence/RajexDbContext*.cs` |
| EF Core Migrations | ~46 | **64** (+ `RajexDbContextModelSnapshot.cs`) | `20261204081718_InitialSchema` → `20261220113505_P2MaintenanceCostJournal` |
| PostgreSQL integrity-guard triggers | — | **124** distinct `CREATE TRIGGER` names | Summed across `Up()` methods of all 64 migrations |
| RBAC Permissions / Template Roles | 64 perms / 17 roles | **65** permissions / **17** template roles | `backend/src/Rajex.Domain/Identity/Permissions.cs` (`suppliers.bank` added in G3) |
| Optional Company-Switchable Modules | 8 | **8** (`PP`, `QM`, `PM`, `PLM`, `SCM`, `PS`, `TM`, `CRM`) | `backend/src/Rajex.Domain/Organization/ModuleSwitches.cs` |
| Backend Test `.cs` files (excl. `bin/`/`obj/`) | 39 integration | **78** (**61** integration, **15** unit, **2** support) | `backend/tests/Rajex.Tests/` (`297` Fact/PgFact + `25` Theory / `129` InlineData ≈ **426** cases) |
| Frontend Playwright E2E specs | 23 specs | **46** specs (**77** `test()` cases) | `frontend/e2e/*.spec.ts` (covers **113 / 131** unique company menu routes + all **6** root routes) |
| Mobile Dart source / test files | — | **26** lib `.dart` / **8** test `.dart` | `mobile/lib/`, `mobile/test/` |

---

## 4. Global Shell & UX Infrastructure Audit

Inspected source files: `frontend/src/app/layout.tsx`, `frontend/src/app/c/[companyId]/layout.tsx`, `frontend/src/components/CommandPalette.tsx`, `frontend/src/components/NotificationBell.tsx`, `frontend/src/lib/modules.ts`, `frontend/src/lib/format.ts`, `frontend/src/lib/auth.tsx`, `frontend/src/app/globals.css`.

| Shell Capability | Status | Exact Implementation Evidence | Identified Gap / Limitation |
|---|---|---|---|
| **Company Selector** | **Existing and verified** | `layout.tsx` L160–165 (`#company-select`) lists `me.companies` and routes to `/c/${target}/dashboard`. Multi-company creation & landing picker at `/companies`. | None for web switching. |
| **Branch / Plant Selector** | **Partial** | `CompanyContext` loads `branches` (`layout.tsx` L45). Branch-restricted users are server-enforced via `Actor.BranchScope`. Per-screen branch dropdowns exist on Dashboard (`dashboard/page.tsx` L83–88), reports, and document forms (`BranchSelect`). | **No global top-bar Branch/Plant selector** that persists context across list/transaction screens (intentionally deferred in `ENTERPRISE_UPGRADE.md` §5–6 until all list APIs accept a universal branch filter). |
| **Financial Year Selector** | **Partial** | `layout.tsx` L55–63 & L166–170 fetches `/financial-years` (when user has `company.view`) and displays a read-only `.context-chip` (`FY {code}`, with `.context-chip-warn` if `Closed`) for the FY containing today's date. | **Read-only context chip only** — cannot switch active FY globally from the header; hidden on narrow viewports (`.hide-sm`) and hidden for users lacking `company.view`. |
| **Global Search / Command Palette** | **Partial** | `CommandPalette.tsx` (`Alt+G` / `Ctrl+K` modal, Tally `F4–F9` instant voucher hotkeys, `?` shortcuts modal) filters all permission-allowed, module-enabled screens plus 11 quick voucher creation entries by label, module code, and keywords. Sidebar also provides live `#nav-filter` input (`layout.tsx` L121–124). | Searches **menus & quick actions only** — does **not** perform global record/entity search (e.g., find PO number, invoice, customer GSTIN, or SKU). Button has `.hide-sm` on mobile widths. |
| **Notifications** | **Existing and verified** | `NotificationBell.tsx` polls `${c.base}/notifications/summary` every 60s and on route changes (plus `rajex:notifications-changed` custom event), shows unread count (`99+` cap) and 5 latest items. Dedicated `/c/[companyId]/notifications` page offers Unread/All tabs, pagination, mark-read/read-all, per-user email opt-in, and SMTP outbox status (`pending`/`sent`/`failed`). | Email channel depends on runtime `Email__Smtp__*` env config; no editable notification templates. |
| **Approvals (Global Inbox)** | **Partial** (Backend + Mobile built; Web unified inbox missing) | Backend `ApprovalsController.cs` (`/api/v1/companies/{id}/approvals`) provides a unified cross-document approval list, detail view, approve, and reject API consumed by the **Flutter mobile app** (`approvals_screen.dart`, `approval_detail_screen.dart`). Web Dashboard (`dashboard/page.tsx` L13–20, L101–112) shows counts per pending queue linking to per-module pages. | **Web app has zero calls to `/approvals`** and no dedicated Web Approvals Inbox page. Furthermore, `dashboard/page.tsx`'s `APPROVAL_PATH` (20 kinds) and mobile `RajexApi.approvalKinds` (15 kinds) do not include newer approval workflows (`payment-proposals`, `po-amendments`, `supplier-bank`, `purchase-contracts`, `sales-contracts`, `standard-costs`, `engineering-changes`, `service-contracts`, `timesheets`). |
| **Help / SOP / Onboarding** | **Partial** (Keyboard shortcuts only) | Top bar `?` button (`CommandPalette.tsx` L130–131, L171–196) opens a "Tally-style Keyboard Shortcuts" reference modal (`Alt+G`, `F4–F9`, `?`). | **No contextual Help panel, SOP viewer, field tooltips/guides, or user manual link** in the shell. |
| **User Profile, Security & Theme** | **Existing and verified** | Top bar shows `me.user.fullName` linking to `/account` (Signed-in devices/sessions with revoke-one & revoke-others, TOTP 2FA enrol/disable/recovery codes, change password), Theme `<select>` (`system`/`light`/`dark`, pre-paint anti-flash inline script in `app/layout.tsx` L12), and `Sign out` button. | Profile link and theme selector carry `.hide-sm` on small viewports (accessible via `/account` or `/companies`). |
| **Localization & Currency** | **Partial** (Multi-currency FI exists; UI locale hardcoded) | `FI/CO → Multi-currency & Forex` (`/currencies`) supports foreign currencies, dated exchange rates, and realized forex gain/loss journals. UI formatting in `frontend/src/lib/format.ts` uses `en-IN` (`12,34,567.89`, `₹`). | **No language/locale switcher or i18n framework** (`0` i18n hits across `frontend/src/`); `<html lang="en-IN">` and `₹` currency symbol are hardcoded across formatting helpers and UI labels. |
| **Sidebar, Breadcrumbs & Mobile Nav** | **Existing and verified** | Collapsible grouped sidebar (`vornlo-sidebar-collapsed`, `vornlo-nav-closed` persisted in `localStorage`), permission + module-switch filtered via `visibleModules()`, module launcher (`/modules`), dynamic breadcrumbs (`Company / Module / Screen / New|Details`, `layout.tsx` L182–191), skip-to-content link, `aria-expanded` / `aria-current`, responsive drawer (`menuOpen` + `.scrim` + `☰`) with CSS breakpoints at `1100px`, `900px`, `640px`. | Top-bar utility controls (`FY` chip, `All modules`, `Go To…`, `?`, `Theme`, user link) hide below small breakpoint via `.hide-sm`. |

---

## 5. Exact Baseline Audit Findings by Status Category

### 5.1 Existing and Verified (Core Strengths at `bf2336f`)
- **Accounting & Controlling (FI/CO):** Full double-entry GL, Chart of Accounts, manual/opening/auto-reversing accrual journals (`P2.9`), maker-checker approval + DB immutability triggers, open-item GL account reconciliation (`P2.14`), maintenance-cost-to-GL journal booking (`P2.18`), profit centres & internal orders, budgets with revisions & BvA, bank reconciliation (CSV import + auto-match), contra vouchers, fixed assets (capitalisation, transfer, impairment, disposal, depreciation, tax blocks) + physical asset verification (`P2.10`), year-end closing, multi-company consolidation, cash/bank book (`P2.1`), and financial ratios (`P2.8`).
- **Tax & Compliance (India):** Configurable effective-dated GST slabs and TDS sections (no hardcoded statutory rates), CGST/SGST/IGST & place of supply, tax-inclusive sales pricing, TDS on supplier bills + TDS challans + customer receipt TDS, GSTR-1/3B JSON & GSTR-2B CSV reconciliation, and e-Invoice/e-Way Bill provider interface (`UnconfiguredGstPortalProvider` fails closed with HTTP 503; never simulated).
- **Procure-to-Pay (MM):** Suppliers + masked/maker-checker supplier bank accounts (`G3`), PRs, formal multi-vendor RFQs with weighted technical/price scoring (`P2.15`), supplier quotations & comparison, framework purchase contracts, POs + versioned maker-checker PO amendments (`P2.4`), GRNs, 3-way matched supplier invoices with duplicate bill detection & price variance, supplier payments + advance adjustments (`G4`), batch payment proposals (`P2.2`), vendor statement reconciliation (`P2.12`), supplier debit notes/returns, landed costs, and supplier evaluation scorecard.
- **Order-to-Cash (SD):** Customers with credit-limit locking, price lists, quotations, sales contracts, sales orders, deliveries + pick lists & packing validation (`P2.5`), tax invoices (PDF + print), customer receipts, escalating dunning & collection follow-up (`P2.3`), credit/debit notes, refunds, retail POS counter, and sales margin report (`P2.7`).
- **Inventory & Manufacturing (IM / PP / MES / QM / PM):** Multi-warehouse Weighted Average / FIFO stock engine (never negative), quality-hold & blocked stock types (`G2`), batch/expiry & serial tracking, ABC cycle counting, one- and two-step (in-transit) transfers, hard stock reservations across sales orders, production orders & maintenance work orders (`P2.16`), multi-level BOMs with circularity checks & multi-level MRP (`P2.6`), production orders with hold/resume/reschedule (`G6`) and single-step backflush (`P2.6`), work centres, routings, shop-floor confirmations & OEE dashboard, standard costing roll-up & variance (`P2.13`), batch genealogy, production yield & WIP, rejection rate reports (`P2.17`), full QM (plans, incoming/in-process/final lots, usage decisions driving stock types, NCR/CAPA, gauges/calibration), and PM (equipment, preventive plans, breakdown/corrective work orders, stock spares issue `G5`, cost-to-GL `P2.18`, MTTR/MTBF).
- **HR & Payroll:** Employee master with `hr.personal`-gated PII/bank fields (excluded from audit logs), attendance & locked months, leave ledger, shifts/roster, weekly timesheets with 2nd-person approval, training records, configurable pay components/slabs, maker-checker payroll runs posting branch-wise GL journals, advances, reimbursements, PF ECR & ESI return exports (`P2.11`), provisions (gratuity/leave/bonus), and full-and-final settlements.
- **Administration & Security:** Multi-company isolation (`404` before model validation), 65 permissions, 17 template roles, TOTP 2FA + device session management, approval workflow rules, bulk CSV import, Tally XML exchange, append-only audit log, module switches, and system health diagnostics.

### 5.2 Partial Capabilities (Built Core, Named Gaps Remaining)
1. **EXEC Overview (`dashboard`):** Financial, sales, purchase, inventory, tax, budget, branch, and approval counts are live; **production, quality, and maintenance KPIs** remain on their module overviews rather than the main Executive Dashboard (`modules.ts` L30).
2. **Global Shell:** Branch selector (per-screen only), Financial Year (read-only chip), Global Search (menus/vouchers only, no record search), Help (`?` shortcuts only), Localization (`en-IN` hardcoded), Web Approvals Inbox (Dashboard summary links only; missing unified inbox and newer approval kinds).
3. **FI/CO Controlling:** Profit centres, cost centres, internal orders, and standard cost benchmarks are live; **cost allocation cycles**, **CO-PA**, **sub-ledger-only period close**, and **standard-cost absorption postings** are not built.
4. **IM / WM:** Warehouse bins exist as master data and pick-list guidance, and stock transfers/in-transit/pick-pack work; **bin-level stock balances** (`stock_balances` is item × warehouse), **putaway tasks**, **handling units**, **batch-aware quality hold**, and **cycle counting of batch/serial items** are not built.
5. **PP / MES / SCM:** Multi-level MRP, routings, confirmations, backflush, hold/reschedule, demand forecasting, and lead-time monitoring are live; **finite capacity planning**, **production scheduling**, **time-phased/lot-sized MRP auto-conversion**, **S&OP**, **shift-wise yield**, **serial genealogy**, and **machine/IoT ingestion** are not built.
6. **QM / PM:** Full inspection/NCR/CAPA/calibration and preventive/breakdown/spares/GL-cost flows are live; **AQL sampling tables**, **supplier complaint linked to NCR**, and **counter-based (running-hours) PM** are not built.
7. **HR:** Core HR, payroll, statutory PF/ESI files, shifts, timesheets, training, provisions, and F&F are live; **statutory TDS Form 24Q/16/PT returns**, **payroll income-tax calculation**, **bonus/arrears**, **biometric/overtime**, **performance appraisals**, **recruitment/ATS**, and **Employee Self-Service (ESS)** are not built.
8. **ADM Governance & Module Switches:**
   - **Static SoD Audit Matrix:** Runtime maker-checker (`EnsureNotMaker`) is enforced, but `UserAdminService` performs zero static SoD conflict checking across custom roles or multi-role user assignments (and template roles `Engineering` and `HR` bundle manage+approve permissions).
   - **Module-Switch API Segment Coverage:** `ModuleSwitches.cs` checks `segments[4]` against 10 segments (`manufacturing`, `job-work`, `quality`, `maintenance`, `engineering-changes`, `supply-chain`, `projects`, `transport`, `crm`, `service-contracts`), leaving post-PR #15/#16 routes `standard-costs`, `material-reservations`, and `reports/{batch-genealogy,production-yield,rejection-rate,standard-cost-variance}` unblocked by `403 module.disabled` when `PP` or `QM` is switched off (RBAC permissions still apply).
   - **Audit Log UI Filter:** `audit/page.tsx` dropdown lists only 10 Phase-1 entity types (while "All" and query parameters return all entity types).
   - **Document Numbering UI:** `DocumentSequence` works per branch/FY, but has no editable prefix/format configuration screen (`settings/page.tsx` L110 is informational text only).
   - **System Health Backup Status (`SEC-5`):** Reports `Unknown` unless host backup jobs mount `Backup:StatusFile` / `Backup:DrillStatusFile` into the API container.
9. **External Integrations (Honest Configuration Status):**
   - E-Invoice / E-Way Bill: interface + readiness check + attempt log implemented; `UnconfiguredGstPortalProvider` fails closed (`503`).
   - Bank Feeds / Bulk NEFT-RTGS Files: CSV bank statement import works; live banking provider (`UnconfiguredBankingProvider`, `503`) and bank-specific NEFT/RTGS payment files are not connected.
   - SMTP Email: `SmtpEmailSender` implemented; disabled unless `Email__Smtp__*` env vars are configured.
   - AI Assistant: rule-based in-app query & draft-PR engine; no external LLM or OCR/document extraction service is connected.

### 5.3 UI Only
- **None (0 screens).** Direct inspection of all 209 `page.tsx` files confirms zero fake, hardcoded-data, or unbacked UI screens.

### 5.4 Backend Only (Endpoints Without Dedicated Web UI)
| Backend Controller & Routes | Consumed By | Status / Audit Note |
|---|---|---|
| `ApprovalsController` (`/api/v1/companies/{id}/approvals`, `/{kind}/{id}`, `/approve`, `/reject`) | **Flutter mobile app** (`mobile/lib/api/rajex_api.dart`) | **Backend + Mobile only** — zero references in `frontend/src/`; Web lacks a unified global Approvals Inbox screen. |
| `MobileController` (`/api/v1/mobile/config`) | **Flutter mobile app** | Intentional mobile-only pre-login policy endpoint (`MinimumAppVersion`, `RequireAppLock`, `AllowScreenshots`). |
| `AuthController` mobile routes (`/api/v1/auth/mobile/login`, `/mobile/refresh`, `/mobile/2fa/verify`) | **Flutter mobile app** | Intentional mobile token-in-body authentication endpoints. |
| `Monitoring` endpoint (`/metrics`) | Internal Prometheus scraper (`METRICS_TOKEN`) | Intentional ops-only endpoint not exposed through Caddy. |

### 5.5 Missing Capabilities (Zero Code in Domain, Services, Controllers, or UI)
- **MM:** Service Procurement Master & Service Entry Sheets (SES).
- **WM:** Bin-level stock balances, putaway tasks, handling units, warehouse performance dashboard.
- **PP:** Finite capacity planning, production scheduling board.
- **ADM:** Static SoD conflict matrix/report, API key management, editable notification templates, custom document-numbering prefix editor, background jobs / error log viewer, multi-language i18n switcher.
- **FI/CO:** Cost allocation cycles, CO-PA profitability analysis, sub-ledger-specific period closing.
- **HR:** Recruitment / ATS, Employee Self-Service (ESS), Performance appraisals.
- **RPT:** Ad-hoc custom Report Builder.
- **QM / PM / SCM / PLM / PS / TM / CRM / AI:** AQL sampling tables, counter-based PM, S&OP, Supplier collaboration portal, PLM document/drawing management, PS resource capacity planning, TM route/load optimisation, CRM field technician scheduling, AI document/invoice extraction & LLM Q&A.

### 5.6 Blocked / Unverifiable (Environment & Live Production Boundary)
1. **Live Hostinger VPS (`https://vornloerp.com`) & Production Database State:** Not reachable or probed during this read-only repository audit; live container health, actual `.env` / `docker-compose.override.yml` contents, live `deploy-caddy-1` Caddyfile rules, and live backup file mounts (`SEC-5`) remain **Blocked / Unverifiable** from this session.
2. **External Portal & Email Delivery:** Live NIC/GSP e-Invoice/e-Way Bill APIs, live bank APIs, and production SMTP delivery cannot be verified without company-approved external credentials.
3. **18 Web Screens Without Playwright UI E2E Specs:** While all 18 have backend integration test coverage and real frontend implementations, browser-level UI E2E automation has not yet been added for:
   - `FI/CO`: `/currencies`
   - `TAX`: `/reports/gst-compliance`
   - `MM`: `/supplier-debit-notes` (`new`, `[id]`), `/reports/supplier-scorecard`
   - `SD`: `/price-lists`, `/customer-notes` (`new`, `[id]`), `/pos`
   - `IM`: `/inventory/slow-moving`, `/inventory/batch-expiry`
   - `WM`: `/warehouse-bins` (API-called in `pick-pack.spec.ts`, no UI navigation)
   - `PP`: `/job-work`
   - `QM`: `/ncrs` (`[id]`)
   - `SCM`: `/lead-times`
   - `RPT`: `/reports/cost-centres`, `/reports/interest-calculation`
   - `ADM`: `/workflows`, `/import`, `/audit`

### 5.7 Optional Modules (Baseline Classification)
- **Built & Switchable via `ADM → Module switches`:** `CRM` (Leads, Service Tickets, Service Contracts), `PS` (Projects, Milestones, WBS, Project Timesheets), `PLM` (BOM Revisions, Engineering Changes), `TM` (Carriers, Shipments & POD, Carrier Performance).
- **Absent / Awaiting Business Approval:** `EHS` (Environment, Health & Safety — absent), `DMS` (Enterprise Document Management System — generic entity file attachments exist via `AttachmentsController` & `Attachments.tsx`, but no folder/version/retention/drawing DMS).

---

## 6. Key Production Hardening & Security Findings Summary

| ID | Finding | Source Evidence | Risk / Impact |
|---|---|---|---|
| **SEC-1** | VPS deploy uses root `docker-compose.yml` instead of hardened `deploy/compose.yml` | `.github/workflows/deploy-vps.yml` L96, L189–199 vs `docker-compose.yml` vs `deploy/compose.yml` | Production containers run without `read_only`, `cap_drop: [ALL]`, `no-new-privileges`, or isolated `--migrate-only` step (added in the root file on 2026-12-26: log rotation, and the first three for web and api; in the deployment script on 2026-12-27: the last one). |
| **SEC-2** | Root `docker-compose.yml` omits `ForwardedHeaders__KnownNetworks` / `ForwardLimit` | `docker-compose.yml` L23–32 vs `Program.cs` L156–169 vs `deploy/compose.yml` L42–43 | Behind shared `deploy-caddy-1`, `X-Forwarded-For` is ignored (loopback default), causing rate limits and audit-log IPs to collapse to the proxy/Docker bridge IP. **Set in the root file since 2026-12-26.** |
| **SEC-3** | No static Segregation-of-Duties (SoD) conflict matrix or warning on role/user grants | `UserAdminService.cs` L146–171, `Permissions.cs` L155, L163 | Relies solely on runtime `EnsureNotMaker`; admins can assign toxic permission combinations without audit visibility. |
| **SEC-4** | `AuthProvider` calls `POST /api/v1/auth/refresh` unconditionally on mount | `frontend/src/lib/auth.tsx` L36–38 | Anonymous visits to public `/` and `/login` emit an expected `401 Unauthorized` network request on every page load (functional impact: none; observability noise). |
| **SEC-5** | Backup visibility in System Health defaults to `Unknown` without host status-file mount | `SystemController.cs` L70–87, `docker-compose.yml` | Operators cannot verify nightly backup / restore drill freshness from the UI until `Backup:StatusFile` and `Backup:DrillStatusFile` are configured and mounted. |
| **MOD-1** | `ModuleSwitches.cs` omits post-PR #15/#16 optional route segments | `ModuleSwitches.cs` L11–21 vs `StandardCostsController.cs`, `MaterialReservationsController.cs`, `ManufacturingReportsController.cs` | Disabling `PP` or `QM` hides these pages from the menu, but direct API calls to `standard-costs`, `material-reservations`, and `reports/{batch-genealogy,production-yield,rejection-rate,standard-cost-variance}` bypass `403 module.disabled` (RBAC still enforced). |
