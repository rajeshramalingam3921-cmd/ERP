# Project status

_Last updated: 2026-12-04 — end of Phase 1._

## 1. Starting point (repository inspection)
The repository was **empty** (no commits, no files; the remote had no branches). There was no existing code,
database, data or configuration to preserve, so no backup was required before starting. The prescribed stack
was adopted as specified.

## 2. Phase 1 — Foundation: delivered

| Area | Delivered |
|---|---|
| Organisation | Companies (GSTIN/PAN/state, FY start month, approval setting), branches, departments, financial years with auto-generated monthly periods, period close/reopen, year close |
| Numbering | Gap-free, branch- and FY-scoped document sequences |
| Identity | Users, bootstrap admin, company-scoped roles (4 templates + custom), 16 permissions, branch-scoped grants, approval limits, last-admin protection |
| Auth | Login, rotating refresh tokens with reuse detection, logout, change password, lockout, rate limits |
| Chart of accounts | Hierarchical groups/ledgers, Indian starter chart (incl. GST input/output and TDS ledgers), functional subtypes, cost/profit centres |
| General ledger | Journals with draft → submit → approve (maker-checker) → post, reject, cancel, reverse; opening-balance journals; idempotency; source references |
| Reports | Trial balance (opening/period/closing), account ledger with running balance and drill-down, profit & loss, balance sheet, dashboard; CSV export; print-to-PDF |
| Audit | Append-only audit log for all sensitive actions, viewable per record |
| Web UI | All of the above, responsive (desktop/tablet/phone), light/dark themes, keyboard-friendly forms |
| Ops | Dockerfiles, Compose stack, CI workflow, backup/restore/verify scripts |

## 3. Verification actually performed (this session)

| Check | Result |
|---|---|
| `dotnet build -warnaserror` | 0 warnings, 0 errors |
| Backend tests (`dotnet test`) on PostgreSQL 16 | **53 passed, 0 failed** |
| `npm run lint`, `npm run typecheck`, `npm run build` | Pass |
| Playwright e2e against production-mode API + built web (desktop + Pixel 7) | **4 passed** |
| Migrations applied to fresh databases | Pass (every test run + e2e + Compose) |
| Docker images built; `docker compose up` (db + api + web healthy, login via proxy) | Pass |
| Backup → restore into new DB → integrity verification | Pass (row counts identical, triggers intact) |
| NuGet vulnerable-package scan | None |
| `npm audit --omit=dev` | 0 vulnerabilities (PostCSS pinned via `overrides`, see below) |
| GitHub Actions workflow | **Not executed yet** — written, but not run on GitHub |

Integration tests cover: authentication and lockout, refresh-token reuse detection, company and branch
isolation, RBAC, maker-checker, approval limits, idempotent creation under concurrency, concurrent posting,
gap-free numbering, closed-period rejection, reversals, direct-SQL tampering being rejected by the database,
audit trail, and trial balance / P&L / balance sheet / ledger / dashboard reconciliation.

## 4. Known limitations and decisions to revisit
- **Year-end closing entries** are not generated. The balance sheet shows unclosed prior-year profit
  separately, which keeps it balanced; a formal transfer to Retained Earnings should come with Phase 5/7.
- **Exports:** CSV only. Excel (.xlsx) and server-generated PDF are not implemented; PDF is via browser print.
- **Bank reconciliation, AP/AR sub-ledgers, payment/receipt/contra vouchers, credit/debit notes, cash-flow
  statement** belong to Phases 2–3 (they need supplier/customer masters).
- **Notifications** (pending approvals) are shown on the dashboard only; no email/push yet.
- **Large ledgers:** the account ledger returns at most 5,000 lines per request; pagination needed for very
  large accounts.
- **PostCSS override:** Next.js 15 bundles a PostCSS with published advisories; we pin `postcss@^8.5.34`
  through npm `overrides` instead of a breaking upgrade to Next 16. Revisit when upgrading Next.js.
- **Forwarded headers:** `KnownProxies` is cleared so the API trusts `X-Forwarded-*` from any source; restrict
  it to the real reverse proxy before production (it affects rate limiting by IP and audit IPs).
- **Password reset by email** is not implemented (needs an email provider); administrators can re-add users.
- **Multi-factor authentication** is not implemented.

## 5. Remaining phases (not started)
2. Purchase & AP — suppliers, requisitions, POs, GRN, supplier invoices, three-way match, payments
3. Sales & AR — customers, quotations, orders, delivery, invoices + PDF, receipts, credit notes
4. Inventory — items, warehouses, stock movements, valuation (weighted average/FIFO), stock accounting
5. GST & TDS — effective-dated tax configuration, registers, reconciliation; e-invoice/e-way bill via an
   authorised provider (requires real credentials; submissions must not be simulated)
6. HR/Payroll and fixed assets
7. Advanced MIS, Excel/PDF exports, notifications, external integrations
8. Flutter mobile apps, deployment automation, monitoring, production readiness review

Each phase should follow the same pattern used in Phase 1: migrations → services with server-side rules →
API → UI → integration + e2e tests → docs.

## 6. Production readiness checklist (open items)
- [ ] Managed PostgreSQL with automated backups and a scheduled restore drill
- [ ] Secrets in a secret manager; rotate the JWT signing key procedure documented
- [ ] TLS termination + `KnownProxies` configured; HSTS verified
- [ ] Central logging/monitoring and alerting (health endpoint exists at `/health`)
- [ ] CI run green on GitHub; staging environment; release process
- [ ] Phases 2–8 complete and verified; GST/TDS rules verified against current official requirements
