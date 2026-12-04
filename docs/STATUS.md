# Project status

_Last updated: 2026-12-04 — end of Phase 2 (Purchase & Accounts Payable)._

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

## 3. Phase 2 — Purchase & Accounts Payable: delivered

| Area | Delivered |
|---|---|
| Supplier master | Code, legal name, GSTIN/PAN with format + checksum validation, state, payment terms, credit days, MSME flag, payable account (must be a Payable-subtype ledger), duplicate-GSTIN prevention, deactivate/reactivate |
| Purchase requisitions | Draft → submit → approve/reject (maker-checker per company setting) → closed/cancelled; branch-scoped; quantities tracked against POs |
| Purchase orders | Created standalone or from an approved requisition (cannot exceed requisitioned quantity); GST rate per line, intra/inter-state (CGST+SGST vs IGST) from branch and supplier states; approval with role approval limits; short-close when partly received; cancel releases requisition quantities |
| Goods receipts (GRN) | Against an approved PO, quantity ≤ open quantity, posting creates **Dr expense/asset / Cr GR-not-invoiced (2160)** journal with supplier party; cancel posts a reversal (blocked once invoiced) |
| Supplier invoices | PO-matched lines (against posted GRN lines) and direct expense lines; GST input credits (CGST/SGST/IGST); **three-way match** — hard stops: GRN not posted, different supplier/branch, over-invoicing; exceptions needing a second approver: rate outside tolerance %, GST rate or tax type differing from the PO; **price-variance** posting to 5210; payable credited with the supplier party |
| Duplicate bill detection | Invoice numbers normalised (case, separators, leading zeros: `INV-0042` = `inv 42`, but `1/23` ≠ `12/3`) and unique per supplier among non-cancelled invoices — enforced by a pre-check **and** a filtered unique index |
| Supplier payments | Modes: bank transfer, cheque, UPI, cash, other, allocation to open invoices (cannot exceed outstanding), unallocated amount kept as an advance; approval per company setting with role limits; **Dr payable / Cr bank** journal; cancel posts a reversal and frees allocations |
| Integrity | Posted documents cannot be edited; cancellation needs approval permission + reason and must follow dependency order (payment → invoice → GRN); row locks prevent double receipt/invoicing/payment under concurrency; idempotency keys on creates; PostgreSQL triggers reject direct-SQL edits of approved/posted purchase documents, their lines and allocations; system journals cannot be reversed through the manual-journal endpoint |
| Sub-ledger | Journal lines carry a party (supplier); payable-account lines must name a supplier, so the supplier ledger reconciles to the control account |
| Reports | Payables aging (0–30/31–60/61–90/90+, with control-account reconciliation), supplier ledger with running balance, goods received not invoiced (GRNI), PO vs receipt vs invoice variance — CSV export |
| Permissions | 9 new permissions (`suppliers.*`, `purchase.*`, `payments.*`) — 25 in total; template roles updated; existing Administrator roles back-filled by the migration |
| Web UI | Screens for all of the above, plus supplier selection on payable lines in manual journals and purchasing settings (approval switches, price tolerance) |

### Deferred from the Phase 2 module list (not built — no placeholders exist)
- Supplier quotations and quotation comparison
- Purchase returns and debit notes (to be built with Phase 4 inventory, since returns move stock)
- Landed costs (freight/duty apportionment — needs inventory valuation, Phase 4)
- TDS deduction on supplier invoices/payments (Phase 5 — GST & TDS)
- Customer sub-ledger (journal lines currently accept only supplier parties; Phase 3)
- Supplier bank-detail verification, payment files for banks, and cheque printing
- Email/notification of pending purchase approvals (shown on screens only)

## 4. Verification actually performed (this session, end of Phase 2)

