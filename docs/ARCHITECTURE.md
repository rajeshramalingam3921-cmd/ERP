# Architecture

## Overview
```
Browser ──► Next.js (web, :3000) ──/api/*──► ASP.NET Core API (:8080) ──► PostgreSQL
Flutter app (planned) ───────────────────────► same API (refresh token in request body)
```
The browser only talks to the web origin; `/api/*` is proxied to the API. This keeps the refresh-token cookie
same-origin (`HttpOnly; Secure; SameSite=Strict; Path=/api/v1/auth`). The access token is held in memory only.

All business rules live in the API. The web (and future mobile) clients are untrusted: every permission,
company/branch scope and accounting rule is enforced on the server, and the most critical ledger rules are
enforced a second time by PostgreSQL triggers.

## Backend layers
- **Rajex.Domain** — entities, the permission catalogue and template roles, pure rules (`JournalRules`,
  `FinancialCalendar`, `DefaultChartOfAccounts`). No I/O; unit-tested directly.
- **Rajex.Infrastructure** — `RajexDbContext` (snake_case, `numeric(18,2)` for every amount, check constraints,
  unique indexes), migrations, and services (`JournalService`, `ReportService`, `CompanyService`, …).
- **Rajex.Api** — thin controllers, JWT auth, `[CompanyAccess]` filter, error mapping to RFC 7807 problem
  responses, correlation IDs, security headers, rate limiting, Swagger.

## Multi-tenancy and authorization
- Every company-owned table has `company_id`; every company endpoint is `/api/v1/companies/{companyId}/…`.
- `[CompanyAccess]` resolves an `Actor` (user, company, permissions, branch scope, approval limit) from the
  database on each request. A user without access gets **404**, so company IDs cannot be probed.
- Services call `actor.Require(permission)` and filter by `actor.CompanyId`; references (accounts, branches,
  cost centres) are validated to belong to the same company.
- Roles are company-scoped; a grant may be limited to one branch. Deactivation/removal takes effect immediately
  and revokes refresh tokens.

## Ledger design
- Journal lifecycle: `Draft → PendingApproval → Posted → Reversed`, or `Cancelled` before posting.
- Maker-checker (per company setting): the approver must differ from creator and submitter; role approval
  limits cap the value an approver may approve. Approval posts in the same transaction.
- Posting: row lock on the journal (`FOR UPDATE`), shared lock on the period (`FOR SHARE`, so a concurrent
  period close waits), validation, gap-free number from `document_sequences`
  (`{prefix}/{branch}/{FY}/{n}`, e.g. `JV/HO/2026-27/000001`), status update — one transaction.
- Idempotency: `Idempotency-Key` header on create (unique per company); posting/approval/reversal are
  idempotent state transitions, so retries and double-clicks never double-post.
- Corrections: posted journals are never edited or deleted. Reversal creates an offsetting posted journal
  linked both ways.
- **Database triggers** (migration `LedgerIntegrityGuards`): reject inserting non-draft journals; reject
  any change to posted journals except marking them reversed; reject posting unless lines balance, match
  totals and fall in an open period of an open year; reject changes to lines of non-draft journals; make
  `audit_logs` append-only (no UPDATE/DELETE/TRUNCATE).

## Purchasing (Phase 2)
- **Documents:** supplier → purchase requisition → purchase order → goods receipt (GRN) → supplier invoice →
  supplier payment. Each document has its own lifecycle (`Draft → PendingApproval → Approved/Posted →
  Closed/Cancelled`), a gap-free number from the branch sequence (`PR/`, `PO/`, `GRN/`, `PI/`, `PV/`) and
  `Idempotency-Key` support on create. Company settings decide whether requisitions/POs and payments need a
  second approver; role approval limits apply to `purchase.approve` and `payments.approve` as well.
- **Accounting:** posting a document creates a system journal in the same transaction (`SourceType` = the
  document type), so the ledger and documents cannot diverge. System journals can only be undone by
  cancelling their source document, which posts a linked reversal.

  | Event | Entry |
  |---|---|
  | GRN posted | Dr PO-line account / Cr 2160 Goods received not invoiced (at PO rate) |
  | Invoice posted | Dr 2160 (GRN value cleared) ± 5210 price variance, Dr direct expense lines, Dr input CGST/SGST/IGST / Cr supplier payable |
  | Payment posted | Dr supplier payable / Cr bank or cash (unallocated part remains a supplier advance) |

- **Sub-ledger:** journal lines carry `party_type`/`party_id`. Any line on a Payable-subtype account must name a
  supplier of the same company, so the supplier ledger and aging always reconcile to the control account
  (the aging report shows that reconciliation).
- **Three-way match:** an invoice line references a posted GRN line. Hard rules (reject): GRN not posted,
  different supplier/branch, quantity above received-not-invoiced. Soft rules (route to approval by another
  user): rate outside the company tolerance %, GST rate or intra/inter-state treatment differing from the PO.
- **Duplicate bills:** supplier invoice numbers are normalised and unique per supplier among non-cancelled
  invoices (filtered unique index + friendly pre-check).
- **Concurrency:** posting/cancelling locks rows with `SELECT … FOR UPDATE` in a fixed order (invoice → GRNs →
  POs; GRN → PO), so concurrent receipts, bills or payments cannot consume the same quantity or outstanding
  twice.
- **Database triggers** (migration `PurchasingIntegrityGuards`) reject direct changes to approved/posted
  purchase documents, their lines and payment allocations, except the controlled status/quantity updates the
  services perform.

## Reports
Purchasing reports (payables aging, supplier ledger, GRNI, PO variance) are computed the same way.
All reports are computed on demand from posted ledger lines (`Posted` + `Reversed` journals); nothing is
cached, so they reconcile with the ledger by construction. The balance sheet shows unclosed profit as
"prior years" and "current year" lines. A formal year-end transfer to retained earnings is not yet
implemented (see STATUS.md).

## Security controls (implemented)
PBKDF2 password hashing (ASP.NET Core Identity hasher), password policy, account lockout, generic login
errors with timing equalisation, refresh-token rotation with reuse detection (revokes the token family),
rate limiting, input validation, parameterised SQL only, CSV formula-injection escaping, security headers,
HSTS outside development, non-root containers, secrets only from environment.
