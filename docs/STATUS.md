# Project status

_Last updated: 2026-12-04 — end of Phase 3 (Sales & Accounts Receivable)._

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
| Supplier master | Code, legal name, GSTIN/PAN with format + checksum validation, state, payment terms (days), payable account (must be a Payable-subtype ledger), duplicate-GSTIN prevention, deactivate/reactivate |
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
- Supplier bank-detail verification, payment files for banks, and cheque printing
- Email/notification of pending purchase approvals (shown on screens only)

## 4. Phase 3 — Sales & Accounts Receivable: delivered

| Area | Delivered |
|---|---|
| Customer master | Code, legal name, GSTIN/PAN (validated; GSTIN fills state and PAN), state code (default place of supply), billing and shipping addresses, payment terms, optional **credit limit**, receivable account (must be a Receivable-subtype ledger), default salesperson, duplicate code/GSTIN prevention, credit-position view (ledger balance + open approved orders = exposure vs limit) |
| Salespersons | Master with code, contact details and active flag; assigned to customers, quotations, orders and invoices |
| Pricing | Per line: quantity × rate, **line discount %** (rounded to paise), taxable value, GST rate per line split into CGST+SGST (intra-state) or IGST (inter-state) by comparing the place of supply with the branch (or company) state; HSN/SAC per line; all amounts `numeric` |
| Quotations | Draft → sent → accepted (on conversion) / lost (with reason) / cancelled; validity date with expiry check; one live order per quotation |
| Sales orders | Standalone or from a sent quotation (same customer and branch); customer PO number; **credit check** on submit (customer row locked; exposure = receivable balance + open approved orders) — over the limit goes to approval with a credit-hold note; company switch to require approval for every order; maker-checker with role approval limits; reject; cancel, or **short-close** once anything was delivered or invoiced |
| Delivery challans | Against an approved order, **partial deliveries**; draft → dispatched (reserves the order quantity under a row lock; over-delivery refused) → delivered (date and receiver recorded); transporter, vehicle, tracking/LR number; cancelling a dispatched challan needs approval permission and a reason and is blocked once invoiced; printable challan. No stock or ledger entry yet (inventory is Phase 4) |
| Sales invoices | Lines from dispatched challan lines, from undelivered order quantity (advance/service billing), or direct lines against an income ledger; **partial invoicing**; linked lines always take price, discount, GST and account from the order (server-enforced); credit check at posting; number assigned at posting; journal **Dr customer receivable (party) / Cr income (net of discount) / Cr output CGST/SGST/IGST**; amount in words (Indian numbering); cancellation needs approval permission + reason, is blocked by receipts or notes, posts a reversal and releases invoiced quantities |
| Tax invoice print | GST tax-invoice layout (supplier and customer GSTIN, place of supply, HSN/SAC, discount, CGST/SGST/IGST per line, HSN summary, amount in words, signatory block) printed to PDF from the browser |
| Customer receipts | Bank/cash deposit account, modes (bank transfer, cheque, UPI, cash, other), allocation to posted invoices (cannot exceed outstanding), unapplied balance kept as an advance; **Dr bank / Cr receivable (party)**; cancelling a posted receipt needs approval permission + reason and posts a reversal |
| Credit and debit notes | Against one posted invoice, per invoice line, GST at the line's rate; reasons: sales return, price adjustment, discount, deficiency, other. Credit notes always need approval by a different user; caps: credited value per line ≤ billed taxable value, returned quantity ≤ billed quantity, note total ≤ invoice outstanding (pending credit notes counted). Debit notes post directly. Journals reverse/extend the invoice entry; cancellation posts a reversal (a debit note already settled by receipts cannot be cancelled) |
| Outstanding | Invoice outstanding = total + debit notes − credit notes − posted receipt allocations |
| Integrity | Row locks in a fixed order (invoice → customer → deliveries → orders; note → invoice; receipt → invoices) prevent double delivery, double invoicing and over-allocation under concurrency; idempotency keys on creates; PostgreSQL triggers (13) reject direct-SQL edits of approved/posted sales documents, their lines, allocations and progress counters; check constraints on amounts and quantities |
| Sub-ledger | Receivable-account journal lines must name a customer (manual journals included), so the customer ledger reconciles to the control account |
| Reports | Receivables aging (not due/1–30/31–60/61–90/90+, credit limit flag, control-account reconciliation), customer ledger with running balance, **sales register** grouped by customer, salesperson or branch (credit notes negative), pending sales orders (to deliver / delivered-not-invoiced, with values) |
| Permissions | 8 new (`customers.view/manage`, `sales.view/create/approve/deliver/invoice`, `receipts.create`) — 33 in total; new template roles **Sales** and **Dispatcher**; role approval limits apply to `sales.approve`; existing Administrator roles back-filled by the migration |
| Web UI | Screens for all of the above, customer selection on receivable lines in manual journals, sales settings, dashboard tiles linking to the aging reports |