| Check | Result |
|---|---|
| `dotnet build -warnaserror` | 0 warnings, 0 errors |
| Backend tests (`dotnet test`) on PostgreSQL 16 | **82 passed, 0 failed** (unit + integration) |
| `npm run lint`, `npm run typecheck`, `npm run build` | Pass |
| Playwright e2e against production-mode API + built web | **6 passed** (4 accounting incl. mobile, 2 purchasing) |
| Migrations applied to fresh databases (4 migrations) | Pass (every test run + e2e database) |
| NuGet vulnerable-package scan (incl. transitive) | None |
| `npm audit --omit=dev` | 0 vulnerabilities |
| Docker images / Compose stack | **Not re-run in Phase 2** (last verified in Phase 1) |
| GitHub Actions workflow | **Not executed** — no run has been registered on GitHub |

Phase 2 integration tests cover: the full PO → GRN → invoice → payment cycle with journal and report
reconciliation (aging totals = payable control balance, GRNI = 2160 balance), three-way-match hard stops and
approval of exceptions by a different user, price-variance posting, duplicate bill rejection, over-receipt and
over-invoicing, cancellation dependency order and reversals, concurrent duplicate invoicing/payment, RBAC and
company isolation on purchasing endpoints, and direct-SQL tampering of posted purchase documents being
rejected by the database. Unit tests cover invoice-number normalisation, GST splitting/rounding, rate tolerance, inter-state detection
and quantity/rate precision.

### Phase 1 verification (recorded at the end of Phase 1)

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

## 5. Known limitations and decisions to revisit
- **Year-end closing entries** are not generated. The balance sheet shows unclosed prior-year profit
  separately, which keeps it balanced; a formal transfer to Retained Earnings should come with Phase 5/7.
- **Exports:** CSV only. Excel (.xlsx) and server-generated PDF are not implemented; PDF is via browser print.
- **Bank reconciliation, AR sub-ledger, receipt/contra vouchers, credit/debit notes, cash-flow statement**
  are not built yet (Phase 3 and later). The AP sub-ledger and supplier payments were delivered in Phase 2.
- **Purchase price variance** goes to a single account (5210). Once inventory exists (Phase 4), variances on
  stocked items should adjust inventory value where stock is still on hand.
- **Purchase reports** are computed on demand and unpaginated; large companies will need paging/filters.
- **Notifications** (pending approvals) are shown on the dashboard only; no email/push yet.
- **Large ledgers:** the account ledger returns at most 5,000 lines per request; pagination needed for very
  large accounts.
- **PostCSS override:** Next.js 15 bundles a PostCSS with published advisories; we pin `postcss@^8.5.34`
  through npm `overrides` instead of a breaking upgrade to Next 16. Revisit when upgrading Next.js.
- **Forwarded headers:** `KnownProxies` is cleared so the API trusts `X-Forwarded-*` from any source; restrict
  it to the real reverse proxy before production (it affects rate limiting by IP and audit IPs).
- **Password reset by email** is not implemented (needs an email provider); administrators can re-add users.
- **Multi-factor authentication** is not implemented.

## 6. Remaining phases (not started)
3. Sales & AR — customers, quotations, orders, delivery, invoices + PDF, receipts, credit notes
4. Inventory — items, warehouses, stock movements, valuation (weighted average/FIFO), stock accounting
5. GST & TDS — effective-dated tax configuration, registers, reconciliation; e-invoice/e-way bill via an
   authorised provider (requires real credentials; submissions must not be simulated)
6. HR/Payroll and fixed assets
7. Advanced MIS, Excel/PDF exports, notifications, external integrations
8. Flutter mobile apps, deployment automation, monitoring, production readiness review

Each phase should follow the same pattern used in Phase 1: migrations → services with server-side rules →
API → UI → integration + e2e tests → docs.

## 7. Production readiness checklist (open items)
- [ ] Managed PostgreSQL with automated backups and a scheduled restore drill
- [ ] Secrets in a secret manager; rotate the JWT signing key procedure documented
- [ ] TLS termination + `KnownProxies` configured; HSTS verified
- [ ] Central logging/monitoring and alerting (health endpoint exists at `/health`)
- [ ] CI run green on GitHub; staging environment; release process
- [ ] Phases 3–8 complete and verified; GST/TDS rules verified against current official requirements
