# Vornlo enterprise upgrade: audit and plan

Started 2026-12-19 on branch `claude/rajex-erp-master-build-rptgd1`, from `main` at `26facc4`.
`main` is the rollback point; nothing in this upgrade rewrites history.

## 1. Current architecture

| Layer | What is there |
|---|---|
| Web | Next.js (App Router), TypeScript, one CSS design system (`frontend/src/app/globals.css`). Public landing page and login (`components/vornlo/`); authenticated app under `/c/[companyId]/…` |
| API | ASP.NET Core 8, `Rajex.Api` (26 controllers), `Rajex.Domain`, `Rajex.Infrastructure` (EF Core 8 on PostgreSQL) |
| Database | PostgreSQL, 37 EF migrations from `InitialSchema` to `Phase12Enterprise`; integrity guards (triggers) keep posted ledger, stock and document rows immutable |
| Security | JWT access token and rotating refresh cookie, TOTP two-factor sign-in, device sessions, per-company roles with 57 permissions checked by the API on every action; the menu only hides what the API would refuse anyway |
| Mobile | Flutter app (approvals, dashboard, CRM, POS) using the same API |
| Delivery | GitHub Actions CI (backend, frontend, mobile, e2e, deploy test); Docker Compose stack in `deploy/`; `deploy-vps.yml` deploys to a Hostinger VPS |

## 2. Module status (SAP-style areas)

Implemented means a working page backed by the API and tests. Partial means the area works but listed capabilities are missing. Planned means nothing is built yet. The same catalogue is in `frontend/src/lib/modules.ts` and on the in-app **All modules** page.

| Area | Status | Built | Missing |
|---|---|---|---|
| Executive dashboard | Partial | MIS dashboard, notifications, approvals inbox | Production, quality and downtime KPIs (need PP/QM/PM) |
| FI/CO | Partial | GL, journals, CoA, banking and reconciliation, contra, multi-currency, budgets, cost centres, profit centres and profit-centre P&L, internal orders with budgets, fixed assets and depreciation, year-end closing, TB, P&L, balance sheet, cash flow, consolidation | Cost allocation cycles, CO-PA |
| Tax (India) | Implemented | GST and TDS setup, challans, GST returns and 2B reconciliation, e-invoice and e-way bill interface (no live government credentials) | — |
| MM procurement | Implemented | Suppliers, requisitions, supplier quotations, purchase contracts, POs (including releases against contracts), GRN, supplier invoices with matching, payments, debit notes and returns, landed cost, supplier evaluation scorecard | — |
| SD | Implemented | Customers and credit limits, price lists, quotations, sales contracts, orders (including releases against contracts), deliveries, invoices, receipts, credit/debit notes, refunds, retail POS | — |
| IM inventory | Partial | Items, units, warehouses, adjustments, transfers (one- and two-step), valuation, movement ledger, availability and reservations, batches and expiry, serials, ABC cycle counting | Safety-stock policies; cycle counting of batch/serial items |
| WM warehouse | Partial | Bins, goods in transit | Putaway, picking/packing, handling units |
| PP production | Partial | BOMs, MRP, production orders, job work and ITC-04 | Routings, work centres, capacity, scheduling, confirmations, scrap and rework, variance |
| MES | Planned | — | Everything; machine data only from connected machines, never simulated |
| QM quality | Planned | — | Everything |
| PM maintenance | Planned | — | Everything (fixed assets exist under FI) |
| SCM | Planned | (MRP and availability live under PP/IM) | Demand planning, S&OP, lead-time monitoring |
| HR | Partial | Employees, leave and attendance, payroll with payslips, provisions, full-and-final | Shifts, timesheets, performance, training |
| PLM | Planned | (BOMs under PP) | Product versions, ECR/ECO |
| PS projects | Partial | Projects, milestones, costing | WBS, resources, timesheets |
| TM logistics | Planned | (deliveries and e-way bills under SD) | Carriers, transport orders, POD |
| CRM / service | Partial | Leads, activities, service tickets and AMC | Service contracts |
| AI | Planned | — | Assistant, forecasting, extraction; must respect permissions and need human approval for postings |
| Administration | Partial | Company setup, branches, financial years, approval workflows, users and roles, audit log, CSV import, Tally XML | System health page, module switches |

## 3. Findings on `main` before this work