### Deferred from the Phase 3 module list (not built — no placeholders exist)
- **Configurable pricing** beyond line discounts — price lists, customer/quantity-based prices and schemes need an item master (Phase 4)
- **Stock movement** on deliveries and sales returns (Phase 4 inventory); a sales-return credit note currently adjusts only the ledger
- **Refunds** of customer advances or overpaid invoices (payment out to a customer)
- **Server-generated PDF** and emailing invoices; PDF is produced by browser print
- **e-Invoice (IRN/QR) and e-way bill** — Phase 5, only through an authorised provider with real credentials
- TDS deducted by customers on receipts (Phase 5)
- Email/notification of pending sales approvals (shown on screens only)
- Existing companies: the new **Sales** and **Dispatcher** template roles are created only for companies created after this migration, and existing non-Administrator template roles (Accountant, Approver, Viewer) were **not** back-filled with the new sales permissions — an administrator must add them under Users & roles

## 5. Verification actually performed (this session, end of Phase 3)

| Check | Result |
|---|---|
| `dotnet build -warnaserror` | 0 warnings, 0 errors |
| Backend tests (`dotnet test`) on PostgreSQL 16 | **101 passed, 0 failed** (unit + integration) |
| `npm run lint`, `npm run typecheck`, `npm run build` | Pass |
| Playwright e2e against production-mode API + built web | **8 passed** (4 accounting incl. mobile, 2 purchasing, 2 sales) |
| Migrations applied (6 migrations) | Pass — fresh databases in every test run; the two sales migrations applied to the existing dev and e2e databases without data loss |
| NuGet vulnerable-package scan (incl. transitive) | None |
| `npm audit --omit=dev` | 0 vulnerabilities |
| Docker images / Compose stack | **Not re-run in Phases 2–3** (last verified in Phase 1) |
| GitHub Actions workflow | **Not executed** — no run has been registered on GitHub |

Phase 3 integration tests cover: the full quotation → order → partial delivery → partial invoicing → receipt
cycle with journal balances, invoice outstanding and report reconciliation (aging = receivable control balance,
customer ledger, register totals by salesperson, pending orders, credit position); a sales-return credit note
approved by a second user and a debit note posted directly; over-delivery, over-invoicing, over-allocation and
over-return being refused; credit-limit holds on orders and invoices (approve, reject) and the company switch
requiring approval of every order; inter-state IGST; cancellation dependency order and reversals back to zero
balances; concurrent invoicing, concurrent receipt posting and concurrent credit checks not double-counting;
RBAC, customer validation and direct-SQL tampering being rejected by the database. **Not covered by an
automated test:** role approval limits on `sales.approve` (the same mechanism is tested for journals and
purchasing), concurrent dispatch of two challans, and the note-exceeds-outstanding rule at the API level (it is
exercised by the e2e spec). Unit tests cover line
pricing with discounts and GST, credit-limit evaluation and amount-in-words.
The e2e spec drives quotation → order → challan (dispatch, proof of delivery) → invoice → receipt → refused
credit note on a paid invoice → debit note, then checks aging, customer ledger, sales register, pending orders
and the trial balance through the UI.

