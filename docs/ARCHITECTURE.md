# Architecture

## Overview
```
Browser ──► Next.js (web, :3000) ──/api/*──► ASP.NET Core API (:8080) ──► PostgreSQL
Flutter app (planned) ───────────────────────► same API (/auth/mobile/*: tokens in the body, device sessions)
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

## Sales and receivables (Phase 3)
- **Documents:** customer → quotation → sales order → delivery challan → sales invoice → customer receipt, plus
  credit/debit notes against a posted invoice. Numbers come from the branch sequence: `QT/`, `SO/` and `DC/`
  at creation, `RV/` at creation, `SI/`, `CN/` and `DN/` only at posting (drafts and held invoices have no
  number, so the tax-invoice series has no gaps from abandoned drafts).
- **Pricing** (`SalesRules.Price`): gross = qty × rate; discount = gross × % rounded to paise; taxable = gross −
  discount; GST per component on the taxable value (`PurchaseRules.Gst`). The place of supply defaults to the
  customer's state and is compared with the branch state (or company state) for CGST+SGST vs IGST. Invoice lines
  linked to an order line or challan line always take price, discount, GST rate and income account from the
  order line; an invoice whose supply type differs from its order is refused.
- **Progress counters:** `sales_order_lines.delivered_quantity` (moved when a challan is dispatched or
  cancelled), `invoiced_quantity` on order and challan lines (moved when an invoice is posted or cancelled).
  Check constraints keep them within the ordered/delivered quantity; drafts never move counters.
- **Credit control:** exposure = the customer's posted receivable balance (+ uninvoiced value of other approved
  orders, for orders). The customer row is locked for the check, so two concurrent orders cannot both use the
  same headroom. Over the limit, an order or invoice goes to `PendingApproval` with a credit-hold note; a user
  with `sales.approve` other than the maker approves it (role approval limits apply).
- **Accounting:**

  | Event | Entry |
  |---|---|
  | Invoice posted | Dr customer receivable (party) / Cr income ledgers (taxable, net of discount) / Cr output CGST/SGST/IGST |
  | Receipt posted | Dr bank or cash / Cr customer receivable (unapplied part remains a customer advance) |
  | Credit note posted | Dr income + Dr output GST / Cr customer receivable |
  | Debit note posted | Dr customer receivable / Cr income + Cr output GST |
  | Any cancellation of a posted document | Linked reversal of its journal |

  Since Phase 4, dispatching a challan also posts Dr COGS / Cr Inventory, and a sales-return credit note adds
  Dr Inventory / Cr COGS at the original dispatch cost (see Inventory below).
- **Sub-ledger:** any journal line on a Receivable-subtype account must name a customer of the same company,
  so customer ledgers and the aging reconcile to the control account.
- **Outstanding** = invoice total + posted debit notes − posted credit notes − posted receipt allocations.
  Credit notes are capped at the outstanding (pending credit notes counted), returns at the billed quantity
  and credited value at the billed taxable value per line.
- **Concurrency:** fixed lock order invoice → customer → challans → orders; challan → order; order → customer;
  note → invoice; receipt → invoices.
- **Database triggers** (migration `SalesIntegrityGuards`, 13 triggers) reject direct changes to
  approved/posted sales documents, their lines, receipt allocations and progress counters beyond the
  controlled updates the services perform.
- **Tax invoice output:** the web app renders a GST tax-invoice layout for print, and the API generates the invoice PDF
  (see "Exports and documents").

## Inventory (Phase 4)
- **Masters:** units (whole/fractional), item categories, items (Stock or Service; SKU, barcode, HSN, GST, rates,
  batch/expiry tracking, reorder level/quantity, inventory/COGS/income/expense ledgers) and warehouses (each
  belongs to a branch; branch scope applies).
- **Stock state:** `stock_movements` is the append-only ledger of every change (signed quantity and value, unit
  cost, batch/expiry, source document type/id/line/number, reversal link, running balance). `stock_balances`
  (per item and warehouse), `stock_batches` and FIFO `stock_layers` (+ `stock_layer_consumptions`) are derived
  state updated in the same transaction.
- **Stock engine** (`StockEngine`, one instance per transaction): `LockAsync` inserts any missing balance rows
  (`INSERT … ON CONFLICT DO NOTHING`) and then takes `SELECT … FOR UPDATE` locks in sorted (item, warehouse)
  order, so concurrent operations serialise without deadlocks. `ReceiveAsync` and `IssueAsync` move stock;
  `ReverseAsync` appends opposite movements (unique `reversal_of_id`) and refuses to reverse an inward movement
  whose stock was already consumed. Negative stock is always refused.
- **Valuation** (company setting, frozen after the first movement): weighted average (issue value proportional,
  full issue takes the remaining value) or FIFO (oldest layer first; consumptions recorded for exact reversal).
- **Accounting:**

  | Event | Journal | Stock |
  |---|---|---|
  | GRN posted | Dr item inventory ledger / Cr GRNI (unchanged from Phase 2) | In at PO rate |
  | Challan dispatched | Dr COGS / Cr Inventory (own journal on the delivery) | Out at issue cost |
  | Sales-return credit note posted | Extra lines Dr Inventory / Cr COGS | Back in at original dispatch cost, batch-wise |
  | Opening stock | Dr Inventory / Cr Opening Balance (3300) | In |
  | Physical count | ± difference against Inventory Adjustments (5110) | ± difference |
  | Stock receipt / issue | Against the chosen ledger (default 5110) | In / out |
  | Stock transfer | None (value stays in inventory) | Between warehouses |
  | Cancellation | Linked journal reversal | Opposite movements |

  Manual and opening journals cannot touch Inventory-subtype ledgers, so the inventory ledgers reconcile with
  stock value (checked on the stock summary report).
- **Database triggers** (migration `InventoryIntegrityGuards`, 15 triggers) keep movements and consumptions
  append-only, freeze posted adjustments/transfers and the stock fields of posted GRNs, challans and notes, and
  freeze item stock settings and the valuation method once stock has moved.

## Tax and compliance (Phase 5)
- **Configuration, not constants.** `TaxConfigService` keeps company tax settings, GST rate slabs and TDS sections
  with effective-dated rate periods; nothing statutory is seeded. `TaxPolicy` applies them to documents (allowed
  rates on the document date, LUT zero-rating, HSN length, registered-supplier rule); `TaxRules` (domain) holds the
  pure rules (GSTIN/state checks, inter-state decision, threshold arithmetic). Every change is audited.
- **GST on documents:** place of supply → IGST or CGST+SGST per line (rounded per component); tax-inclusive sales
  lines back the tax out of the inclusive amount (`SalesRules.Price`). Buyer/supplier GSTIN and treatment are
  snapshotted on posted invoices and bills.
- **TDS:** `TdsService.ComputeAsync` works out the deduction from the section's rate period on the posting date, the
  deductee type/PAN and the threshold rule, using the supplier's posted bills in the financial year; posting
  recomputes it under a supplier row lock. Bills credit the supplier with the net amount and TDS payable with the
  deduction. Challans (Dr TDS payable / Cr bank) take a company-level advisory lock and may not exceed deducted-less-
  deposited (pending approvals included). Customer receipts can carry TDS the customer deducted (Dr TDS receivable).

  | Event | Journal |
  |---|---|
  | Supplier bill with TDS | Dr expense/GRNI + input GST; Cr supplier (total − TDS); Cr TDS payable (party-tagged) |
  | TDS challan posted | Dr TDS payable / Cr bank |
  | Receipt with customer TDS | Dr bank (amount) + Dr TDS receivable; Cr customer (amount + TDS) |

- **Registers** (`TaxReportService`) are built from posted documents; a cancelled document contributes a negative row
  on its reversal journal's date, so each register reconciles with the GST/TDS ledgers for any period
  (GST reconciliation and TDS reports compare them explicitly). CSV export shares `CsvExport` with the other reports.
- **E-invoice / e-way bill:** `EInvoiceService` validates readiness, builds a neutral `EInvoiceDocument` and calls an
  `IGstPortalProvider` inside the invoice's row lock. Results (IRN, acknowledgement, signed QR, EWB number) are stored
  only when the provider returns them; on failure the transaction rolls back and only a `gst_portal_requests` log row
  is saved. The registered provider is `UnconfiguredGstPortalProvider`, which refuses every call
  (`gst_portal.not_configured`, HTTP 503). A real adapter is registered in DI in its place once an authorised provider
  is chosen; it maps the neutral document to the official schema and enforces schema limits. Credentials must come from
  configuration/secret storage, never source control.


## HR, payroll and fixed assets (Phase 6)
- **Personal data:** the employee's personal group (identity numbers, bank details, contact) is returned and
  accepted only with `hr.personal`; salary structures, payroll and payslips need `payroll.*`. Neither personal values
  nor salary amounts are written to the audit log (it records that a change happened). Branch scoping applies to
  employees, payroll lines and assets.
- **Configuration, not constants.** `SalaryService` keeps company pay components with effective-dated rates,
  ceilings, eligibility limits and state-wise slabs; `PayCalculator` (pure) works out a month's pay with proration
  for payable days. Nothing statutory is seeded.
- **Attendance → payroll:** `AttendanceService` builds monthly summaries (payable and loss-of-pay days) from marks,
  approved leave, holidays and week-offs; locking a month freezes it. A payroll run reads only locked months.
- **Payroll runs:** prepare (idempotency key) → recalculate while draft → submit → approve by another user → one
  accrual journal per branch; payments are idempotent and dated on or after the month end; cancellation reverses.

  | Event | Journal |
  |---|---|
  | Payroll approved (per branch) | Dr earning/contribution expense ledgers; Cr deduction and contribution ledgers, Cr employee advances (recoveries, employee-tagged), Cr salaries payable (net, employee-tagged) |
  | Salary payment (per branch) | Dr salaries payable (employee-tagged) / Cr bank |
  | Advance paid | Dr employee advances (employee-tagged) / Cr bank |

- **Fixed assets:** `AssetService` handles capitalisation, transfer (through a clearing ledger), impairment, disposal
  and revision as maker-checker transactions; each posts its journal once and writes append-only
  `asset_book_entries`, from which the register and movement reports are built. `DepreciationCalculator` (pure)
  implements straight line and written-down value with residual value and catch-up of missed months;
  `DepreciationService` runs months, posts one journal per branch and reverses only the latest run. Tax block
  depreciation uses separate dated category rates and posts nothing.

  | Event | Journal |
  |---|---|
  | Capitalisation | Dr asset (cost) / Cr chosen ledger (cost less any depreciation brought in) and Cr accumulated depreciation (brought in) |
  | Depreciation | Dr depreciation expense / Cr accumulated depreciation |
  | Impairment | Dr chosen expense ledger / Cr accumulated depreciation |
  | Transfer between branches | Out: Dr accumulated depreciation + clearing (NBV) / Cr asset; in: Dr asset / Cr accumulated depreciation + clearing |
  | Disposal or sale | Depreciation to the disposal date first; then Dr accumulated depreciation + proceeds ledger (+ loss); Cr asset (+ gain) |

- **Database triggers** (migrations `HrMasters` … `FixedAssets`) keep employment events, the leave ledger and asset
  book entries append-only and guard payslip and depreciation lines once a run leaves draft.

## Executive dashboard (Phase 7)
`MisService.ExecutiveAsync` assembles the dashboard from the existing report services and the same queries they use
(`ReportService` for ledger figures, `SalesReportService`/`PurchaseReportService` for aging, posted sales documents as on the
sales register, posted supplier bills by posting date, stock movements for stock value). Each section is added only when the
actor has the permission of its source report; approval counts only for queues the actor may decide; everything is limited
to the actor's branch scope or the chosen branch. Nothing is cached, so every figure reconciles with its report (covered by
`MisTests`).

## Budgets (Phase 7)
`BudgetService` keeps budgets (`budgets`, `budget_lines`) per financial year and scope (company or branch) with revisions:
a revision is a new row pointing at the one it replaces (`supersedes_id`), so approved figures are never overwritten. Scope
operations take an advisory lock; partial unique indexes allow one open and one approved budget per scope (the approved one
with `NULLS NOT DISTINCT`, created in SQL because EF cannot model two filtered indexes on the same columns). Triggers freeze
submitted budgets. `VersusActualAsync` compares approved budget lines with posted journal lines grouped by ledger and month,
in each ledger's natural sign; budgets post nothing.

## Reports
Purchasing reports (payables aging, supplier ledger, GRNI, PO variance) and sales reports (receivables
aging, customer ledger, sales register, pending orders) are computed the same way. Inventory reports (stock
summary/valuation, movement ledger, availability, slow-moving, batch expiry) are computed on demand from
stock movements and balances.
All reports are computed on demand from posted ledger lines (`Posted` + `Reversed` journals); nothing is
cached, so they reconcile with the ledger by construction. The balance sheet shows unclosed profit as
"prior years" and "current year" lines.

## Year-end closing and cash flow (Phase 7)
`YearEndService` computes, per branch and income/expense ledger, the net of posted journals dated in the year, and posts
one system journal per branch (source type `YearEndClosing`, source id = the `year_end_closings` row) dated on the year end,
under `pg_advisory_xact_lock('year_end', year)`. Requests are idempotent by key; approval is maker-checker; reversal uses
`JournalService.ReverseSystemJournalAsync`, which copies the source type, so reversals are recognised as closing entries too.
`ReportService` filters closing journals with a `ClosingFilter`: none (trial balance, ledger), all (P&L, dashboard trend) or
the as-of year's (balance sheet). `FinancialYearService.CloseYearAsync` refuses a year with unclosed income or expense.
`CashFlowService` builds both methods from the same journal set; because every journal balances within one branch, the
indirect total always equals the change in cash and bank, and the reconciliation flag checks it on every request.

## Bank reconciliation (Phase 7)
`StatementCsv` parses a statement with an explicit column mapping (no guessing); `BankReconciliationService` stores statements
(`bank_statements`, `bank_statement_lines`, amounts signed from the bank's side: deposits positive) in sequence per bank ledger
under `pg_advisory_xact_lock('bank_recon', account)`. A match (`bank_matches` with `bank_match_statement_lines` and
`bank_match_journal_lines`) links statement lines to posted journal lines of that ledger; each line belongs to at most one match
(unique indexes) and a deferred constraint trigger checks at commit that the match balances. The reconciliation statement is
computed on request: an item is cleared at date D when its match's latest line is on or before D, which makes the identity
books − outstanding ledger items + unrecorded statement items − opening difference = statement balance hold for every date.
`IBankingProvider` (default `UnconfiguredBankingProvider`) is the seam for a real bank connection; its errors map to 503/502.

## Exports and documents (Phase 7)
Report endpoints take `format=csv|xlsx|pdf`. The controller runs the normal report service call (so permission, branch scope and
company checks are unchanged), then hands one header and one list of rows to `ReportExport.FileAsync`, which writes CSV
(`CsvExport`, formula-injection escaping), Excel (`XlsxWriter`: a minimal SpreadsheetML package with inline strings, typed numeric and
date cells, styles, frozen header and autofilter) or PDF (`TablePdf` on MigraDoc). The same rows feed all three formats.
`DocumentPdfService` lays out the tax invoice and the payslip; it reads them through `SalesInvoiceService.GetAsync` and
`PayrollService.PayslipAsync`, so the PDF obeys exactly the rules of the screen (including the masking of personal data).
Fonts: `BundledFontResolver` serves DejaVu Sans and DejaVu Sans Bold embedded in `Rajex.Infrastructure`
(`Documents/Fonts`, licence in `Documents/Fonts/LICENSE.txt`), so rendering is identical on every host and needs no system fonts.
PDFsharp/MigraDoc is MIT-licensed; `System.Security.Cryptography.Pkcs` is pinned to 8.0.2 because the version it pulls in
transitively has a published advisory.

## Notifications (Phase 7)
The audit log is the outbox: services already write an audit entry in the same transaction as every change, so nothing in the
request path changed. `NotificationProcessor.RunOnceAsync` (called by `NotificationWorker`, a hosted service) takes
`pg_advisory_xact_lock`, reads audit entries of the last `LookbackMinutes` that are not in `notification_sources`, maps the action
to a rule (approval request with the permission and whether approval limits apply, or a decision), loads the document's current
state (`LoadAsync`, one case per document type), resolves recipients through `PermissionService` (permission, branch scope, approval
limit, never the maker) and inserts `notifications` plus the `notification_sources` row in one transaction. A partial unique index
(`user_id`, `dedup_key`) where unresolved prevents duplicates. Requests are resolved when an entry for the same document shows it is no
longer pending. Once an hour `ScanConditionsAsync` checks stock against reorder levels and `ScanBackupsAsync` the times the backup
service has left for this server (last backup, restore drill and copy outside the server; `BackupMonitor`, also used by System
health; nothing is raised in the first `BackupGraceMinutes`, 120, after a start). E-mail: `IEmailSender` (default
`UnconfiguredEmailSender`; `SmtpEmailSender` when `Email:Smtp:Host` is set) and an `email_messages` outbox drained by
`EmailDispatcher` with `FOR UPDATE SKIP LOCKED`, exponential retry and a failed state. Processed-entry bookkeeping older than a day is pruned.

## Attachments (Phase 7)
- Files attach to journals, requisitions, purchase orders, supplier bills and payments, sales orders, invoices, credit/debit
  notes, customer receipts, stock adjustments, TDS challans and fixed assets. **Access follows the document**: seeing a
  document's files needs the permission that shows the document and access to its branch; adding or removing one needs the
  permission that prepares that kind of document (e.g. `purchase.invoice` for supplier bills). Ids are looked up only in the
  named document type's table and only within the company in the URL.
- `IFileStorage` hides where bytes live. `LocalFileStorage` writes to one directory (temporary file, then move; never
  overwrites); keys are generated by the server (`{company}/{yyyy}/{MM}/{id}`) and validated so they cannot leave the root.
  An object-store adapter can replace it without other changes. Without configured storage, uploads and downloads answer 503.
- Uploads: allow-list of extensions (PDF, PNG, JPEG, XLSX, DOCX, CSV, TXT), **leading bytes must match the extension**, size
  capped while reading (not trusting headers), file name stripped of paths and reserved characters, content type taken from
  the allow-list, never from the browser. The SHA-256 is stored and **checked on every download**; a changed file is refused.
- The file is written before the row, so a failure leaves at most an unreferenced file, never a row without a file. Removal
  is soft (who, when, reason) and audited with uploads (`attachment.added` / `attachment.removed`); a database trigger
  rejects deletes and any change except setting the removal fields once. Downloads are sent as `attachment` with `nosniff`.

## Monitoring (Phase 8)
- Liveness (`/health/live`) never touches dependencies; readiness (`/health/ready`) runs the database, migrations,
  storage, worker-heartbeat and e-mail-outbox checks. Impaired optional parts (attachments, notifications, e-mail) are
  Degraded and keep the instance in service; only the database and schema make it Unhealthy.
- Request metrics are counted in process (`AppMetrics`) and exported with database-derived gauges on `/metrics`
  behind a bearer token; nothing is exposed without configuration. The worker records a heartbeat each cycle.
- Request logs use route templates, not raw paths, so document ids and query strings are not logged. Operations
  procedures: `docs/RUNBOOK.md`.

## Deployment (Phase 8)
- One Compose stack per environment (`deploy/compose.yml`): Caddy terminates TLS and is the only service with published
  ports; web, api, PostgreSQL and a backup sidecar sit on a private network. Containers are read-only, run as non-root
  users with all capabilities dropped. Details: `docs/DEPLOYMENT.md`.
- Schema changes are applied by a one-shot `--migrate-only` run of the new image after a backup set is taken; serving
  instances never migrate. Migrations are additive, so the previous image runs on the new schema and rollback is a
  container swap (`scripts/deploy.sh` does it automatically when health or the smoke test fails).
- `X-Forwarded-*` headers are honoured only from configured proxy networks, so the client IP used by rate limiting and the
  audit log cannot be forged by callers.

## Sessions and devices (Phase 8)
- `user_sessions` holds one row per signed-in browser or app installation; its id is the refresh-token family id and the
  `sid` claim of every access token. The JWT handler checks the session on each request through a 10-second cache that
  the revoking instance clears, so ending a session ends its access tokens almost at once without a token blacklist.
- Refresh tokens are short-lived per issue (7 days web, 30 days app) and capped by the session's absolute end; rotation,
  reuse detection and the grace window work per session. Mobile sign-in is a separate endpoint returning tokens in the
  body; the browser flow keeps its httpOnly cookie. API contract for the app: `docs/MOBILE_API.md`.

## Mobile app (Phase 8)
- `mobile/` is a Flutter app with no business rules: it shows what the API returns and sends decisions to it. Every
  permission and approval rule is enforced by the server; buttons the user may not use are refused there even if shown.
- The approval inbox (`ApprovalInboxService`) is a thin layer over the existing document services: it lists pending ids
  per kind with the user's access filters and calls each service's own approve/reject, so the mobile and web paths
  cannot drift apart.
- Layers: `api/` (HTTP client with token handling, typed models), `state/session.dart` (signed-in state), `screens/`,
  `widgets/`. The refresh token is the only secret on the device (secure storage); the access token lives in memory.
- `security/`: the app lock (`AppLock`: rules with an injectable clock; `LockGate`: lifecycle, cover and lock screens above
  the navigator), the device authentication behind an interface (local_auth in the app, fakes in tests) and the Android
  screen guard (a method channel to `FLAG_SECURE`). The deployment's policy comes from `GET /mobile/config`.

## Security controls (implemented)
PBKDF2 password hashing (ASP.NET Core Identity hasher), password policy, account lockout, generic login
errors with timing equalisation, refresh-token rotation with reuse detection (revokes the token family; a token rotated less than
`Jwt:RefreshReuseGraceSeconds` ago may refresh once more while its family is active, so a reload or a second tab racing a
rotation does not sign the user out),
rate limiting, input validation, parameterised SQL only, CSV formula-injection escaping, security headers,
HSTS outside development, non-root containers, secrets only from environment.
