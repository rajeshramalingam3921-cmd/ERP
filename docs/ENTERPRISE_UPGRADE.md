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
| FI/CO | Partial | GL, journals, CoA, banking and reconciliation, contra, multi-currency, budgets, cost centres, fixed assets and depreciation, year-end closing, TB, P&L, balance sheet, cash flow, consolidation | Profit centres, internal orders, cost allocation, CO-PA |
| Tax (India) | Implemented | GST and TDS setup, challans, GST returns and 2B reconciliation, e-invoice and e-way bill interface (no live government credentials) | — |
| MM procurement | Implemented | Suppliers, requisitions, supplier quotations, purchase contracts, POs (including releases against contracts), GRN, supplier invoices with matching, payments, debit notes and returns, landed cost, supplier evaluation scorecard | — |
| SD | Partial | Customers and credit limits, price lists, quotations, orders, deliveries, invoices, receipts, credit/debit notes, refunds, retail POS | Sales contracts |
| IM inventory | Partial | Items, units, warehouses, adjustments, transfers (one- and two-step), valuation, movement ledger, availability and reservations, batches and expiry, serials | Cycle-count plans, safety-stock policies |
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
| 3 | FI/CO, MM, IM and SD gaps: profit centres, internal orders, purchase contracts, supplier evaluation, sales contracts, cycle counting | In progress (supplier evaluation and purchase contracts done) |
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

## 6. Phase 3 delivered so far (branch, not merged)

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