### Phase 2 verification (recorded at the end of Phase 2)

| Check | Result |
|---|---|
| `dotnet build -warnaserror` | 0 warnings, 0 errors |
| Backend tests (`dotnet test`) on PostgreSQL 16 | **82 passed, 0 failed** (unit + integration) |
| Playwright e2e | **6 passed** |
| NuGet / npm audits | Clean |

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

## 6. Known limitations and decisions to revisit
- **Year-end closing entries** are not generated. The balance sheet shows unclosed prior-year profit
  separately, which keeps it balanced; a formal transfer to Retained Earnings should come with Phase 5/7.
- **Exports:** CSV only. Excel (.xlsx) and server-generated PDF are not implemented; PDF is via browser print.
- **Bank reconciliation, contra vouchers and the cash-flow statement** are not built yet. The AP and AR
  sub-ledgers, supplier payments, customer receipts and credit/debit notes were delivered in Phases 2–3.
- **Purchase price variance** goes to a single account (5210). Once inventory exists (Phase 4), variances on
  stocked items should adjust inventory value where stock is still on hand.
- **Purchase and sales reports** are computed on demand and unpaginated; large companies will need paging/filters.
- **Receivables party rule on old drafts:** manual journals still in draft from before Phase 3 that debit or credit
  the receivables account without a customer are now refused at submit/post until a customer is chosen on
  those lines. Already-posted journals are unaffected, but their receivable amounts have no customer, so the
  aging report shows a reconciliation difference for them.
- **Sales reports** have no CSV export yet (print/PDF only); the accounting and purchasing reports do.
- **Invoice picker lists** load at most 200 open orders/challans/invoices per customer; very active customers will need search and paging there.
- **Notifications** (pending approvals) are shown on the dashboard only; no email/push yet.
- **Large ledgers:** the account ledger returns at most 5,000 lines per request; pagination needed for very
  large accounts.
- **PostCSS override:** Next.js 15 bundles a PostCSS with published advisories; we pin `postcss@^8.5.34`
  through npm `overrides` instead of a breaking upgrade to Next 16. Revisit when upgrading Next.js.
- **Forwarded headers:** `KnownProxies` is cleared so the API trusts `X-Forwarded-*` from any source; restrict
  it to the real reverse proxy before production (it affects rate limiting by IP and audit IPs).
- **Password reset by email** is not implemented (needs an email provider); administrators can re-add users.
- **Multi-factor authentication** is not implemented.

## 7. Remaining phases (not started)
4. Inventory — items, warehouses, stock movements, valuation (weighted average/FIFO), stock accounting
5. GST & TDS — effective-dated tax configuration, registers, reconciliation; e-invoice/e-way bill via an
   authorised provider (requires real credentials; submissions must not be simulated)
6. HR/Payroll and fixed assets
7. Advanced MIS, Excel/PDF exports, notifications, external integrations
8. Flutter mobile apps, deployment automation, monitoring, production readiness review

Each phase should follow the same pattern used so far: migrations → services with server-side rules →
API → UI → integration + e2e tests → docs.

## 8. Production readiness checklist (open items)
- [ ] Managed PostgreSQL with automated backups and a scheduled restore drill
- [ ] Secrets in a secret manager; rotate the JWT signing key procedure documented
- [ ] TLS termination + `KnownProxies` configured; HSTS verified
- [ ] Central logging/monitoring and alerting (health endpoint exists at `/health`)
- [ ] CI run green on GitHub; staging environment; release process
- [ ] Phases 4–8 complete and verified; GST/TDS rules verified against current official requirements