1. **CI was red on `main`.** The `frontend` job failed at type check: the landing and login pages import images, and their type declarations come from the git-ignored `next-env.d.ts`, so a fresh checkout could not type-check. Because of that the `e2e` and `deploy` jobs were skipped. Fixed here with `src/types/static-assets.d.ts`.
2. **The new login page broke every end-to-end test.** The "Show password" button's label also matches `getByLabel("Password")`. Fixed in the tests with an exact label match; the page itself is right.
3. **The landing-page test had an ambiguous locator** ("AI & AUTOMATION" matched three elements). Fixed.
4. **Every push to `main` deployed to the VPS without waiting for CI**, which is how the red build above reached production. Fixed: `deploy-vps.yml` now starts only when the CI workflow finishes successfully for a push to `main`, and deploys exactly the commit CI tested (it refuses a commit that is not on `main`). A manual run still deploys the latest `main`. Merging to `main` is still a production deployment and needs explicit approval.

## 4. Plan

| Phase | Scope | Status |
|---|---|---|
| 1 | Audit, rollback point, gaps (this document) | Done |
| 2 | Enterprise shell: module-grouped navigation, launcher, breadcrumbs, context, navy/gold theme, permission-aware menu | Started: shell delivered (below) |
| 3 | FI/CO, MM, IM and SD gaps: profit centres, internal orders, purchase contracts, supplier evaluation, sales contracts, cycle counting | Done on branch (cost allocation cycles, CO-PA and safety-stock policies stay Planned) |
| 4 | Manufacturing: routings, work centres, confirmations, scrap/rework, variance; QM inspections, NCR, CAPA; PM equipment and work orders; WM tasks | Planned |
| 5 | HR shifts and timesheets, SCM, PLM, PS WBS, logistics, CRM contracts, reports | Planned |
| 6 | AI assistant (permission-aware, approval-gated), system health, module switches, security hardening | Planned |
| 7 | Full regression, permission tests, deploy test | Each phase ends with this |

Every phase keeps the app working, adds reversible migrations, and keeps decimal types for money.

## 5. Phase 2, step 1 delivered: enterprise shell

- **Module catalogue** `frontend/src/lib/modules.ts`: 19 functional areas with SAP-style codes. Each live page has its permission and search keywords. Planned capabilities are listed as plain text with no link, so there are no placeholder pages.
- **Sidebar**: navy with a gold active marker. Groups are collapsible (remembered per browser), a menu filter matches labels and keywords (for example "grn" finds Goods receipts), and the sidebar collapses to an icon rail (remembered). Link names stay the same, so existing tests and muscle memory still work.
- **Top bar**: company switcher, current financial-year chip (marked when closed), module launcher button, Go To palette (now searches module codes and keywords too), notifications, theme, account.
- **Breadcrumbs**: company / module / page, plus New or Details on document pages.
- **All modules page** `/c/[id]/modules`: a card per area with Live, Partial, Planned or No access, the pages the user may open, how many need more permissions, and the planned capabilities. Searchable.
- **Accessibility**: skip-to-content link, `aria-expanded` on groups, `aria-current` on the active page and breadcrumb, visible gold focus rings on the dark sidebar.
- **Not done in this step**: a plant/branch selector that filters data. The API has no global branch filter yet, and a selector that changes nothing would be misleading; it belongs to Phase 3.

No API or database changes in this step.

## 6. Phase 3 delivered (branch, not merged)

### Supplier evaluation (Implemented)
- `GET /api/v1/companies/{id}/reports/purchasing/supplier-scorecard?from&to` (CSV/XLSX/PDF export), page `/reports/supplier-scorecard`.
- Built only from posted documents: approved/closed POs in the period, posted goods receipts against their PO's expected date, posted debit notes.
- Score = 50% on-time delivery + 30% (100 − returns % of received value) + 20% (100 − price/shortage issues per receipt). Grades A ≥ 90, B ≥ 75, C ≥ 60, else D; suppliers with no receipts are "Not rated". The method is shown on the page.

### Purchase contracts (Implemented)
- Framework/rate contracts with a supplier: lines with agreed quantity, rate, unit and GST, valid from–to. Numbered `PC/<branch>/...`.
- Workflow: Draft → Submit → Pending approval (maker-checker and approval limit, when the company requires purchase approval) or Active → Closed / Cancelled. Reject returns to Draft with a reason.
- Purchase orders release against an active contract line (`contractLineId` on PO lines). On save the server checks supplier, validity on the order date, item, unit, rate and GST; on approval it locks the contract, re-checks validity and refuses to release more than the remaining quantity. Cancelling an unreceived PO gives the quantity back.
- GST rules match purchase orders (only registered suppliers may charge GST; configured rates).
- Database guards: contract header and line terms cannot change after Draft, Closed/Cancelled cannot reopen, only Draft can be deleted, and a PO line's contract link cannot change after Draft.
- API `/api/v1/companies/{id}/purchase-contracts` (list, get, create with Idempotency-Key, update, submit, approve, reject, close, cancel). Pages: list, new, detail with released/remaining and releases; "Create PO from contract" pre-fills the order with locked rates.
- Migration `20261219120047_P3PurchaseContracts`: new tables `purchase_contracts`, `purchase_contract_lines`, nullable column `purchase_order_lines.contract_line_id`, guard triggers. Down drops them and restores the previous PO line guard; verified up → down → up on a throwaway database. Additive only: no existing data changes.

### Profit centres (Implemented)
- Profit centre master (code, name, responsible person). A cost centre reports to at most one active profit centre; a profit centre with active cost centres cannot be deactivated.
- `GET /reports/profit-centres?from&to&branchId` (CSV/XLSX/PDF export), page `/reports/profit-centres`. Each posted income/expense line goes to the profit centre of its cost centre (current assignment). Lines without one are shown as Unassigned, so the total equals the profit and loss statement. Reversed journals and the year-end closing entry are excluded the same way as the P&L.
- API `/profit-centres` (list, create, update). Page `/profit-centres`; the cost-centre settings tab gains a "Reports to profit centre" choice.

### Internal orders (Implemented)
- Cost collectors with a type (overhead, investment, marketing, event, maintenance, other), optional cost centre, budget and dates. Status Created → Released ⇄ Technically complete → Closed.
- Journal lines can carry an internal order: only on income/expense accounts and only while the order is Released (reversals keep the link). Closing needs no draft or pending journals on the order.
- Actual cost, revenue, net, remaining budget and utilisation come from posted journals; the detail page lists the postings.
- API `/internal-orders` (list with status filter, get, create, update, release, complete, reopen, close). Pages: list/create and detail; the journal form gains a per-line internal order choice.

### Sales contracts (Implemented)
- Customer contracts with agreed quantity, price, discount, tax-inclusive flag and GST per line, valid from–to. Numbered `SC/<branch>/...`. Draft → Submit → Pending approval (when the company requires sales order approval; maker-checker) or Active → Closed / Cancelled.
- Sales order lines may release against an active contract line: customer, validity, item, unit, price terms and GST are checked on save; the quantity is reserved when the order is approved and given back when an unstarted approved order is cancelled.
- API `/sales-contracts`; pages list, new, detail with "Create order from contract".

### Cycle counting (Implemented for untracked items)
- Per-warehouse plan: count class A items every N days, B every M, C every K (default 30/90/180 until saved; A ≤ B ≤ C).
- `GET /cycle-counts/due?warehouseId&asOf`: items ranked A/B/C by the value issued from the warehouse in the last 12 months (A = first 80%, B = next 15%, C = rest; reversed issues and stock adjustments excluded), last posted count date, next due date. The method is shown on the page.
- Count sheets (`CC/<branch>/...`) snapshot the book quantity; a blind sheet hides it until submitted. Counts are entered per line (zero for missing items). Submitting creates a Count stock adjustment keyed to the sheet (a retry finds the same adjustment), which posts or waits for approval under the existing adjustment rules; the journal goes to the inventory adjustment ledger.
- Batch- and serial-tracked items are not listed; count them with a stock adjustment, which records batches and serials. The page says how many were left out.
- Database guards: a submitted or cancelled sheet and its lines cannot change; the item and book quantity of a line are fixed when the sheet is made; sheets cannot be deleted.
- API `/cycle-counts` (plans, due, list, get, create with Idempotency-Key, record counts, submit, cancel). Pages `/cycle-counts` and `/cycle-counts/[id]`.

### Fix found while building profit centres
- The cost-centre P&L and project actuals counted reversal journals but not the reversed originals, so a reversed posting showed as a negative amount. Both now use the ledger statuses (Posted and Reversed) like the P&L.

### Migrations (all additive, each verified up → down → up on a throwaway database, no pending model changes)
- `20261219120047_P3PurchaseContracts`, `20261219122533_P3Controlling` (profit centres, internal orders, `cost_centres.profit_centre_id`, `journal_lines.internal_order_id`), `*_P3SalesContracts` (contracts, `sales_order_lines.contract_line_id`, replaced sales order line guard — Down restores the previous one), `*_P3CycleCounting` (plans, sheets, lines, guards).
- Rollback: `dotnet ef database update <previous migration>` drops only the new tables/columns; take a backup first in production as usual.

### Phase 3 verification (run on 2026-12-19, local)
- Backend: 381 passed, 0 failed (`dotnet test`, real PostgreSQL).
- Web E2E on a fresh database: 36 passed, 1 skipped (the password-reset mail test needs SMTP).
- `tsc --noEmit` and ESLint clean.

### Not done in Phase 3
- Cost allocation cycles and CO-PA (FI/CO), safety-stock policies (IM): still Planned.
- A voluntary branch filter in the top bar. Branch-restricted users already see only their branches (enforced by the API); a filter for all-branch users needs a branch parameter on every list and is left for a later phase rather than shipping a selector that changes nothing.

