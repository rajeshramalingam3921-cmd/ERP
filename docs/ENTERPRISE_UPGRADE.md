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
| Executive dashboard | Partial | MIS dashboard, notifications, approvals inbox; shop-floor, quality and maintenance overviews under their modules | Those KPIs on the main dashboard |
| FI/CO | Partial | GL, journals, CoA, banking and reconciliation, contra, multi-currency, budgets, cost centres, profit centres and profit-centre P&L, internal orders with budgets, fixed assets and depreciation, year-end closing, TB, P&L, balance sheet, cash flow, consolidation | Cost allocation cycles, CO-PA |
| Tax (India) | Implemented | GST and TDS setup, challans, GST returns and 2B reconciliation, e-invoice and e-way bill interface (no live government credentials) | — |
| MM procurement | Implemented | Suppliers, requisitions, supplier quotations, purchase contracts, POs (including releases against contracts), GRN, supplier invoices with matching, payments, debit notes and returns, landed cost, supplier evaluation scorecard | — |
| SD | Implemented | Customers and credit limits, price lists, quotations, sales contracts, orders (including releases against contracts), deliveries, invoices, receipts, credit/debit notes, refunds, retail POS | — |
| IM inventory | Partial | Items, units, warehouses, adjustments, transfers (one- and two-step), valuation, movement ledger, availability and reservations, batches and expiry, serials, ABC cycle counting, safety stock and reorder points (under SCM) | Cycle counting of batch/serial items |
| WM warehouse | Partial | Bins, goods in transit | Putaway, picking/packing, handling units (need stock kept per bin; stock is kept per warehouse today) |
| PP production | Partial | BOMs, MRP, production orders, job work and ITC-04, work centres, routings, operation confirmations with scrap/rework/downtime, order variance | Finite capacity planning, production scheduling |
| MES | Partial | Shop-floor dashboard (utilisation, OEE, downtime by reason) from operator confirmations, labelled as such | Machine/IoT data integration: none is connected and none is simulated |
| QM quality | Implemented | Inspection plans, inspection lots (incoming from GRN, in-process/final from production orders), results against limits, usage decision, NCR with CAPA, gauges and calibration, quality overview with supplier reject rates | AQL sampling tables (Planned) |
| PM maintenance | Implemented | Equipment (linked to work centre and fixed asset), interval preventive plans, generated preventive work orders, breakdown/corrective work orders, MTTR/MTBF report | Spare-parts reservation on work orders, counter-based maintenance (Planned) |
| SCM | Partial | Demand history and forecast (3-month average or linear trend), safety stock (fixed or days of demand), reorder point applied to the item, supplier lead-time and on-time report; MRP and availability under PP/IM | S&OP, multi-echelon planning |
| HR | Partial | Employees, leave and attendance, payroll with payslips, provisions, full-and-final, shifts and roster, weekly timesheets with second-person approval, costing rates, training courses and records with expiry | Performance appraisals |
| PLM | Partial | BOM revisions with history, change control, engineering changes (draft, second-person approval, implement) with a component diff | Document and drawing management |
| PS projects | Partial | Projects, milestones, costing, WBS with budget hours/cost, timesheet hours and labour cost rolled up | Resource capacity planning |
| TM logistics | Partial | Carriers, shipments carrying dispatched deliveries, dispatch, proof of delivery confirming the deliveries, carrier performance (on time, transit days, freight) | Route planning, load optimisation |
| CRM / service | Partial | Leads, activities, service tickets, warranty/AMC service contracts with covered serials, visits, second-person activation, renewal and expiry list | Field technician scheduling |
| AI | Partial | Business assistant (rule-based, runs inside Vornlo, no external AI unless one is set up): answers about approvals, receivables, payables, stock, cash, profit, sales, contracts, shipments and maintenance within the asker's permissions and branches; drafts purchase requisitions for a person to submit. Demand forecasting via the supply-chain demand page | Free-form questions and reading bills that are PDFs or photos are built, and off until the owner approves an AI service |
| Administration | Implemented | Company setup, branches, financial years, approval workflows, users and roles, audit log, CSV import, Tally XML, take-over of a company from a Tally backup (and undoing it), per-company module switches (enforced by the API), system health (checks, database, migrations, integrity guards, backup status) | — |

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
| 4 | Manufacturing: routings, work centres, confirmations, scrap/rework, variance; QM inspections, NCR, CAPA; PM equipment and work orders; WM tasks | Done on branch (WM putaway/picking, capacity scheduling and machine data stay Planned) |
| 5 | HR shifts and timesheets, SCM, PLM, PS WBS, logistics, CRM contracts, reports | Done on branch (appraisals, S&OP, drawings, route planning and technician scheduling stay Planned) |
| 6 | AI assistant (permission-aware, approval-gated), system health, module switches, security hardening | Done on branch (language-model features stay Planned until an AI service is approved) |
| 7 | Full regression, permission tests, deploy test | Done (see section 10) |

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

## 7. Phase 4 delivered (branch, not merged)

### Permissions and roles
- New permissions: `shopfloor.manage`, `quality.view`, `quality.manage`, `maintenance.view`, `maintenance.manage`. Administrator gets all of them; Viewer gets the two view permissions.
- New template roles for new companies: Production, Quality, Maintenance. Existing companies keep their roles; an administrator assigns the new permissions.

### Work centres, routings and confirmations (PP, Implemented)
- Work centres with cost rate per hour and daily capacity, optionally per branch. Routing per BOM: operations with sequence, work centre, setup minutes and run minutes per unit.
- Operation confirmations on Released/In-progress production orders: good, scrap and rework quantity, setup/run/downtime minutes with a reason, shift and operator. Idempotent (Idempotency-Key); cancel with a reason; never edited or deleted (database guard).
- Order variance: standard minutes (setup once + run × (good + scrap)) and cost vs actual per operation; material planned vs issued.
- API `/manufacturing/work-centres`, `/manufacturing/boms/{id}/routing`, `/manufacturing/orders/{id}/confirmations`, `/manufacturing/confirmations/{id}/cancel`, `/manufacturing/orders/{id}/variance`.

### Shop-floor dashboard (MES, Partial)
- `/manufacturing/shop-floor?from&to`: per work centre utilisation, availability, performance, quality and OEE, downtime by reason, recent confirmations.
- **Data source**: operator confirmations entered in Vornlo. No machine or IoT data is connected and nothing is simulated; the page says so.

### Quality (QM, Implemented)
- Inspection plans per item (measured characteristics with limits, or pass/fail).
- Inspection lots: Incoming (from a posted goods receipt, up to the quantity received and not yet inspected), In-process/Final (from a production order's finished item), Other. Numbered `QL/...`.
- Results; usage decision (accepted + rejected = lot quantity; accepting a failed characteristic needs a deviation note). A decided lot is final (database guard).
- Non-conformance reports from a lot or standalone, with severity, disposition, root cause and corrective/preventive actions; closing needs a root cause, a disposition, at least one corrective action and no open actions. Closed/cancelled NCRs are final.
- Gauges with calibration interval and history; a failed calibration takes the gauge out of calibration. Calibration records cannot be changed.
- Quality overview: acceptance %, open NCRs, overdue actions, gauges due, reject % by supplier.
- The usage decision records the quality result only; it does not move stock to a blocked or quality-inspection stock type (stock types are not tracked). Rejected goods are returned with the existing debit note/return flow.

### Plant maintenance (PM, Implemented)
- Equipment master per branch, optionally linked to a work centre and a fixed asset.
- Preventive plans with an interval in days; next due = last done + interval. "Generate work orders" creates one preventive work order per due plan that has none open (serialised per company, safe to repeat).
- Breakdown (stop time required) and corrective work orders, `MWO/...`, idempotent create. Open → In progress → Completed (downtime, labour hours, parts cost, work done) or Cancelled with a reason. Completing a preventive work order moves its plan's last-done date. Completed/cancelled work orders are final and nothing is deleted (database guard).
- Report: breakdowns, downtime, MTTR, MTBF, preventive done/overdue, labour and parts per equipment; the method is shown on the page. Figures come from completed work orders, not machines.
- Parts cost on a work order is for maintenance reporting; spares leave stock through a stock issue, which posts the inventory cost (no double posting).

### Not done in Phase 4
- WM putaway and picking tasks, handling units: need stock kept per bin, which is a change to the stock engine; left Planned rather than adding task screens that do not move stock.
- Finite capacity planning and production scheduling (PP), AQL sampling tables (QM), spare-parts reservation and counter-based maintenance (PM), machine data integration (MES): Planned.

### Migrations (additive; each verified up → down → up on a throwaway database, no pending model changes)
- `20261219130552_P4ShopFloor` (work centres, routing operations, confirmations, guard, permission grants), `20261219131911_P4Quality` (seven QM tables, guards, Viewer grants), `20261219133317_P4Maintenance` (equipment, plans, work orders, guard).
- Rollback: `dotnet ef database update <previous migration>` drops only the new tables, triggers and grants; take a backup first in production.


### Phase 4 verification (run on 2026-12-19, local)
- Backend: 384 passed, 0 failed (`dotnet test`, real PostgreSQL).
- Web E2E on a fresh database: 37 passed, 1 failed, 1 skipped (SMTP). The failure was the Phase 2 shell test, which expected the Quality module to have no pages; it was updated for the built QM pages and then passed on re-run.
- `tsc --noEmit` and ESLint clean.

## 8. Phase 5 delivered (branch, not merged)

### Permissions and roles
- New permissions: `plm.manage`, `plm.approve`. Administrator gets both. New template role for new companies: Engineering. Transport uses `sales.view` / `sales.deliver`; service contracts use `sales.create` to draft and `sales.approve` to activate or cancel; workforce uses `hr.view` / `hr.manage`, costing rates `payroll.view` / `payroll.manage`.

### HR: shifts, timesheets, training (Implemented)
- Shifts (overnight allowed, paid hours net of break) and a roster: a new assignment ends the open one the day before; overlapping periods are refused.
- Weekly timesheets (Monday start) per employee, hours against a project and WBS element or general. Checks: dates inside the week and employment, at most 24 hours a day, no hours on approved leave. Submit, then a different person approves or rejects with a reason; a rejected sheet can be corrected and resubmitted. Approved sheets are final (database guard).
- Costing rates per employee with effective dates; seen only with payroll permission. Training courses with validity; records show Valid, Expiring, Expired or Failed, and are voided rather than edited.

### PS: work breakdown structure (Implemented)
- WBS per project (up to 6 levels, no cycles) with budget hours and cost. Report rolls up approved hours and, for payroll viewers, labour cost at the rate in force on each day; it also shows hours pending approval, hours with no rate and hours not on a WBS element.

### SCM: demand and reorder points (Partial)
- Demand by month from deliveries and sales invoices less customer returns; forecast by 3-month moving average or linear trend; months of cover from stock on hand and open purchase orders.
- Planning profile per item: lead time and safety stock (fixed, or days of average demand). Reorder point = demand over lead time + safety stock, shown with the arithmetic; "apply" sets the item's reorder level (audited).
- Supplier lead times from purchase order to goods receipt: average, minimum, maximum, on-time share against the expected date, and items slower than planned.

### PLM: engineering change control (Partial)
- Every BOM has a revision. Changing components or output keeps the earlier version ("Direct edit"); under change control direct edits are refused.
- Engineering changes: drafted against the current revision with a component diff (Added/Removed/Changed/Same), submitted, approved or rejected by someone other than the submitter, then implemented, which snapshots the old version and raises the revision. A change raised against an older revision is stale and cannot be implemented. Revisions and decided changes are final (database guard).
- Fix found here: editing a BOM's lines failed with a concurrency error (new lines with preset keys were taken for existing rows). Fixed in `ManufacturingService.SaveBomAsync`.

### TM: transport (Partial)
- Carriers (mode, optional GSTIN). Shipments carry one or more dispatched deliveries of one branch; a delivery is on at most one active shipment (unique index) and cannot be cancelled while on one.
- Planned → In transit (vehicle or LR number required; fills the deliveries' transporter, vehicle and LR when empty) → Delivered with proof of delivery, which confirms every delivery on it; or Cancelled, freeing the deliveries. Delivered and cancelled shipments are final (database guard).
- Freight is recorded for planning and carrier comparison; the transporter's bill is booked in purchasing, so nothing is posted. Carrier performance: shipments, on-time %, average transit days, freight per delivery.

### CRM: service contracts (Partial)
- Warranty, AMC and comprehensive AMC contracts for a customer: period, value (reference only; billed by sales invoice), visits included, response time, covered items and serials (none = all equipment).
- Drafted with `sales.create`; activated by a different person with `sales.approve`; overlapping cover for the same equipment is refused. Renewal drafts the next period with the same terms. Active terms and cover cannot change (database guard).
- Service tickets can be raised under an active contract that covers the customer, item and serial on the opening date; each ticket uses a visit, and once the visits are used further tickets are refused. The ticket form lists the covering contracts.

### Not done in Phase 5
- Performance appraisals (HR), S&OP (SCM), document and drawing management (PLM), resource capacity planning (PS), route planning and load optimisation (TM), field technician scheduling (CRM): Planned.

### Migrations (additive; each verified up → down → up on a throwaway database, no pending model changes)
- `20261219143910_P5Workforce`, `20261219145305_P5SupplyChain`, `20261219150725_P5Plm`, `20261219152031_P5Transport`, `20261219153152_P5ServiceContracts` (adds a nullable `service_contract_id` to service tickets; everything else is new tables, triggers and grants).
- Rollback: `dotnet ef database update <previous migration>` drops only what each migration added; take a backup first in production.


### Phase 5 verification (run on 2026-12-19, local)
- Backend: 390 passed, 0 failed (`dotnet test`, real PostgreSQL). The first full run had 1 failure in `NotificationTests`: it asserted that a second pass over the shared notification queue processed nothing, which tests running in parallel can break. It passed alone; the test now relies on its existing single-notification check, which is what proves nothing is sent twice.
- Web E2E on a fresh database: 42 passed, 1 failed, 1 skipped (SMTP). The failure was the Phase 10–12 test: Phase 5 had renamed the sidebar link "Projects & costing"; the original label is restored and the test passed. The Phase 5 spec then failed once on a freshly started dev server (workforce test) and passed on three re-runs (5/5 twice).
- `tsc --noEmit` and ESLint clean.

## 9. Phase 6 delivered (branch, not merged)

### Module switches (Implemented)
- Optional modules can be switched off per company: PP (manufacturing, job work), QM, PM, PLM, SCM, PS, TM and CRM. Accounting, purchasing, sales, inventory, tax, HR and administration are core and always on.
- Enforced by the API, not only the menu: every company route whose area belongs to a switched-off module returns 403 with code `module.disabled`, for every user including administrators. Data is kept; switching back on restores access.
- Viewing needs `company.view`; changing needs `company.manage`. Every change is audited (`company.modules`, before and after). The menu, launcher and modules page hide switched-off modules.

### System health (Implemented)
- Page and `GET /companies/{id}/system/health` (`company.manage`): the same checks as `/health/ready`, database connection, applied and pending migrations, the number of integrity-guard triggers, and backup status.
- Backup status is read from status files written by the backup service (`Backup:StatusFile`, `Backup:DrillStatusFile`, `Backup:OffsiteStatusFile`, Unix time). If the files are not mounted the status is **Unknown** with an explanation; it is never guessed. A backup older than 26 hours or a restore drill older than 9 days is **Stale**, and the people who may open this page are told in the app (see "Backup warnings in the app").
- The server and database are shared by every company on the installation, so server version, database size, environment and migration names are shown only to system administrators. Company administrators see the overall status.

### Business assistant (Partial)
- Runs entirely inside Vornlo: keyword matching over a fixed set of questions, answered from the company's own data through the existing services. Nothing is sent to an external AI service.
- Each topic needs the permission its report needs (and its module switched on); a refused topic answers "not available" with no figures. Answers apply the asker's branch scope and name their source.
- It never posts, approves or submits. Its one action drafts a purchase requisition for items below reorder level (needs `purchase.create` and `inventory.view`, takes an Idempotency-Key); the draft then goes through the normal submit and approval flow.
- The audit log records the intent of each question (`assistant.asked`), not the answer.

### Security review (Phase 6 endpoints)
- `module.disabled` is checked in `CompanyAccess` after the company and actor are resolved, so it cannot be bypassed by calling the API directly. The module switch endpoint accepts only known optional codes (`modules.unknown`).
- System health needs `company.manage`, hides shared-server details from non-system administrators, and returns no connection strings or secrets (asserted in tests). Database errors are logged, not returned.
- Assistant: permission and module checks per topic, branch scope via the actor, draft-only action with idempotency, question length capped at 500 characters. Free text is matched, never executed or sent anywhere.

### Not done in Phase 6
- Free-form questions through a language model, invoice and document extraction: Planned. They need a company-approved AI service and data controls; none is connected.
- Backup status depends on the host mounting the backup status files into the API container; until then it reads Unknown (since done in both
  compose files, see "Nightly backup on the VPS" below).

### Migrations (additive; verified up → down → up on a throwaway database, no pending model changes)
- `P6ModuleSwitches`: adds `companies.disabled_modules` (varchar(200), default ''). Rollback: `dotnet ef database update 20261219153152_P5ServiceContracts` drops the column (switches are lost, data is not).


### Phase 6 verification (run on 2026-12-19, local)
- Backend: 393 passed, 0 failed (`dotnet test`, real PostgreSQL), including 3 new Phase 6 tests (module switches refused by the API and restored; system health with hidden server details for non-system administrators; assistant permissions, denied topics, idempotent draft requisition, audit of intent only).
- Web E2E on a fresh database: 47 passed, 0 failed, 1 skipped (SMTP, needs a mail server). The Phase 6 spec covers switching Transport off and on through the UI (menu and API 403 `module.disabled`), the system health page, and the assistant drafting a requisition.
- `tsc --noEmit` and ESLint clean. Migration `P6ModuleSwitches` verified up → down → up; no pending model changes.

## 10. Phase 7: regression and release safety

### Permission sweep (new tests, read the routing table, so new endpoints are covered automatically)
- Every company-scoped endpoint: anonymous callers get 401; an administrator of a different company gets 404 (or 403). JSON bodies sent to file-upload endpoints get 415 from routing; nothing runs.
- Every write endpoint (378): a Viewer never gets a 2xx or a 5xx. The only writes a Viewer may make touch their own data: asking the assistant, marking their notifications read, their e-mail notification preference.
- Fix found by the sweep: `CompanyAccess` ran after automatic model validation, so a caller from another company sending an invalid body got a 400 validation error instead of 404. It now runs first (order -3000). No data was exposed by the old order: the 400 carried only field errors.

### Deploy safety (deploy-vps.yml)
- When a deploy rebuilds the API (which applies pending migrations on startup), it first dumps the production database with `pg_dump` (custom format) to `<app dir>-predeploy-backups/` (mode 700, files 600, newest 10 kept) and reads it back with `pg_restore --list`. If either step fails, the deploy stops before any build or migration.
- Tested locally with the same `db` service: backup, change data, restore returned the original rows; with the database stopped the step exited 1 and nothing continued.
- Rollback for a deploy: `docs/RUNBOOK.md` §3.7 (corrected on 2026-12-27: the dump goes into a new database, not into the one that is there), with the previous image (`pro-erp-api:prev-backup`, `pro-erp-web:prev-backup`, tagged by every deploy).

### Deploy incident on 2026-12-19 and fix
- The first deploy of PR #10 (main 0886a12) took and verified the database backup (712K, `/opt/pro-erp-predeploy-backups/`), then stopped silently: the deploy script reaches the VPS on stdin (`ssh … bash -s`), and `docker compose exec` (the backup command) read the rest of the script from stdin. Bash saw the end of input and exited 0, so the job showed success. **Nothing was rebuilt and no migration ran**; the site kept serving the previous version. Only the VPS checkout moved to 0886a12.
- Fix: the remote script is one `{ … }` block, so bash reads all of it before running any of it; the dump's stdin is `/dev/null`; and the job now fails unless the script's last line ("Deploy script completed.") appears in its output.
- Tested locally by sending the script through `bash -s` on stdin, as ssh does, against a compose project with `db`, `api` and `web`: the old script stopped after the backup (exit 0) and the new wrapper turned that into a failure (exit 1); the new script ran backup, both rebuilds and the live check to completion.
- Because the VPS checkout is already at 0886a12, an automatic deploy of the fix sees only the workflow file as changed and rebuilds nothing. The API and web are rebuilt with a manual run of the deploy workflow (`target: both`), which takes a fresh backup first.

### Phase 7 verification (run on 2026-12-19, local)
- Backend: 395 passed, 0 failed (`dotnet test`, real PostgreSQL), including the two sweep tests.
- Web E2E on a fresh database: 47 passed, 0 failed, 1 skipped (SMTP). The first Phase 7 run failed the workforce test once; it is the same failure seen in Phase 5 on a freshly started server. Cause: a real bug. If the timesheet editor opened before the employee list arrived, the form showed the first employee but held none, and saving was refused. Fixed: the empty choice is now shown as "Choose an employee" and filled when the list arrives. The maintenance-plan form had the same pattern and got the same fix.


## 11. Gap closure after the menu audit (`docs/MENU_AUDIT.md`)

Work follows the audit's priority list (section 7 there). Each item is listed here once it is built and tested.

### G1 Deploy: wait for the API to be healthy (Implemented)
- What changed: after rebuilding the API, `deploy-vps.yml` now waits up to 5 minutes for the container's health check to pass.
- Why that confirms migrations: the health check calls `/health/ready`, which answers 503 while any migration is pending.
- If the API is not healthy in time: the job fails and prints the API log tail and the rollback commands.
- Previously, a failed migration could still pass the deploy, because only `/` and `/login` on the web app were checked.

### G2 Quality stock: hold, block, release (Implemented)
- **What is new**
  - Items have an **Inspection required** flag.
  - Stock received for such an item goes into **quality stock**, with an automatic inspection lot. This covers goods receipts, production completions and job work receipts.
  - Quality stock is counted and valued, but nothing can issue, deliver, transfer or sell it.
- **Usage decision**
  - Accepted quantity becomes free stock.
  - Rejected quantity becomes **blocked stock**.
  - The same applies to manual lots tied to a receipt: they block rejected free stock, up to what is still there.
- **Ways out of blocked stock**
  - A supplier debit note return takes from blocked stock first.
  - A stock-adjustment issue line marked **From blocked** writes it off.
  - A quality release (`quality.manage`) returns it to free stock. It needs a reason, is capped at the lot's blocked quantity, and is audited.
- **Ledger effect:** quantity and value on hand do not change when stock changes type, so the ledger is untouched.
  - Every stock movement records which stock type it used.
  - Reversals use the same type. For example, cancelling a return puts the goods back into blocked stock.
- **Cancelling the source document:** cancelling the receipt or production order of an undecided automatic lot cancels the lot.
  - Lots are never deleted; the existing database guard forbids it.
  - Once a lot has a decision, results or an NCR, the source can no longer be cancelled.
- **Reports**
  - Availability, POS and the business dashboard count free stock only.
  - MRP, demand planning and low-stock alerts count quality stock as coming back and ignore blocked stock.
  - Availability shows two new columns: *In quality* and *Blocked*.
- **Database**
  - Check constraint: quality + blocked ≤ on hand, both ≥ 0.
  - Lot constraint: blocked ≤ rejected, released ≤ blocked.
- **Limitation:** batches do not carry the stock type. For a batch-tracked item, FEFO picking does not know which batch is held; only the quantities are enforced.
- **Migration** `G2QualityStock` is additive, verified up → down → up with no pending model changes.
  - Down restores the old lot check as `NOT VALID`, so lots cancelled under this version do not block a rollback.
  - Down drops the stock-type quantities; that stock stays on hand as free stock.
- **Tests**
  - `QualityStockTests`, 2 tests: hold, availability, refusal to issue held or blocked stock, GRN cancel with an open lot, decided-lot cancel refusal, release, scrap from blocked, supplier return from blocked and its cancellation, manual-lot rejection.
  - E2E `quality-stock.spec.ts`.

### G3 Supplier bank accounts: masked, maker-checker, audited (Implemented)
- **Model**: `SupplierBankAccount` per supplier, status `Pending → Active / Rejected`, `Active → Superseded`.
  - At most one pending and one active account per supplier (unique filtered index).
  - Database checks: IFSC format, account number 6–34 letters or digits, decided fields present once decided, decider ≠ requester.
  - Guard trigger `rajex_guard_supplier_bank_account`: no deletes, account fields immutable, only the transitions above, an approval is final (`ledger_integrity`).
- **Permission** `suppliers.bank`: see full account numbers and request changes. Granted to Administrator in existing companies by the migration; new companies also give it to Accountant. Other users with `suppliers.view` see only the last four digits; the server masks, not the screen.
- **Approval**: a different user with `payments.approve` approves or rejects (reason required). The requester cannot decide their own request (403). Approval supersedes the previous active account in the same transaction.
- **Audit**: `supplier_bank.requested / approved / rejected`, with the number masked; full numbers are never written to the audit log (tested).
- **API**: `GET/POST suppliers/{id}/bank-accounts`, `POST .../{bankId}/approve`, `POST .../{bankId}/reject`.
- **UI**: Suppliers → **Bank** opens current, pending and history, the request form, and Approve/Reject for payment approvers.
- **Not yet**: supplier payments do not yet print or export the active account (bank-file export is a later item).
- **Migration** `G3SupplierBank` is additive; verified up → down → up with no pending model changes. Down drops the table, trigger and permission grant, so rolling back loses any bank accounts entered; restore them from the pre-migration backup the deploy takes.
- **Tests**: `SupplierBankTests` (validation, masking per permission, maker-checker on approve and reject, supersede, history, DB guard, audit has no full numbers); E2E `supplier-bank.spec.ts`.

### G4 Supplier advances: adjust against later bills (Implemented)
- **What existed**: a supplier payment can be posted with no or partial allocation (Dr supplier payable, Cr bank); the remainder is an advance on the supplier's sub-ledger.
- **What was missing and is now added**: adjusting that advance against posted bills that arrive later.
  - `SupplierAdvanceAdjustment`: payment, bill, amount, date, note, status `Active → Reversed` (who, when, reason).
  - Matching only, no journal: both sides already sit on the supplier's payables account, so nothing is posted twice.
  - Limits, checked under row locks (payment, then bill): amount ≤ the payment's remaining advance and ≤ the bill's outstanding; same supplier; both posted; date not before either document.
  - Bill outstanding, open-bill filter, supplier aging (by adjustment date), debit-note limits and payment allocation limits all count active adjustments.
  - A payment or bill with an active adjustment cannot be cancelled until the adjustment is reversed.
  - `Idempotency-Key` on the adjust call; a retried request returns the first adjustment.
  - Guard trigger `rajex_guard_supplier_advance_adjustment`: no deletes, amounts and links immutable, a reversal is final.
- **Permissions**: adjust needs `payments.create`; reverse needs `payments.approve` and a reason. Both audited (`supplier_advance.adjusted / reversed`).
- **API**: `GET supplier-payments/advances?supplierId=`, `GET supplier-payments/adjustments?supplierInvoiceId=`, `GET/POST supplier-payments/{id}/adjustments`, `POST .../{adjustmentId}/reverse`. The payment view adds `adjustedAmount`.
- **UI**: payment screen → **Advance adjustments** card (advance left, history, adjust form, reverse).
- **Not yet**: TDS deducted at the time of an advance (sections where TDS is due on payment) is not computed on the advance; it is still taken on the bill. A separate "advances to suppliers" asset account is not used; the advance stays as a debit on the supplier's payables account, which the aging report shows as unallocated.
- **Migration** `G4SupplierAdvances` is additive; verified up → down → up with no pending model changes. Down drops the table and trigger; rolling back loses adjustments (bills and payments are untouched), so restore from the pre-migration backup if needed.
- **Tests**: `SupplierAdvanceTests` (limits, date, idempotent replay, over-settlement refused both ways, open-bill filter, cancel blocked, reversal rights and reason, DB guard, audit count); E2E `supplier-advance.spec.ts`.

### G5 Maintenance spares from stock (Implemented)
- **Link**: a stock adjustment of kind Issue (spares out) or Receipt (unused spares back) can name a maintenance work order (`maintenanceWorkOrderId`). A database check allows the link only on those two kinds.
  - The work order must be visible to the user (company and branch) and not cancelled, checked when the draft is saved and again when it is posted.
  - The adjustment still posts its own journal (Dr the chosen ledger, e.g. repairs and maintenance; Cr inventory) and stock movements exactly as before; nothing is posted twice.
- **Cost on the order**: `sparesCost` = posted issues less posted returns linked to the order, from the posted stock values; `spareDocuments` counts them. `partsCost` stays the hand-entered figure for outside parts and services. The maintenance report's parts cost per equipment now adds both.
- **Cancel**: a work order with posted or pending spare documents cannot be cancelled (`work_order.spares`); cancel those stock documents or return the spares first.
- **Returns** are valued at the unit cost entered on the receipt, like any stock receipt.
- **API**: stock adjustment input and view carry `maintenanceWorkOrderId` (view also `maintenanceWorkOrderNumber`); `GET stock-adjustments?workOrderId=`; work-order view adds `sparesCost`, `spareDocuments`.
- **UI**: work order → **Spares from stock** card (cost, linked documents, **Issue spares** opens a new stock issue with the order filled in); the stock adjustment form has a work-order selector for issues and receipts; the adjustment page links back to the order.
- **Not yet**: no cost-centre dimension on the journal; spare reservation against planned work orders.
- **Migration** `G5MaintenanceSpares` adds a nullable column, index, foreign key and check; verified up → down → up with no pending model changes. Down drops the column (the stock documents themselves stay).
- **Tests**: `MaintenanceSparesTests` (kind check, unknown order, issue cost, return, report total, cancel refused, cancelled order refused); E2E `maintenance-spares.spec.ts`.

### G6 Production order hold, resume, reschedule (Implemented)
- **Hold**: a Released or InProgress order can be put on hold with a reason (`inventory.adjust`). While held, material issue, completion and shop-floor confirmations are refused (`production.on_hold`). Stock and journals already posted are not touched. Holding a held order changes nothing.
- **Resume** clears the hold; the audit entry records the hold reason and how many hours it lasted.
- **Reschedule**: Draft, Released or InProgress orders get a new planned date with a reason; not before the order date; `rescheduleCount` counts the moves; each move is audited with the old and new dates.
- **Cancel** still works on a held order and clears the hold.
- **Database**: check `ck_production_orders_hold` allows a hold only on Released/InProgress orders and only with a reason and time.
- **API**: `POST manufacturing/orders/{id}/hold` (reason), `/resume`, `/reschedule` (plannedDate, reason). The order view adds `onHold`, `holdReason`, `heldAt`, `rescheduleCount`.
- **UI**: production order screen: **Put on hold**, **Resume**, **Reschedule**; a warning banner while held; the list shows an "On hold" badge.
- **Not yet**: MRP still counts held orders as planned supply and demand; no capacity-based rescheduling.
- **Migration** `G6ProductionHold` adds five columns and the check; verified up → down → up with no pending model changes. Down drops them (hold state and reschedule count are lost; the audit log keeps the history).
- **Tests**: `ProductionHoldTests` (draft cannot be held, date and reason checks, viewer refused, issue/confirm/complete blocked while held, reschedule while held, completed order refused, DB check, audit counts); E2E `production-hold.spec.ts`.

### P2.1 Cash and bank book (Implemented)
- **Report**: `GET reports/cash-book/{accountId}?from&to&branchId` (`reports.view`) for an account whose subtype is Cash or Bank (else `cash_book.account`). Opening balance from all posted lines before `from`; then each day with its opening, receipts (debits), payments (credits) and closing, and every voucher with a running balance. Particulars are the other accounts of the voucher (up to three names, then "and N more").
- **Negative cash**: for Cash accounts, days that close below zero are listed in `negativeDays` and the screen warns. Bank accounts are not flagged (an overdraft can be legitimate).
- **Limits**: up to 366 days (`report.range`) and 20,000 lines (`report.too_large`); refused, never cut short. CSV / Excel / PDF export with opening, day totals and closing rows.
- **UI**: Reports → **Cash and bank book**; the account list offers only cash and bank ledgers.
- **No schema change.**
- **Tests**: `CashBookTests` (opening, day totals, running balance, particulars, negative day, bank book, period carry-forward, export, wrong account, range, permission); E2E `cash-book.spec.ts`.

### P2.2 Payment proposal (payment run) (Implemented)
- **Due list**: `GET payment-proposals/due-bills?dueOnOrBefore&branchId&supplierId` (`purchase.view`): posted bills with an outstanding balance due by the cut-off, oldest due first, with days overdue and the live proposal (if any) already holding each bill.
- **Proposal**: `POST payment-proposals` (`payments.create`, `Idempotency-Key`) with branch, proposal date, payment date, cut-off, paid-from bank/cash ledger and mode. Without `lines` it takes every free due bill in full; with `lines` the user picks bills and amounts (part payment allowed). Up to 500 bills. A bill can be on only one live (draft, awaiting approval, approved) proposal; amounts must fit the outstanding; bills must be posted, of the same branch and of active suppliers. Drafts can be edited (`PUT`).
- **Approval**: `submit` → `approve` (`payments.approve`, not the maker, within the approver's limit for the whole total) or `reject` with a reason (back to draft). When the company does not require payment approval, submit approves it directly (audited as self-approved). Every check is repeated at approval with the bills locked.
- **Execute**: `POST payment-proposals/{id}/execute` (`payments.create`) creates and posts one supplier payment per supplier, allocated to the chosen bills, in a single transaction: either all post or none. The proposal's approver is recorded as each payment's approver. Retrying an executed proposal returns it unchanged (no double payment). If a bill was settled meanwhile, execution is refused (`payment.over_allocation`) and nothing is paid; cancel the proposal and build a new one.
- **Cancel**: drafts and pending proposals by the maker; approved ones need `payments.approve` and a reason. Executed proposals cannot be cancelled (cancel the individual payments, which re-opens the bills as before).
- **Database**: `payment_proposals`, `payment_proposal_lines` (amount > 0, one line per bill per proposal); check `ck_payment_proposals_state`; guard triggers make executed/cancelled proposals final, an executed proposal's lines unchangeable and proposals undeletable (`ledger_integrity`).
- **UI**: Purchasing → **Payment proposals**: list; new proposal from the due list (tick bills, edit amounts, running total); proposal screen with per-supplier totals, approve / reject / execute / cancel, and links to the posted payments.
- **Not yet**: bank payment file (NEFT/RTGS bulk upload) export, TDS deduction at payment time, approving a proposal inside the approval inbox (it is counted there and decided on its own page).
- **Migration** `P2PaymentProposals`: verified up → down → up on a scratch database, no pending model changes. Down drops both tables and triggers (proposal history is lost; the payments it created remain).
- **Tests**: `PaymentProposalTests` (due list and order, permission, auto-fill, idempotency, one live proposal per bill, over-payment, edit only in draft, maker-checker, execute once per supplier, retry safety, outstanding after payment, DB guard, stale proposal pays nothing, cancel with reason frees the bills, reject back to draft); E2E `payment-proposal.spec.ts`.

### P2.3 Dunning and collection follow-up (Implemented)
- **Candidates**: `GET dunning/candidates?asOf&branchId&minDaysOverdue=1&intervalDays=7` (`sales.view`): customers with posted invoices overdue by at least the minimum days, with total overdue, oldest days, the last issued reminder and the next level. A customer is held back (with the reason shown) when reminded within the interval, when a promise to pay is not yet due, or when inactive.
- **Levels**: 1 friendly reminder → 2 second reminder → 3 final notice, escalating from the last issued (not cancelled) reminder once the interval has passed; back to level 1 after 90 quiet days.
- **Run**: `POST dunning/runs` (`sales.create`, `Idempotency-Key`) issues one reminder per chosen eligible customer listing the overdue invoices as of that date (a snapshot); others are returned as skipped with the reason. A retry with the same key returns the same reminders; the database allows only one issued reminder per customer per day.
- **Reminder**: `GET dunning/notices`, `GET dunning/notices/{id}` (with the outstanding now beside the amount then); printable letter whose wording follows the level. **Nothing is emailed automatically**; the user prints or sends it. `POST dunning/notices/{id}/cancel` (`sales.approve`, reason) — a cancelled reminder does not count for escalation.
- **Follow-up log**: `GET dunning/customers/{id}` (overdue invoices, reminders, notes) and `POST dunning/customers/{id}/notes` (`sales.create`): call, email, visit, promise to pay (date and amount required), dispute, other; optionally tied to one invoice; not in the future. A promise whose date has passed while the customer is still overdue is shown as broken.
- **Database**: `dunning_notices`, `dunning_notice_lines`, `collection_notes` with checks (`ck_dunning_notices`, `ck_dunning_notice_lines`, `ck_collection_notes`) and guard triggers: reminders cannot be deleted or altered (only cancelled, once), lines and follow-up notes are append-only (`ledger_integrity`).
- **UI**: Sales → **Collections and dunning**: overdue customers with select / issue, recent reminders; reminder letter page (print, cancel); customer collection page (overdue invoices, add follow-up, log, reminders).
- **Not yet**: emailing reminders to customers, interest or fee on the reminder, credit block driven by dunning level.
- **Migration** `P2Dunning`: verified up → down → up on a scratch database, no pending model changes. Down drops the three tables and their triggers (reminder history and notes are lost).
- **Tests**: `DunningTests` (candidates and order, rules, permission, run, idempotent retry, one per day, interval hold, escalation, promise validation and hold, broken promise, cancel needs approver and reason, cancelled level ignored, DB guards); E2E `dunning.spec.ts`.

### P2.4 Purchase order amendment with versions (Implemented)
- **Request**: `POST purchase-orders/{id}/amendments` (`purchase.create`, reason required, `Idempotency-Key`) on an **approved** order: change line quantities (never below what is received or invoiced), change rates on lines with nothing received or invoiced, add lines (same item, unit, account and GST checks as a new order), change the expected date (not before the order date) and terms. Lines from a requisition or contract keep their quantity and rate (their reservations are not re-done). One amendment awaiting approval per order (database unique index); "nothing would change" is refused.
- **Approval**: with purchase approval on, another user with `purchase.approve` approves (`/approve`, within their limit for the larger of the old and new totals) or rejects with a reason (`/reject`); the requester can withdraw (`/withdraw`). With approval off, the request is applied at once. Every rule is re-checked at approval against the order as it is then (receipts may have arrived). Cancelling or short-closing the order is refused while an amendment is pending.
- **Versions**: each applied amendment raises the order's `amendmentNo` (shown on the order); `GET purchase-orders/{id}/amendments` lists every request with old and new quantity/rate per line, old and new totals, dates and terms, and who decided.
- **Database enforcement**: the existing guards that freeze approved orders now allow a change of total, amendment number, line quantity/rate and new lines **only** inside the database transaction that applied an approved amendment (`rajex_po_amending`, matched by `txid_current()`); account and GST rate of existing lines, supplier, branch and number stay frozen. Amendments cannot be deleted, are final once decided, and their lines are append-only.
- **UI**: purchase order screen → **Amendments** card: amend dialog (quantities, rates, new lines, date, terms, reason), history with approve / reject / withdraw; the header shows the current amendment number.
- **Not yet**: amendment PDF / re-sending the revised order to the supplier, amending requisition- or contract-linked lines.
- **Migration** `P2PoAmendments`: adds `purchase_orders.amendment_no`, two tables and the triggers, and replaces the two purchase-order guard functions; Down drops them and restores both guard functions exactly as `PurchasingIntegrityGuards` created them (checked). Verified up → down → up, no pending model changes.
- **Tests**: `PoAmendmentTests` (permission, below-received, rate after receipt, date, totals, idempotency, one pending, cancel blocked while pending, DB refuses direct changes, maker cannot approve, applied values and version, decided amendments final, reject, withdraw, no-change, history; immediate apply without approval and approved-only); existing purchasing tests still pass; E2E `po-amendment.spec.ts`.

### P2.5 Pick list and packing (Implemented)
- **Pick list**: `POST deliveries/{id}/pick-list` (`sales.deliver`, `Idempotency-Key`) on a **draft** challan with stock items: one line per stock line with the quantity, batch and the item's default bin when that bin is active in the dispatch warehouse. One live (open or picked) pick list per delivery (database unique index). `GET pick-lists` is the store's queue (open by default), `GET pick-lists/{id}`.
- **Picking**: `POST pick-lists/{id}/confirm` records the quantity picked and, optionally, the bin actually used (must be an active bin of the dispatch warehouse). Every line must be picked in full: a short pick is refused (`pick.short`); the user cancels the pick list (`/cancel`, reason), corrects the challan and makes a new one. Retrying a confirmed pick list returns it unchanged.
- **Packing**: `POST deliveries/{id}/packages` adds a carton/pallet/bag with gross weight (net ≤ gross), dimensions, marks and contents per challan line; over-packing is refused (`pack.over`); packing waits for an open pick list to be confirmed (`pack.not_picked`). `DELETE deliveries/{id}/packages/{packageId}` while the challan is a draft. `GET deliveries/{id}/packing` shows the pick list, cancelled pick lists, packages, picked/packed per line, total gross weight and what blocks dispatch.
- **Dispatch rules** (in `DeliveryService`, under the lock on the delivery row): a challan with a live pick list cannot be edited (`delivery.picking`) and is not dispatched until the pick list is picked (`delivery.pick_open`); once anything is packed, every line must be packed in full (`delivery.pack_incomplete`); a challan with packages cannot be edited (`delivery.packed`). Cancelling a draft challan cancels its pick list. Picking stays optional: a challan with no pick list and no packages dispatches as before.
- **Database enforcement**: pick lists cannot be deleted, a cancelled pick list is final and a picked one can only be cancelled; pick-list lines change only while the pick list is open (bin and picked quantity only); packages and their contents change only while the delivery is a draft.
- **Fix found on the way**: editing a draft challan always failed with a concurrency error (new lines were saved as updates). The new lines are now inserted; covered by the new test.
- **UI**: delivery screen → **Picking and packing** card (create pick list, record picking with bin choice, cancel, add/remove packages, print packing list); **Sales & Distribution → Pick lists** queue.
- **Not yet**: partial / wave picking across several challans, stock by bin (stock is still held per warehouse; bins are guidance), shipping labels.
- **Migration** `P2PickPack`: four tables and three guard functions; Down drops the triggers, functions and tables. Verified up → down → up, no pending model changes.
- **Tests**: `PickPackTests` (permission, default bin, idempotency, one live pick list, queue, challan frozen, dispatch blocked until picked and fully packed, short pick, bin of another warehouse, over-pack, weights, cancel blocked when packed, post-dispatch changes refused by service and database, cancel unfreezes and allows editing, draft cancel cancels the pick list, no-stock challan); `SalesTests` and `InventoryTests` still pass; E2E `pick-pack.spec.ts`.

### P2.6 Backflush and multi-level MRP (Implemented)
- **Backflush**: `POST manufacturing/orders/{id}/complete` with `backflush: true` completes a **released** order in one step: each component is issued for planned quantity × (good + scrap) / planned output (3 decimals), posted Dr WIP / Cr inventory, and the finished goods are received (Dr FG inventory / Cr WIP + overhead) in the same transaction, under one stock lock for components and finished item. Refused when materials were already issued (`production.backflush_state`), for serial-tracked components (they need their serial numbers: `production.backflush_serial`), before the order date, or while on hold. The order is marked `backflushed`; cancelling it reverses both postings like any completed order. Scrap must not be negative.
- **Multi-level MRP**: `GET manufacturing/mrp` now gives every stock item a low-level code (deepest position in any active BOM) and plans level by level: gross requirement = open sales orders + dependent demand from the net shortages of its parents + components still to be issued to **released** production orders + reorder level; a manufactured item's shortage is exploded through its BOM (with scrap) into its components. Rows add `level`, `productionComponentDemand` and `drivenBy` (parent items); the report adds `levels` and `levelsCapped` (a structure deeper than 25 levels is not exploded further and is flagged). Before this, only finished goods were exploded one level, so sub-assemblies never passed demand to their raw materials and released orders' unissued components were ignored. MRP still only plans; it creates nothing.
- **BOM loops**: saving a BOM, and implementing an engineering change, is refused when a component would (through other active BOMs, at any depth) need the finished item again (`bom.circular` / `eco.circular`); before, only a direct self-reference was caught.
- **UI**: production order → **Complete with backflush** (released orders) and a "Backflushed" marker; MRP page shows the level, demand for released orders, which parents drive each requirement, and the number of BOM levels. CSV/Excel export carries the new columns.
- **Not yet**: lot sizing / minimum order quantities, lead-time offsetting (time-phased buckets), creating purchase requisitions or production orders from the MRP result.
- **Migration** `P2Backflush`: adds `production_orders.backflushed` (default false); Down drops it. Verified up → down → up, no pending model changes.
- **Tests**: `BackflushMrpTests` (permission, normal completion still needs issue, proportional issue 19.8 of 22, costs, WIP cleared, stock, retry, issued order cannot be backflushed, cancel reverses; three-level explosion with on-hand and released-order netting, released-order component demand, drivenBy, levels, loop refused, export); `Phase10TallySapTests`, `ProductionHoldTests` and engineering-change tests still pass; E2E `backflush-mrp.spec.ts`.

### P2.7 Sales margin report (Implemented)
- `GET reports/sales-margin?from&to&branchId&groupBy=Item|Customer|Invoice&format` (`reports.view` **and** `inventory.view`, because stock cost is shown; up to a year; branch scope applied).
- **Revenue** = taxable value of posted invoices in the period (GST excluded, as booked to income). **Cost** = dispatch cost of the delivery-challan line billed, pro rata to the quantity billed (`CostValue × billed / dispatched`); for a retail POS line, the cost of the stock issued at the counter (the `PosCogs` movements of the line). Posted credit notes (by note date) reduce revenue; sales returns also put their returned cost back; debit notes add revenue.
- Lines with no stock cost (services, non-stock items) are reported as **uncosted revenue** and left out of margin % (margin % is on costed revenue only, `null` when there is none), so a service line never shows as a 100% margin.
- Totals carry credit-note revenue and returned cost. CSV/Excel/PDF export.
- **UI**: Reports → **Sales margin** (group by item / customer / invoice, totals, uncosted revenue).
- **Not yet**: margin by salesperson or item group; landed-cost adjustments made after dispatch are not reflected in the dispatch cost.
- No schema change. **Tests**: `SalesMarginTests` (pro-rata cost 6/10, return and credit note netting, service line uncosted, groupings, empty period, range, permissions, export; counter sales with a price reduction); E2E `sales-margin.spec.ts`.

### P2.8 Financial ratios (Implemented)
- `GET reports/financial-ratios?from&to&branchId&format` (`reports.view`; up to a year; branch scope applied). Built on the balance sheet as at `to` and the profit and loss for the period, so it always agrees with those reports.
- **Liquidity**: current, quick (current assets less inventory, WIP, goods in transit and stock with job workers), cash. **Leverage**: debt to equity, equity ratio. **Profitability**: gross margin (cost-of-goods-sold ledgers), net margin, return on equity, return on assets (period figures, not annualised). **Efficiency**: debtor days, creditor days (payables ÷ posted supplier bills), inventory days.
- Current vs non-current follows each account's cash-flow category (same rule as the cash-flow statement): Operating = working capital, Investing assets = non-current, Financing liabilities = borrowings. A long-term loan ledger must be set to Financing to count as debt (the default "Long-term Borrowings" ledger is).
- A ratio whose denominator is zero is returned as `null` ("n/a"), never 0; debt to equity and ROE are `null` when equity is zero or negative. Each ratio carries its formula, numerator and denominator. CSV/Excel/PDF export.
- **UI**: Reports → **Financial ratios**.
- **Known limits**: debtor days compare GST-inclusive receivables with GST-exclusive income (noted on the ratio); averages use closing balances, not average balances.
- No schema change. **Tests**: `FinancialRatiosTests` (empty ledger all n/a, each ratio against hand-computed values, Financing loan as debt, range, permissions, export); E2E `financial-ratios.spec.ts`.

### P2.9 Accruals with auto-reversal (Implemented)
- A journal voucher (type Manual) can carry **Auto-reverse on** (`autoReverseOn`): after the journal date and within a year. Opening, system and reversal journals cannot. The date is fixed once the journal leaves draft (database guard `rajex_guard_journal_auto_reverse`) and checked by `ck_journals_auto_reverse_after_date`.
- `GET journals/auto-reversals?asOf` (`journal.view`, branch scope): posted accruals not yet reversed, with `due` when the reversal date is on or before `asOf`.
- `POST journals/auto-reversals/run {asOf}` (`journal.reverse`; `asOf` up to today): posts the reversal of each due accrual **dated on its own auto-reversal date**, each in its own transaction through the normal reversal path (open-period check, numbering, audit). One failure (e.g. a closed period) is reported with its code and does not stop the others; it stays pending. Re-running is safe — a reversed journal is no longer pending, and a concurrent reversal returns the existing one.
- Deliberately **not** posted by a background job: a person with reversal rights runs it (human approval for postings). The run is audited (`journal.auto_reversal_run`).
- **UI**: Finance → **Accruals** (pending list, Due/Scheduled, "Post due reversals", results with failures); journal form "Auto-reverse on"; journal page shows the scheduled reversal.
- **Migration** `20261220070520_P2Accruals`: nullable `journals.auto_reverse_on`, partial index on pending accruals, check constraint and guard trigger. Rollback: `Down` drops the trigger, function, constraint, index and column (accrual dates are lost; posted journals and reversals are untouched). Verified up → down → up on a scratch database.
- **Tests**: `AccrualTests` (date and type validation, due vs scheduled, closed period fails only that accrual, reversal dated on the accrual date, reopen and re-run, idempotent re-run, liability back to zero, permissions, future `asOf`); E2E `accruals.spec.ts`.

### P2.10 Asset physical verification (Implemented)
- `asset-verifications` (view: `assets.view`; create, record, complete, cancel: `assets.manage`; branch scope applied). Creating a count sheet snapshots the branch's **capitalised** assets — optionally only those at one location (case-insensitive) — with expected location, custodian and net book value. Draft and disposed assets are not listed. Idempotency-Key supported; one open sheet per branch (`ux_asset_verifications_open`, plus a branch row lock); up to 5,000 assets per sheet.
- `PUT {id}/results` records Found (condition Good / Damaged / Idle / Obsolete required; found location defaults to the expected one), Not found, or back to "to check", with remarks; who and when are stored. `POST {id}/complete` requires every asset checked; `POST {id}/cancel` requires a reason.
- Summary: not found (with book value), not in good condition, found at a different location.
- **No ledger posting.** A missing, damaged or moved asset is followed up with a transfer, impairment or disposal on the asset itself, which keeps its own maker–checker approval. The sheet links to each asset.
- A completed or cancelled sheet is frozen and sheets are never deleted; lines cannot be deleted or re-pointed (guards `rajex_guard_asset_verification`, `rajex_guard_asset_verification_line`). Creation, completion and cancellation are audited.
- **UI**: Finance → **Asset verification** (start a sheet, list) and the sheet page (record results, summary, complete, cancel).
- **Migration** `20261220071427_P2AssetVerification`: two new tables, indexes, check constraints and guard triggers. Rollback: `Down` drops the triggers, functions and both tables (verification history is lost; assets and the ledger are untouched). Verified up → down → up on a scratch database.
- **Tests**: `AssetVerificationTests` (location filter, draft asset excluded, snapshot book value, idempotent create, one open sheet per branch, condition required, completion blocked while assets are unchecked, summary, permissions, frozen after completion, nothing posted, cancel with reason); E2E `asset-verification.spec.ts`.

### P2.11 PF ECR and ESI return files (Implemented)
- **Mapping, not rates**: `GET/PUT statutory-return-settings` (view `payroll.view`, save `payroll.manage`, audited) maps the company's own pay components — PF wage earnings, employee PF deduction, pension (EPS) and employer PF contributions, a pension/EDLI wage ceiling entered by the company (blank = none), ESI wage earnings (none = gross), employee and employer ESI. Component kinds are checked. No statutory rate or ceiling is built in.
- `GET payroll-runs/{id}/pf-ecr` (preview) and `?format=txt` (file); `GET payroll-runs/{id}/esi-return` and `?format=csv`. Only from an **approved** run; figures come from the run's frozen payslip lines.
- ECR: one line per member with an employee PF deduction this month, fields `UAN, name, gross, EPF wages, EPS wages, EDLI wages, EPF contribution, EPS contribution, EPF−EPS difference, NCP days (loss-of-pay days), refund of advances (0)` joined by `#~#`, whole rupees. EPS wages are zero when there is no pension contribution.
- ESI: employees with an ESI deduction or employer contribution; columns IP number, name, days (payable days), total monthly wages, reason code (blank), last working day (if the employee exited in the month).
- Employees with a missing or malformed UAN (12 digits) or IP number (10 digits) are **listed as exceptions and left out**, never sent blank; zero-day ESI rows are flagged to add a reason code on the portal. Names are stripped of separator characters.
- Files carry statutory IDs, so they need `hr.personal` as well as `payroll.view`; branch scope applies; each download is audited (`payroll.pf_ecr_exported`, `payroll.esi_return_exported`). Nothing is uploaded to EPFO/ESIC from the system — the user uploads the file.
- **Known limits**: the ECR layout follows the published ECR text format; check it against the portal's current specification before first use. Arrears, international workers and the ESI reason-code list are not handled.
- **UI**: HR → **PF / ESI returns** (mapping, month, previews with exceptions, downloads).
- **Migration** `20261220072526_P2StatutoryReturns`: `statutory_return_settings` (one row per company). Rollback: `Down` drops the table (mapping only). Verified up → down → up on a scratch database.
- **Tests**: `StatutoryReturnTests` (kind validation, draft run refused, permissions incl. hr.personal, pension ceiling, missing UAN/IP exceptions, eligibility limit respected via payslips, exact ECR line, ESI CSV, audit); E2E `statutory-returns.spec.ts`.

### P2.12 Supplier statement reconciliation (Implemented)
- `vendor-reconciliations` (view `purchase.view`; create, edit, match, complete, cancel `purchase.invoice`). Covers the whole supplier ledger, so a branch-restricted user is refused (403). Idempotency-Key supported.
- The supplier's statement (date, reference, description, debit = their bills, credit = our payments / their credit notes) and its closing balance are entered for a period of up to a year; the page accepts rows pasted from a spreadsheet (comma or tab, DD/MM/YYYY or ISO dates).
- **Matching** against our payables-ledger entries for that supplier and period (all branches): (1) bill number — the statement reference against the supplier invoice number, ignoring case, punctuation and leading zeros (an amount difference is reported, not hidden); (2) same side and same amount within 7 days, closest date first. One entry answers one line (unique index). Users can pin or clear a match; pinned matches survive re-matching and an automatic match gives way to a pinned one.
- **Explained difference**: statement balance − our closing = only in their statement − only in our books + amount differences + unexplained (in practice the opening-balance difference). Each part is shown.
- **No posting**: corrections go through the normal bill, debit note or journal. Completing freezes the reconciliation and its lines (guards `rajex_guard_vendor_reconciliation`, `rajex_guard_vendor_statement_line`); never deleted. Create, update, complete and cancel are audited.
- **UI**: Purchasing → **Supplier reconciliation** (paste statement, list) and the reconciliation page (summary, statement lines with match state and manual matching, our unmatched entries).
- **Migration** `20261220073631_P2VendorReconciliation`: two tables, indexes, checks, guard triggers. Rollback: `Down` drops triggers, functions and tables (reconciliation history only; the ledger is untouched). Verified up → down → up on a scratch database.
- **Tests**: `VendorReconciliationTests` (bill-number match across formats, amount difference, payment matched by amount and date, only-in-statement, only-in-ledger, zero unexplained, opening difference unexplained, side check on manual match, clear and pin, permissions, frozen once complete); E2E `vendor-reconciliation.spec.ts`.

### P2.13 Standard costing (Implemented)
- `standard-costs` (list and view `inventory.view`; roll-up, manual entry and cancel `items.manage`; release `inventory.approve`, by a different person from the preparer).
- **Roll-up** `POST standard-costs/roll-up {itemId, bomId?, effectiveFrom, lotSize}`: material = each BOM line's quantity × (1 + scrap %) ÷ BOM output quantity, at the component's cost — its released standard in force on the date, else rolled up from its own active BOM (up to 25 levels), else the moving-average cost on hand, else the last receipt cost, else **no cost** (flagged). Conversion = each routing operation's (setup ÷ lot size + run minutes per unit) × work-centre hourly rate ÷ 60. Overhead = BOM standard overhead ÷ output quantity. Every element is stored as a line with its cost basis. An item with several active BOMs must name one.
- **Manual** `POST standard-costs` for bought-in items (material, conversion, overhead).
- **Release** is refused while any line has no cost, for the preparer, or if a released standard already exists for that item and date. A released standard is never changed or deleted (guards `rajex_guard_standard_cost`, `rajex_guard_standard_cost_line`); a newer standard is released from a later date. Release, roll-up, creation and cancellation are audited.
- **Benchmark only**: stock stays valued at moving average and nothing is posted.
- **Variance report** `GET reports/standard-cost-variance?from&to[&branchId][&format=csv|xlsx|pdf]` (`reports.view` + `inventory.view`): purchase price variance (goods receipts at actual vs standard on the receipt date) and production variance (finished goods received from production orders at actual cost vs standard). Positive = adverse. Items without a standard on the date are counted, not shown.
- **UI**: Production Planning → **Standard costs** (roll-up or manual draft, cost breakdown with cost basis, release, cancel); Reports → **Standard cost variance**.
- **Migration** `20261220075632_P2StandardCost`: two tables, unique released-standard index per item and date, checks, guard triggers. Rollback: `Down` drops triggers, functions and tables (standards only; stock and ledger untouched). Verified up → down → up on a scratch database; no pending model changes.
- **Tests**: `StandardCostTests` (lot size and BOM checks, missing component cost blocks release, manual standard used by the roll-up, totals 27 + 70 + 3, self-release refused, release retry, duplicate date, released cannot be cancelled, database guard, production variance against actual, CSV export, permissions); E2E `standard-costs.spec.ts`.

### P2.14 Account (open-item) reconciliation (Implemented)
- `gl-clearings` (view `accounts.view` + `journal.view`; clear and undo `journal.post`). Covers the whole ledger, so branch-restricted users are refused (403). Idempotency-Key supported on clearing.
- For balance-sheet ledgers such as suspense, clearing accounts, staff advances and deposits. Payables, receivables and bank ledgers are refused (`gl_clearing.account_subledger`); they have their own reconciliations. Income and expense ledgers are refused (`gl_clearing.account_pnl`).
- **Open items** `GET gl-clearings/open-items?accountId&asOf[&format=csv|xlsx|pdf]`: posted entries on or before the date that are not in an active clearing dated on or before it, with age and ageing buckets (0–30, 31–60, 61–90, 91–180, over 180 days). The open items always sum to the account balance.
- **Clear** `POST gl-clearings {accountId, clearingDate, journalLineIds, notes}`: at least two posted entries on that account that net exactly to zero, none already cleared (unique index on active lines), clearing date not before the latest entry and not in the future. Clearings of one account are serialised by a row lock. Numbered `GLC…`.
- **Suggestions** `GET gl-clearings/suggestions`: same journal reference (ignoring case and punctuation) netting to zero, then debit/credit pairs of the same amount (same party preferred, closest date). Suggestions only; the user confirms each.
- **Undo** `POST gl-clearings/{id}/reverse {reason}`: the clearing stays on record as reversed and its entries are open again.
- **No posting**: a difference is settled by posting a normal journal and clearing it with the items it corrects.
- **Database guards**: a clearing can only go Active → Reversed and is never deleted (`rajex_guard_gl_clearing`); reversing opens its lines in the same statement (`rajex_gl_clearing_reversed`); lines are added only to an active clearing and change only when it is reversed (`rajex_guard_gl_clearing_line`).
- **UI**: Finance → **Account reconciliation** (account and date, balance, ageing, suggested clearings, tick-and-clear with the selected net, history with undo).
- **Migration** `20261220102053_P2GlClearing`: two tables, indexes, checks and triggers. Rollback: `Down` drops triggers, functions and tables (clearing history only; journals untouched). Verified up → down → up on a scratch database; no pending model changes.
- **Tests**: `GlClearingTests` (balance equals open items; subledger and P&L accounts refused; reference and amount suggestions; permission, unbalanced, date, too few lines and wrong account refused; idempotent retry; already cleared; as-of before the clearing; CSV; database guards; undo with reason reopens; audit); E2E `account-clearing.spec.ts`.

### P2.15 Requests for quotation with evaluation (Implemented)
- `rfqs` (view `purchase.view`; create, edit, issue, score, award, cancel `purchase.create`). Branch access follows the requisition. Idempotency-Key supported on create.
- An RFQ is raised for an **approved requisition** with an RFQ date, a response date, invited suppliers (active; at least two to issue), terms, a **technical weight** (0–100 %, price gets the rest) and a **minimum technical score**. One live (draft or issued) RFQ per requisition (unique index). Issuing numbers it (`RFQ…`) and fixes its terms and weights.
- **RFQ document**: the RFQ page prints a copy per supplier (company, supplier, items and quantities, blank rate / GST / delivery columns, response date, terms). Nothing is emailed by the system.
- Supplier answers are recorded as **supplier quotations** against the same requisition (existing screen and checks).
- **Evaluation** `GET/PUT rfqs/{id}/evaluation`: the buyer enters each bidder's technical score (0–100), notes, or marks it declined. Price score = lowest taxable value among complete, valid, technically qualified quotations ÷ the bidder's × 100. Weighted = technical × weight + price × (100 − weight). Standings: ranked, technical score due, below the technical minimum, does not cover every line, expired, no quotation, declined. Late quotations (dated after the response date) are flagged.
- **Award** `POST rfqs/{id}/award {supplierId, orderDate, reason}`: only a ranked bidder; anyone but rank 1 needs a written reason. It selects that quotation through the existing quotation selection, which raises a **draft purchase order** (normal order approval applies) and marks the other quotations not selected. Retry-safe.
- **Cancel** with a reason (not after award). Create, update, issue, scores, award and cancel are audited. Nothing is posted.
- **Database guards** `rajex_guard_rfq` (awarded / cancelled RFQs frozen, issued RFQs keep terms and weights, none deleted) and `rajex_guard_rfq_supplier` (suppliers change only on a draft, scores only while issued).
- **UI**: Purchasing → **Requests for quotation** (create with supplier checklist, list) and the RFQ page (items, invited suppliers with print, evaluation grid with scores, award with reason, cancel).
- **Migration** `20261220103658_P2Rfq`: two tables, indexes, checks and triggers. Rollback: `Down` drops triggers, functions and tables (RFQ records only; quotations and orders untouched). Verified up → down → up on a scratch database; no pending model changes.
- **Tests**: `RfqTests` (approved requisition only, permissions, two suppliers to issue, one live RFQ per requisition, edit only as draft, score range, weighted ranking among qualified bidders with exact scores, disqualified and partial bidders, award reason for rank 2, retry, no second award, draft PO for the winner, cannot cancel awarded, database guards, audit); E2E `rfq.spec.ts`.

### P2.16 Material reservation for production and maintenance (Implemented)
- Works only when the company has **hard stock reservations** switched on (Settings), the same switch that makes sales-order reservations binding; otherwise the endpoints answer `reservation.disabled`. Reservations are held at **branch** level, as for sales orders.
- `POST manufacturing/orders/{id}/reserve` (`inventory.adjust`): a **released** order reserves its planned components from free branch stock (on hand − sales reservations − other open material reservations). What cannot be covered is returned as a shortfall; reserving again tops up once stock arrives. Retry-safe.
- `PUT maintenance/work-orders/{id}/reservations {lines:[{itemId, quantity}]}` (`maintenance.manage` + `inventory.view`): an open or in-progress work order sets the total spares it needs (issued so far included); lines left out release their unissued part.
- `POST material-reservations/{sourceId}/release {reason}` releases what is still held, with a reason; `GET material-reservations?sourceId&itemId&openOnly` lists them (`inventory.view`, branch-scoped).
- **Enforcement** (inside the issuing transaction, with the branch stock locked): production material issue and backflush, and stock issues linked to a work order, may not take stock reserved for sales orders or other orders (`production.reserved`, `stock_adjustment.reserved`); they use up the order's own reservation first. Sales dispatch now also counts open material reservations (`delivery.reserved`). Plain stock issues not linked to an order are unchanged, as before.
- Completing or cancelling the production order or work order closes its reservations. A cancelled spare issue does not re-reserve stock.
- **Database guard** `rajex_guard_material_reservation`: rows are never deleted, closed rows are frozen, source / item / branch never change and the issued quantity never goes down.
- **UI**: a **Reserved stock** panel on the production order page (reserve / re-check / release) and on the maintenance work order page (choose spares and quantities / release), shown only when hard reservations are on. The "planned" note for spare reservation under Maintenance was removed.
- **Migration** `20261220110939_P2MaterialReservation`: one table, indexes, check and trigger. Rollback: `Down` drops the trigger, function and table (reservations only; stock and orders untouched). Verified up → down → up on a scratch database; no pending model changes.
- **Tests**: `MaterialReservationTests` (permissions, idempotent reserve, sales order gets only the remainder, shortfall, issue blocked for an unreserved order, own issue consumes the reservation, completion / cancellation close it, work-order reservation consumed by a linked spare issue, release with reason, setting off, released order only, database guards); regression `P9InventoryTests`, `BackflushMrpTests`, `ProductionHoldTests`, `EnterpriseP4Tests`, `MaintenanceSparesTests`, `PickPackTests`, `QualityStockTests`, `InventoryTests`; E2E `material-reservation.spec.ts`.

### P2.17 Batch genealogy, production yield / WIP and rejection-rate reports (Implemented)
- Read-only reports; nothing is posted or changed. No migration. CSV, Excel and PDF export (`?format=`).
- **Batch genealogy** `GET reports/batch-genealogy?itemId&batchNo&direction=Backward|Forward` (`reports.view` + `inventory.view`, branch-scoped through the stock ledger). Built from stock movements, not from document text: backward follows production receipts of the batch to the components (with their batches) that the same order issued, level by level; forward follows production issues of the batch to the finished batches the orders produced. Each batch lists its movements (opening, goods receipt with supplier, production, delivery with customer, adjustments); reversed (cancelled) movements are left out. Components without batch numbers are shown as an untraced end of the chain. Only batch-tracked items can be traced (`genealogy.untracked`). Limits: 12 levels and 300 batches (flagged as truncated).
- **Production yield & WIP** `GET reports/production-yield?from&to&branchId&groupBy=Item|Order` (`reports.view` + `inventory.view`): orders completed in the period with planned, good and scrap quantities, yield (good ÷ good + scrap), plan attained (good ÷ planned), material and total cost and cost per good unit. Work in progress lists orders with materials issued but not completed (valued at material issued, days open, on hold) and, on an all-branch view, compares the total with the WIP ledger balance.
- **Rejection rate** `GET reports/rejection-rate?from&to&branchId&groupBy=Supplier|Item|Origin` (`reports.view` + `quality.view`): inspection lots with a usage decision in the period — lots, fully rejected and partly accepted lots, inspected / accepted / rejected quantities, rejection % — and NCRs by reported date. The supplier comes from the goods receipt inspected; worst rate first.
- **UI**: Production Planning → **Production yield & WIP** and **Batch genealogy** (item, batch and direction; links to the documents; "trace this batch" to follow a chain further); Quality → **Rejection rate**.
- **Tests**: `ManufacturingReportTests` (backward and forward genealogy across two orders with an untracked component, reversed issue left out, untracked item refused, permissions, export; yield by item and by order with exact percentages and cost per unit, WIP matching the ledger, no ledger comparison on a branch filter; rejection by supplier, item and origin with open and out-of-period lots excluded and NCR counts); E2E `mfg-reports.spec.ts`.

### P2.18 Maintenance cost to the ledger (Implemented)
- Spares issued to a work order already post through their stock issues (G5). What was not in the ledger: the **outside parts / services cost** noted on the work order and **internal labour**. These are now booked through a journal — never posted directly.
- `GET maintenance/costs?from&to&branchId&openOnly` (`journal.view`): completed work orders with outside cost, labour hours, spares cost (already posted) and the linked journal's number, status and amount; "open" means there is cost to book and no live journal.
- `POST maintenance/work-orders/{id}/cost-journal` (`journal.create`; Idempotency-Key supported) with journal date (not before completion), maintenance **expense** account, optional cost centre, whether to include the outside cost (leave off when it was billed on a supplier invoice, so it is not booked twice), its credit (accrual) account, a labour rate per hour and its credit (absorption) account. It raises a **draft manual journal** (Dr expense / Cr accrual for the outside cost; Dr expense / Cr absorption for hours × rate) referenced to the work order, which is then submitted, approved by a second person where journal approval is on, and posted through the normal journal workflow.
- Credit accounts may not be payables, receivables, bank, cash, inventory or expense ledgers (`maintenance_cost.credit_account`); one live cost journal per work order (`maintenance_cost.exists`), and a new one only after it is cancelled or reversed. Audited (`maintenance_cost.journal_raised`).
- **Database**: `maintenance_work_orders.cost_journal_id` (FK to journals). The existing guard `rajex_guard_maintenance_work_order` now lets a completed work order change only that link and its update stamp; everything else stays final and work orders are still never deleted.
- **UI**: FI/CO → **Maintenance cost to ledger** (list with "Book cost"), and on the work order page a "Ledger booking" line with the journal link or a **Book cost** button; the booking dialog shows the journal total before raising it.
- **Migration** `20261220113505_P2MaintenanceCostJournal`: column, index, foreign key and the updated guard function. Rollback: `Down` restores the previous guard function and drops the column (the journals themselves are untouched). Verified up → down → up on a scratch database; no pending model changes.
- **Tests**: `MaintenanceCostTests` (completed orders only, permissions, date / expense / credit-account rules, nothing to book, open list, exact amounts 1200 + 3.5 h × 250, idempotent retry, one live journal, no ledger effect until a second person approves, trial balance after posting, re-booking after reversal, database guard); regression `MaintenanceSparesTests`, `EnterpriseP4Tests`; E2E `maintenance-cost.spec.ts`.

### Numbered module menu and module overviews (built 2026-12-20, from the user's screen designs)

The menu follows the user's 17-module design: **01 Executive Dashboard** to **17 Administration**, each with numbered sections
(for example 2.1 General Ledger to 2.11 Period Close). Every page that existed before is still in the menu, under the section it
belongs to; a page shown in a second place (for example the module overviews under 01, or production orders as 4.4 Material issue)
is an *alias* with its own label and never decides the breadcrumb. Sections that are not built are shown as **Planned**, never as links;
as of 2026-12-21 every numbered section is built. 5.2, 8.9 and 9.2, then 1.12, 3.8 and 7.3 were built afterwards (below); 6.6/6.7 came with the modules 10–18 work. A **Report centre** (16.1) lists every report by module.

New read-only overview dashboards, each for a chosen month with the month before and a six-month trend per KPI:

| Overview | API | Permission | Figures and their source |
|---|---|---|---|
| 02 Finance | `GET overview/finance?month=yyyy-MM` | reports.view | Assets, liabilities, equity (balance sheet at month end), current ratio and net profit (financial ratios), trial balance by account type, AP and AR aging, supplier payments due in 15 days, cash and bank, month and year-to-date P&L, expenses vs approved budget, period-close checklist worked out from the books (journals not posted, unmatched bank lines, depreciation run, trial balance, period status) |
| 03 Procurement | `GET overview/procurement` | purchase.view | Requisition, RFQ, PO, GRN and posted-bill values by month (before tax); recent PRs, RFQs (invited vs quotes), open POs (open / partly received / overdue), GRNs, contracts by expiry, supplier scorecard, month's spend by item category |
| 04 Inventory | `GET overview/inventory` | inventory.view | Stock value and quantity at each month end from the movement ledger, by warehouse; active items, low stock, quality-hold and blocked stock at average cost; recent movements, batches, open cycle counts. No bin heat map: stock is kept per warehouse, not per bin |
| 05 Sales | `GET overview/sales` | sales.view | Enquiry (CRM leads, only when CRM is on), quotation, order, dispatch and invoice values by month; recent quotations, open orders, dispatch board, settlement of the month's invoices, return credit notes, revenue and margin (needs reports.view and inventory.view), top customers |
| 06 Production | `GET manufacturing/overview` | inventory.view, production module on | Planned and completed quantity, released orders, component shortages against unrestricted stock, plan attainment, schedule adherence, orders by status, average lead time |

Nothing on these pages is estimated or simulated: a figure that cannot be worked out (a ratio over zero, CRM switched off) is shown
as "—", and empty books show zeros and empty states. Tests: `OverviewTests` (figures agree with the balance sheet, P&L, aging and
sales register; permissions; module switch; invalid month) and `e2e/module-overviews.spec.ts`.

### My Tasks (1.9) and My Approvals (1.10) (built 2026-12-20)

- **My Approvals** (`/approvals` page) is the web view of the approval inbox the mobile app already uses (`GET approvals`,
  `POST approvals/{kind}/{id}/approve|reject`). It lists only documents the user may decide, in their branches, oldest first; each is
  reviewed with its lines and approved (optional note) or rejected (reason required). Decisions go through each document's own
  service, so the approval limits and maker-checker rules are unchanged. Documents that are decided on their own page (budgets,
  depreciation runs, debit notes, contra vouchers, refunds, year-end closings) are listed with a count and a link.
- **My Tasks** (`/my-tasks`, API `my-tasks`): to-dos for company members — title, notes, assignee (self or another active member),
  due date, priority and an optional link to a page of the application (a relative path; external addresses are refused). A task is
  seen only by the person who raised it and the assignee; only the raiser edits or cancels it (cancel needs a reason); the assignee
  or raiser marks it done (repeats are harmless) or reopens it. Every change is audited. Service tickets assigned to the user are
  listed too, when they hold sales.view and CRM is switched on. No e-mail or bell notification is sent for tasks yet.
- **Migration** `MyTasks`: one new table `user_tasks` with indexes. Rollback: `Down` drops that table only (tasks only; nothing else
  is touched).
- **Tests**: `MyTaskTests` (privacy, raiser/assignee rules, lifecycle, link and assignee validation, tickets with CRM on/off);
  E2E `my-approvals.spec.ts` (second user approves one journal and rejects another with a reason) and `my-tasks.spec.ts`.

### Registers: customer returns (5.8), spare parts (9.6), maintenance reports (9.9) (built 2026-12-20)

Read-only, worked out from posted records; nothing here changes stock or the ledger.
- **Customer returns register** (`/sales-returns` page, `GET sales-returns?from&to&customerId`, sales.view): lines of credit notes with
  reason Sales return in the period — posted ones (goods back in the named warehouse) and drafts or notes awaiting approval (shown as
  pending); cancelled notes and other credit-note reasons are left out. Totals, by item and by customer.
- **Spare parts register** (`/spare-parts`, `GET maintenance/registers/spares`, maintenance.view, PM module): items issued to (less
  returned from) maintenance work orders by posted stock adjustments, the work orders and equipment they went to, quantity still
  reserved for open work orders, and free stock in the caller's branches against the reorder level (stock shown only with inventory.view).
- **Maintenance reports** (`/maintenance-history`, `GET maintenance/registers/history?from&to&equipmentId&type`): completed work orders
  with downtime, labour, outside parts and net spares cost, and the same by month. Ranges up to a year. MTTR/MTBF by equipment stays on
  the maintenance overview.
- No schema change. Tests: `RegisterTests` (exact figures against posted notes and spare issues, permissions, module switch, range
  checks) and `e2e/registers.spec.ts`.

### Sales enquiries (5.2), complaints (8.9) and maintenance requests (9.2) (built 2026-12-21)
- **Sales enquiry** `sales-enquiries` (view `sales.view`, change `sales.create`, branch scope): a request for prices from a customer or a
  prospect recorded by name, with lines (item or description, quantity, unit, optional target rate), source, contact and required-by
  date. Numbered `ENQ`. Open → **Quoted** (`POST {id}/quotation` with an ordinary quotation body: the draft quotation is created through
  the quotation service under a key fixed to the enquiry, so a retry or double click returns the same quotation; the enquiry is then
  linked and takes the quotation's customer) or **Lost** / **Cancelled** with a reason. The page's *Prepare quotation* opens the normal
  quotation form filled from the enquiry (lines, target rate, or the item's selling rate, HSN, GST and income account).
- **Complaint** `quality/complaints` (view `quality.view`, change `quality.manage`; part of the optional Quality module): from a customer,
  or ours against a supplier; item, reference, quantity affected, severity. Numbered `CMP`. Open → Investigating (root cause) →
  Resolved (resolution and date; needs a root cause) or Cancelled (reason). *Raise NCR* opens a non-conformance for the material in the
  same transaction and links it (once). `GET quality/complaints/parties` gives active customer and supplier codes and names for the form,
  since quality staff may not have the customer list. The list shows days open and average days to resolve.
- **Maintenance request** `maintenance/requests` (part of the optional Plant maintenance module): any member of the company may report a
  problem with active equipment in their branches (`GET maintenance/requests/equipment`) and sees only their own requests;
  `maintenance.view` sees all in their branches. `maintenance.manage` approves a request into one work order — breakdown when the
  machine stopped (time recorded), otherwise corrective — through the work-order service under a key fixed to the request, or rejects it
  with a reason. The requester may withdraw a waiting request. Numbered `MRQ`.
- Every change is audited; creates take an `Idempotency-Key`. Migration `SalesEnquiryComplaintsMaintenanceRequests` adds four tables
  (`sales_enquiries`, `sales_enquiry_lines`, `quality_complaints`, `maintenance_requests`); Down drops them. Additive only.
- Verified locally on 2026-12-21: `Phase2DocumentTests` 3/3; permission, security, access-control and module-switch tests 22/22;
  migration up → down → up on a scratch database with no pending model changes; Playwright `phase2-documents` (enquiry lost, enquiry →
  quotation, complaint form, request → approved work order), `enterprise-shell`, `module-overviews`, `registers`, `my-tasks` passed.
- **Not built**: e-mail or SMS acknowledgement to the complainant or requester; customer portal entry of complaints.

### Service entry sheets (3.8), operation clock (7.3) and KPI dashboards (1.12) (built 2026-12-21)
- **3.8 Service entry sheets** (`/companies/{id}/service-entry-sheets`): the work a supplier has done on the *service* lines of an
  approved purchase order (lines with no item, or a service item; stock lines are refused with `service_entry.stock_line`).
  Draft → Submitted → Approved, or Cancelled with a reason. `purchase.receive` enters and submits; `purchase.approve` approves or returns
  the sheet to draft with a reason. The person who entered or submitted the sheet cannot approve it (maker-checker, 403).
  Quantity done may not pass ordered − received − quantity on other submitted sheets (checked under a lock on the order).
  Approval posts **one goods receipt** through the existing receipt service, so the ledger entry is the same as for any receipt (Dr the
  line's expense account, Cr GRNI) and the supplier invoice matches it as usual. The receipt is created under a key fixed to the sheet's
  submission, so a retried or double-clicked approval never posts twice. Numbered `SES`; creates take an `Idempotency-Key`.
  To let an approver post that receipt without `purchase.receive`, `GoodsReceiptService` now has internal create/post methods without
  the permission check; the public API still checks `purchase.receive` exactly as before.
- **7.3 Operation clock** (`/companies/{id}/manufacturing/clocks`, production module): an operator starts setup, run or downtime
  (downtime needs a reason) on an operation of a released or in-progress order that is not on hold, and stops it. **Start and stop
  times are the server's clock when the button is pressed; nothing is typed in and no machine is connected** (the page says so).
  Stopping records one shop-floor confirmation with the elapsed minutes and the quantities entered, through the existing confirmation
  service and its rules (key `clock:{id}`; the clock row is locked, so a double click returns the same confirmation). A clock can be
  cancelled with a reason (nothing is confirmed). One running clock per operation, work centre and activity (partial unique index).
  `shopfloor.manage` runs clocks; `inventory.view` sees the board.
- **1.12 KPI dashboards** (`/companies/{id}/kpi-board`): each person picks up to 24 KPIs, in their own order, from the module overviews
  they may open (finance `reports.view`, procurement `purchase.view`, inventory `inventory.view`, sales `sales.view`, production
  `inventory.view` with the production module on). Figures are not stored: they are computed by the overview services themselves for the
  chosen month, so a tile always equals the same KPI on its overview. A KPI the person can no longer open is left out, never shown.
  Without a saved choice the board shows two KPIs from each overview they may open.
- Migration `ServiceEntryOperationClockKpiBoards` adds four tables (`service_entry_sheets`, `service_entry_lines`,
  `operation_clocks`, `kpi_boards`); Down drops them. Additive only; no existing table changes.
- Tests: `Phase2ETests` (service entry maker-checker, stock line refused, pending quantity blocks a second sheet, approval posts one
  receipt and the ledger, replayed approval; clock start rules, one confirmation per stop, cancel rules, held order, module switch;
  KPI catalogue by permission, saving rules, production switched off). E2E `phase2e.spec.ts`.
- Verified locally on 2026-12-21: `Phase2ETests` 3/3; full backend suite 469/469; migration up → down → up on a scratch database with no
  pending model changes; full Playwright 77 passed, 1 skipped (SMTP), including `phase2e` and the updated `module-overviews`.
- **Not built**: service entry from a supplier portal; partial approval of a sheet; reading clock times from machines.

### Modules 10–18 image review and Ph3-A dashboards (built 2026-12-21)
The user's image of modules 10–18 was compared, submenu by submenu, with the code (not with menu labels). Most entries already exist;
the ones with no working feature behind them are being built in batches:
- **Ph3-A (this batch)**: HRMS dashboard, CRM dashboard, project dashboard with a timeline.
- **Ph3-B (built, below)**: CRM contacts & accounts and an activities / follow-up list; project resource allocation; PLM engineering change requests
  and product design records; EHS risk assessment (HIRA) and safety training; dispatch planning; freight and transport cost report.
- **Ph3-C (built, below)**: administration items: notification templates, localization settings, master data governance, API & integrations.
  Scheduled reports need outgoing e-mail (SMTP), which is not configured; that will be reported, not faked. (Built later.)

Ph3-A:
- **HRMS dashboard** (`GET /overview/hr?month`, `hr.view`): headcount at month end, joiners, exits and attrition (exits ÷ average
  headcount) with a six-month trend; today's present / on leave / absent / **not marked** (an unmarked employee is never assumed present);
  employees by department and by employment type; joiners and exits of the month; open requisitions and candidates by stage. Payroll gross
  (approved runs) appears only with `payroll.view`. Branch-scoped users see their branches' employees.
- **CRM dashboard** (`GET /crm/overview?month`, `sales.view`, CRM module): new leads, leads won, won value and win rate by month. Leads
  have no closing date, so won and lost are counted by the month the lead was created; the page says so. Pipeline by stage now, open and
  probability-weighted pipeline, lead sources, follow-ups due (latest activity's next follow-up on open leads: overdue and next 7 days) and
  recent activities.
- **Project dashboard** (`GET /projects/overview`, `reports.view`, projects module): projects by status, at risk (past target end, an
  overdue task, or an escalated risk/issue; on-hold projects are not counted), overdue tasks, open risks and issues, milestones due in 30
  days, and a **timeline (Gantt)** of planned, active and on-hold projects with task progress (weighted by planned hours; blank when a
  project has no tasks), milestones and today's line.
- The HR and CRM KPIs can also be picked on 1.12 KPI dashboards (sources `hr.` and `crm.`, same permissions).
- No database change. Tests: `Phase3OverviewTests` (3); `Phase2ETests` updated for the two new KPI sources. E2E `phase3-overviews.spec.ts`.
- Verified locally on 2026-12-21: full backend suite 472/472; full Playwright 78 passed, 1 skipped (SMTP).

Ph3-B (built 2026-12-21):
- **13 CRM accounts & contacts** (`crm/accounts`, `crm/contacts`, `crm/activities`; read `sales.view` or `customers.view`, write
  `customers.manage` or `sales.create`; CRM module switch). A customer is the CRM account. Contacts (one primary per customer, kept
  inactive rather than deleted; a contact cannot move to another customer). Activities — call, meeting, visit, e-mail, demo, other — are
  logged after they happen (not in the future), may name a contact of the same customer and may set a follow-up date. A follow-up is closed
  with its outcome (repeat calls return it unchanged). The accounts list shows contacts, primary contact, last activity and open / overdue
  follow-ups. Activities are never deleted.
- **14 Project resource allocation** (`projects/{id}/allocations`, `projects/resource-load`; read `reports.view`, allocate / cancel
  `company.manage`; projects module). An allocation gives an employee a share (1–100%) of their time on a project between two dates. On no
  day may one person's active allocations exceed 100% (checked under a row lock on the employee, so two concurrent saves cannot both pass).
  Not for closed projects, before the joining date or past an exit date. Cancelled with a reason, never deleted. The load view shows each
  person's peak daily share in a window.
- **15 Engineering change requests (ECR)** (`engineering-changes/requests`; read `inventory.view`, raise `plm.manage`, decide
  `plm.approve`; PLM module). Draft → Submitted (numbered `ECR…`) → Accepted / Rejected by an approver **who did not submit it**; Draft or
  Submitted → Cancelled with a reason. An accepted request is linked to the ECO that carries it out (the ECO must change a BOM of the same
  product and not be rejected or cancelled).
- **15 Product designs** (`engineering-changes/designs`): numbered revisions per product with a specification and links to **company-wide**
  controlled documents only (restricted documents stay in the library and are never described here). One open revision at a time. In design
  → Under review → Released by a second person (or returned with a reason). Releasing makes the earlier released revision Obsolete. A
  released design is never edited; the next revision is started instead.
- **16 Risk assessment (HIRA)** (`ehs/risk-assessments`; `ehs.view` / `ehs.manage` / `ehs.approve`; EHS module). Hazard lines with
  likelihood × severity (1–5 each): 1–4 low, 5–9 medium, 10–14 high, 15–25 very high. A line rated 15 or more cannot be submitted without
  additional controls and a **lower** residual rating. Numbered `HIRA…` on submit; approved by someone other than the submitter, or returned
  with a reason. An approved assessment is changed by **revising** it (lines copied into a new draft); approving the revision makes the old one
  Superseded. Review-due date with an overdue flag.
- **16 Safety training** (`ehs/training`, `ehs.view`): courses on the Training page now have a **Safety course** flag (new column
  `training_courses.is_safety`, default false). Every active employee (in the user's branches) is checked against every active safety course:
  valid, expiring within 30 days, expired, or not trained (latest passed, un-voided record). Names and codes only.
- **17 Dispatch planning** (`transport/dispatch-board`, `sales.view`; transport module): dispatched deliveries not yet on a shipment (with
  days waiting), planned and in-transit shipments (late = past expected delivery), and planned / on-the-road trips. Shipments and trips are
  still created on their own pages, with their own permission checks.
- **17 Freight & transport cost** (`transport/freight-cost?from&to`, `sales.view`): freight recorded on shipments plus fuel and toll / other
  costs recorded on trip sheets (cancelled ones excluded), by month, carrier and vehicle, with cost per km from trips that have both odometer
  readings. These are recorded amounts, **not** posted accounting entries; the page says so.
- **Migration** `20261221143511_Phase3CrmProjectsPlmEhs`: seven new tables (`customer_contacts`, `customer_activities`,
  `project_allocations`, `engineering_change_requests`, `product_designs`, `risk_assessments`, `risk_assessment_lines`) and one additive
  column (`training_courses.is_safety`). Nothing existing is altered or dropped. Rollback: `Down` drops the seven tables and the column (data
  in them would be lost, so the pre-deploy backup is the recovery path). Verified up → down → up on a scratch database; no pending model changes.
- **Tests**: `Phase3BTests` (5): one primary contact, contact cannot change customer, activity contact / future rules, follow-up close and
  repeat, account counts, CRM switch; allocation 100% rule, exact 100% allowed, closed project, dates, permission, load peak, cancel frees
  capacity; ECR self-approval refused, link rules, design open-revision rule, self-release refused, return, release obsoletes previous, PLM
  switch; HIRA scale, controls required, residual must be lower, approval permission, revise and supersede, safety-training counts and gaps;
  freight totals and cost per km with a cancelled trip excluded, dispatch board, permission. E2E `phase3b.spec.ts`.
- Verified locally on 2026-12-21: full backend suite 477/477; full Playwright 77 passed, 1 skipped (SMTP), 1 failed in the existing
  timesheet test (`enterprise-p5.spec.ts`), which passed on two separate re-runs of that file — a timing flake in a page this batch did not change.

Ph3-C (built 2026-12-21) — Administration 17.8–17.11:
- **17.8 Notification templates** (`admin/notification-templates`; read `company.view`, change `company.manage`): company wording for the
  four notification kinds (approval request, exception, decision, low stock). Each kind accepts only its own placeholders, e.g.
  `{document}`, `{amount}`, `{by}`; any other placeholder or `<` markup is refused. The wording is used for the in-app notification and its
  e-mail (when e-mail is configured); title trimmed to 300 and body to 1000 characters. A template can be switched off, or reset to the
  built-in wording (the old wording is kept in the audit log). No template = built-in wording, exactly as before.
- **17.9 Localization** (`admin/localization`; read `company.view`, change `company.manage`): time zone (fixed list of 13, so it never
  depends on the server's time-zone database), date format (21 Dec 2026, 21/12/2026, 12/21/2026, 2026-12-21) and number grouping (Indian
  or international). The date format and the grouping are **display only**: the web app's shared date / time / amount formatters follow them. The
  time zone was display only at first; since 2026-12-30 it also decides **which day is today** in the company (see "Corrections from the walk through
  all steps" below). What is already in the books is never changed by any of them, and a plain calendar date is never shifted by the time zone. A few
  pages that format numbers themselves still use Indian grouping. The company can also choose a default screen language (see "Screen languages" below).
- **17.10 Master data quality** (`admin/data-quality`; `company.manage` or `reports.view`): a read-only check of active customers,
  suppliers and items: missing state code, GSTIN length, GSTIN state ≠ state code, PAN inside the GSTIN ≠ PAN, no e-mail or phone,
  duplicate GSTIN / PAN / name (one PAN with a GSTIN per state is not a duplicate), item HSN missing or not 4/6/8 digits, duplicate item
  names. It changes nothing; each row says what to fix (first 1000 rows listed).
- **17.11 API & integrations** (`admin/api-keys`, `admin/integrations`; `company.manage`):
  - Read-only API keys `vk_<8 hex>_<64 hex>` from 32 random bytes. **Shown once**; only a SHA-256 hash is stored (`api_keys.key_hash`,
    32 bytes enforced by a check constraint), and the key never goes into the audit log. Expiry is required, at most one year. Revoke at
    any time; last used and call count are shown.
  - Scopes `items.read`, `customers.read`, `suppliers.read`, `stock.read`; the creator must hold the matching view permission for each, and
    must not be limited to some branches (a key sees the whole company).
  - Integration API `GET /api/v1/integration/{items|customers|suppliers|stock}?page&pageSize` (≤500) with the `X-Api-Key` header, no user
    login. Missing, wrong, expired, revoked or out-of-scope keys all get the same 401. Rate-limited per client address (policy
    `integration`, `RateLimits:IntegrationPerMinute`, default 60). Narrow shapes: no prices, stock values, balances, contacts or bank details.
  - Status: whether an e-mail (SMTP) provider is configured. **Not built**: write access through keys. (Scheduled e-mail reports and
    outgoing webhooks were not built then; both came on 2026-12-27 with commit `7be560d`.)
- **Migration** `Phase3CAdmin`: three new tables (`notification_templates`, `company_localizations`, `api_keys`). Nothing existing is
  altered. Rollback: `Down` drops the three tables (custom wording, display settings and keys would be lost; every key would stop working).
  Verified up → down → up on a scratch database; no pending model changes.
- **Tests**: `Phase3CTests` (4): placeholders and markup refused, permission, custom wording used in a real approval notification, reset,
  inactive template ignored; localization defaults, permission, unknown time zone refused; data-quality rules and permission; API key scope
  vs creator permission, expiry limits, unknown scope, shown once, wrong / missing / out-of-scope / revoked key refused, another company's
  data not returned, no prices / values / bank fields, use count. E2E `phase3c.spec.ts`.
- Verified locally on 2026-12-21: full backend suite 481/481; full Playwright 80 passed, 1 skipped (SMTP), 0 failed.

### Screen languages, phase L1 (built 2026-12-21)
- **Languages (14)**: English, हिन्दी (hi), தமிழ் (ta), తెలుగు (te), ಕನ್ನಡ (kn), മലയാളം (ml), मराठी (mr), ગુજરાતી (gu), বাংলা (bn),
  العربية (ar, right-to-left), Español (es), Français (fr), Deutsch (de), 简体中文 (zh). Chosen for the Indian states the product sells into
  plus the most used business languages abroad; more can be added by adding a catalogue.
- **What is translated now**: the whole menu (all module, section and item names, summaries and planned-item notes), the top bar, sidebar,
  breadcrumbs, sign-in and two-step pages, the module launcher, command palette, notification bell, status badges, and the shared screen
  parts (page titles and subtitles, field labels, buttons, tabs, empty and loading states, pagination, dialogs). 505 texts per language.
- **What is not translated yet**: the rest of each page's own text (table headings, help sentences, messages built inside a page). It shows
  in **English** until it is translated module by module (since done for all pages of the app, see phases L2 to L4 below). Messages from the server
  (validation and error text) stay in English (since done, see phase L5 below). The mobile app is not covered. Amounts, dates, tax and the books are not affected by the
  language — only words on screen change.
- **Quality**: the translations are **machine-assisted** (not checked by native speakers). The Localization page says so and asks for a
  native-speaker review before relying on them. Acronyms (GST, TDS, BOM, MRP, PO, GRN, CAPA …) are kept in Latin letters on purpose.
- **How it works**: the English text is the key; `frontend/src/locales/<code>.json` maps it to the translation and is loaded only when that
  language is chosen; a missing text falls back to English. `frontend/scripts/i18n-extract.mjs` lists every text the screens ask for in
  `src/locales/_keys.json`. Choice order: the user's own pick (language picker in the top bar and on the sign-in page, kept in the browser)
  → the company default (17.9 Localization, "Default language") → English. The page sets `lang` / `dir`, loads a Noto font for the script,
  and the layout mirrors for Arabic (sidebar on the right, menu drawer from the right on phones).
- **Backend**: `company_localizations.language` (`varchar(10)`, default `en`); the API accepts only the 14 codes (`localization.language`
  otherwise). Omitting it on save keeps the current value.
- **Migration** `20261221171411_CompanyLanguage`: adds the one column with default `en`, so existing companies stay English. Rollback: `Down`
  drops the column (companies go back to English; nothing else is affected). Verified up → down → up on a scratch database; no pending model
  changes.
- **Tests**: `Phase3CTests` (language default, allowed list, unknown code refused, saved, kept when omitted); E2E `i18n.spec.ts` (every
  catalogue has every text with the same `{placeholders}`; Tamil on the sign-in page and in the shell; Arabic turns the page right-to-left
  with nothing spilling off the screen; back to the company default).
- Verified locally on 2026-12-21: full backend suite 481/481; full Playwright 82 passed, 1 skipped (SMTP), 0 failed; `tsc` clean; lint at
  its existing 8 warnings (none new).

### Screen languages, phase L2: Finance pages (built 2026-12-23)
- **What is translated now**: the Finance pages' own text in the 13 languages — table headings, help sentences, form fields, drop-downs,
  dialogs, status and type names, chart legends, and the fixed texts the API sends with its figures (dashboard labels, ratio formulas,
  GSTR-3B lines). 2,006 texts per language in total. Covers general ledger, receivables, payables, bank, assets, tax, controlling, budgets,
  period close and their reports.
- **What stays in English on these pages**: notices and validation messages built in the page (for example "Imported 3 lines …"), error
  messages from the server, server texts that contain counts, month names and dates, account sub-type codes on the chart of accounts
  (GoodsInTransit, TdsPayable …), exported files (CSV, Excel, PDF), and the company's own data (account, branch and party names). The other modules' page text is still English.
- **Quality**: machine-assisted, as in L1. Finance, GST and TDS wording should be checked by a native speaker who knows accounting before
  anyone relies on it. The translated texts are screen labels, not statutory wording.
- **How it works**: `frontend/scripts/i18n-wrap.mjs` wraps the visible text of a page in `tl("…")`; `scripts/i18n-scope.json` lists the
  files covered, the label maps (`_labels`) and the fixed API texts (`_server`, with the C# file each comes from — if that wording changes,
  the page shows English until the list and catalogues are updated); `npm run i18n:extract` rebuilds `_keys.json`.
- **Drop-downs keep their English value**: an `<option>` without `value` submits its text, so a translated one would have sent, for example,
  Tamil text to the API. The script now adds the value, and an E2E check refuses a translated option without one.
- **Also fixed**: in right-to-left pages amounts keep the minus sign on the left (`-900.00`, not `900.00-`); the financial-year label no
  longer covers the company picker when the words are longer; date ranges are one sentence, so the word order is right in every language.
- **Tests**: E2E `i18n.spec.ts` (every catalogue complete with matching `{placeholders}`; option values; Tamil journals page; top bar). All 54
  Finance pages without a document number were opened in Tamil and listed for leftover English: only company data, account sub-type codes and one month label remained.
- Verified locally on 2026-12-23: full backend suite 481/481; full Playwright 83 passed, 1 skipped (SMTP), 0 failed; `tsc` clean; lint at its
  existing 8 warnings (none new). No API, database or permission change.

### Screen languages, phase L2: Purchase, Inventory and Sales pages (built 2026-12-23)
- **What is translated now**: the Purchase, Inventory and Sales pages' own text in the 13 languages, as done for Finance: headings, help
  sentences, form fields, drop-downs, dialogs, chart legends, status and type names. Also the texts phase L2 Finance had left out: the
  validation and "done" messages built in the page, account sub-types, the source of a journal, and the e-invoice readiness messages of the
  API. 3,718 texts per language in total. Sentences with a number, date or link inside are one text with `{placeholders}`, so each language
  has its own word order.
- **What stays in English**: error messages from the server, server texts that contain counts, exported files (CSV, Excel, PDF), and the
  company's own data (account, item, party and branch names, narrations). The other modules' page text (production, quality, HR, CRM,
  projects …) is still English.
- **Papers for a customer or supplier print in English** (`usePrintInEnglish` in `src/lib/i18n.tsx`): tax invoice, credit / debit note,
  quotation, sales order, delivery challan and packing list, receipt voucher, payment reminder, statement of account, purchase order, RFQ and
  payment voucher. The screen stays in the reader's language and only the print-out changes, because the reader's screen language says nothing about the other party's
  and the catalogues are not reviewed for formal documents. The menu path is no longer printed. Before this, such a page printed in the reader's screen language. Reports and
  vouchers for the company's own use print as shown.
- **Quality**: machine-assisted, as in L1; Finance, GST, TDS and trade wording needs a native speaker's check before anyone relies on it.
- **Tests**: E2E `i18n.spec.ts` also opens a Purchase, an Inventory and a Sales page in Tamil, checks that a translated status filter keeps its
  English value, and that a statement of account turns to English for printing and back.
- Verified locally on 2026-12-23: full backend suite 481/481; full Playwright 84 passed, 1 skipped (SMTP), 0 failed; `tsc` clean; lint at its
  existing 8 warnings. The pages of the four areas were opened in Tamil for 16 test companies (848 page views, no page error) and the
  English left on them was read through: company data, posted narrations, month names and server texts with values. Real PDF print-outs of
  an invoice, quotation, challan, statement, reminder and purchase order made from a Tamil screen contained no Tamil; a journal voucher did,
  as intended. No API, database or permission change.
- **Two quick clicks showed the wrong page (fixed)**: found while looking into a browser test that failed now and then. When a second link was
  clicked before the first page had arrived, the address changed to the second page but the first page stayed on screen (45 of 71 tries; the
  next click recovered). Cause: the Next.js 15.5 router applies the late answer of a prefetched link to whatever page is current; the 15.5.31
  release has the same code. All pages now use `src/components/Link.tsx` (next/link without prefetching; ESLint refuses the plain one), after
  which 72 of 72 tries were right. It also saves one request per visible menu item on every page. E2E `quick-clicks.spec.ts` fails with the
  old link and passes with the new one.
- **Deploy script**: `.github/workflows/deploy-vps.yml` decided "was the web changed?" with `git diff … | grep -q`, which fails under
  `pipefail` when the list of changed files is long, so the web rebuild was skipped although the deploy was reported as successful. It now
  uses the exit code of `git diff --quiet`.

### Screen languages, phase L3: Production, Quality, HR and CRM pages (built 2026-12-23)
- **What is translated now**: the pages' own text of Production (BOM, work centres, shop floor, orders, MRP, capacity, job work, yield and
  rejection reports), Quality (plans, lots, NCR, gauges, complaints), HR (employees, attendance, leave, shifts, payroll, advances, claims,
  provisions, final settlement, statutory returns, recruitment, performance, training) and CRM (leads, pipeline, accounts, campaigns, service
  contracts and tickets) in the 13 languages, as in phase L2. 5,473 texts per language in total.
- **Fixed texts the API sends** are listed under `_server` in `frontend/scripts/i18n-scope.json` and translated on the page: dashboard labels
  and hints, MRP actions, rejection-report group names, reservation release reasons, payroll and PF / ESI left-out reasons, and the
  explanations of OEE, capacity and conversion cost (including the statement that no machine is connected). When such a text is changed in
  C#, change it in that list too; until then the page shows the English one.
- **Status names** made of two words ("InProgress") now read as words ("In progress") in every language, English included.
- **What stays in English**: error messages from the server, server texts that contain values (a gratuity rule's summary, amounts worked out
  with a formula), month names, exported files, and the company's own data (employee, item, ledger, lead-source and pay-component names,
  notes). Payslips and settlement statements are PDFs made by the server in English. The remaining modules' page text (projects, PLM, EHS, transport,
  maintenance, administration …) followed in phase L4.
- **Wording**: the subtitles of the CRM, service-ticket and BOM pages no longer refer to another vendor's product.
- **Quality**: machine-assisted, as in L1; payroll, PF / ESI, gratuity and labour-law wording needs a native speaker's check before anyone relies on it.
- **Tests**: E2E `i18n.spec.ts` also opens a Production, two Quality, an HR and a CRM page in Tamil and checks that a translated status
  filter keeps its English value.
- Verified locally on 2026-12-23: full backend suite 481/481; full Playwright 84 passed, 1 skipped (SMTP), 0 failed; `tsc` clean; lint at its
  existing 8 warnings. The pages of the four areas, detail pages included, were opened in Tamil for 10 test companies (407 page views, no page
  error) and the English left on them was read through: company data, month names, and server messages and texts with values. Eight pages were
  also opened in Arabic: no page error and no sideways overflow. No API, database or permission change.
- **An action could bring back the previous tab's list (fixed)**: found from a browser test that failed once in CI. When a tab or filter was
  changed while a save was still running, the end of the save loaded the list of the tab that had been open before, so for example a reopened task was
  missing under "Open" until the page was refreshed. Only the screen was wrong, not the data. Cause: `reload` of the shared `useApi` hook
  (`frontend/src/lib/hooks.ts`) kept the address it was created with; it now reloads what is on screen. E2E `my-tasks.spec.ts` changes the
  tab during a slow save: it fails with the old hook and passes with the new one.

### Screen languages, phase L4: Projects, PLM, EHS, Transport, Maintenance, Administration and the remaining pages (built 2026-12-24)
- **What is translated now**: the pages' own text of Projects (jobs, WBS, tasks, risks, resources), PLM (documents, drawings, engineering
  changes), EHS (incidents, permits, inspections, environment, risk, training), Transport (carriers, shipments, trips, vehicles, freight
  cost), Maintenance (equipment, plans, requests, orders, costs, spare parts), Administration (users, roles, workflows, security, audit log,
  health, data quality, notification texts, localization, integrations, import and Tally exchange) and the pages outside the modules
  (dashboard, KPI dashboards, saved reports, approvals, my tasks, assistant, account, companies, sign-in panel, forgotten and reset
  password) in the 13 languages. With this **every page of the app** is translated: 7,495 texts per language.
- **What stays in English**: the public home page; error messages from the server and server texts that contain values (for example "Same
  name as …" in data quality); files the server makes (PDF, Excel); action codes and stored values in the audit log; names of roles; sample
  names and codes in empty fields; and the company's own data. The mobile app is not covered. (The public home page and some texts
  missed here followed; see the next section.)
- **The assistant understands English questions only.** Its suggested questions are shown in the reader's language, but a click still sends
  the English question.
- **Wording**: the subtitles of approval workflows, warehouse bins, cost-centre reports and consolidation no longer refer to another
  vendor's product. "Open" on a button (open a page) and "Open" as a status are now two texts, because many languages use different words.
  The menu entry "Route & trip sheets" had been translated as production routings in nine languages; it now means trips.
- **Dates in Arabic**: a date such as "24 Dec 2026" was shown as "Dec 2026 24" on right-to-left pages, in every module. A left-to-right mark
  in front (`frontend/src/lib/format.ts`) keeps its parts in order. Month names themselves stay in English in every language (since done, see
  phase L5 below).
- **Quality**: machine-assisted, as before. Safety wording (permits, hazards, incident severity) also needs a native speaker's check before
  anyone relies on it.
- **Tests**: E2E `i18n.spec.ts` also opens six of the new pages (projects, shipments, equipment, permits, users, my tasks) in Tamil, checks
  that a suggested question of the assistant is sent in English, and that a date in Arabic keeps its order.
- Verified locally on 2026-12-24: full backend suite 481/481; full Playwright 84 passed, 1 skipped (SMTP), 0 failed; `tsc` clean; lint at
  its existing 8 warnings. The new pages were opened in Tamil for 11 test companies (590 page views) and then, for 8 of them, 12 detail
  pages and six list pages each directly (60 page views): no page error, and the English left on them was read through. Eleven pages and the
  sign-in page were also opened in Arabic: no page error and no sideways overflow. No API, database or permission change.

### Screen languages: public home page and the texts missed before (built 2026-12-24)
- **What is translated now**: the public home page (`/`) in the 13 languages: header, headline, the nine modules with their descriptions,
  industries, automation, the demo form with its answers, and the footer. A visitor picks the language from the globe in the header (on
  phones: in the ☰ menu); the choice is kept in the browser and also applies to the sign-in page. Without a choice the page is in English.
- **Texts missed in phases L1 to L4**: a second search found 57 texts of the app that only appear in special situations and were still in
  English: the steps of two-factor sign-in, the demo form on the sign-in page, the keyboard-shortcut window, column names of the bank
  statement import, headings of the bank reconciliation, titles of the asset dialogs, "(no access)" tiles on the dashboard, and two network
  messages. They are translated too. Now 7,715 texts per language.
- **Sentences corrected, in English first**: eleven sentences on the home page promised more than the product does, so they were changed
  before being translated. MRP gives buy-or-make suggestions with the shortage per item (it does not create requisitions with one click, and
  works from reorder levels, not safety stock); stock is kept per warehouse with storage bins as locations (not per-bin stock ledgers);
  production accounts for scrap (not by-products); e-invoice is a readiness check (nothing is sent to the government portal); alerts cover
  low stock, credit hold and invoice mismatch (not budgets); drill-down starts from the trial balance (not from the consolidated
  statements). A note for developers that visitors saw after sending the demo form was replaced by a plain sentence.
- **Layout**: the header keeps to one line in every language. The ☰ menu now starts at 1240 px instead of 1080 (at 1120 px the English
  header was 71 px too wide). Buttons may take two lines on phones. In Arabic the page is mirrored: text on the right, the picture on the
  left (not mirrored, because it shows figures), waves and arrows turned.
- **Spacing of the boxes**: in the Business assistant the answer touched the border of its box, two answers stood on each other without a
  gap, and on a phone the button covered the branch list. A measurement of every page (258 routes) found text on the border or boxes
  without a gap on more than 50 others, for example system health, cycle counting, inspection lots and non-conformances. Two rules in `globals.css`
  cover all of them: text, fields and messages that stand directly in a box get the margin of `.card-body`, and boxes keep 16 px from
  what stands above them. The rules apply to the screen only; printed documents do not change.
- **What stays in English**: error messages from the server, files the server makes (PDF, Excel), the slogan, sample values in empty
  fields, the browser tab title, and the mobile app. The planned entry in the menu now reads
  "Translation of server messages" (since done, see phase L5 below). The demo request itself goes to the sales team with its choices in English.
- **Removed at the owner's request**: the strip "Trusted by Manufacturers" with five company names. They came with the page design and the
  page should not name companies as customers without their consent. With its two texts gone there are 7,713 texts per language.
  Full E2E run on the production build after the removal: 86 passed, 1 skipped (password reset by e-mail needs an SMTP server), 0 failed.
- **For the owner to check**: the demo form does not send anything by itself while `NEXT_PUBLIC_DEMO_API_URL` is not set: it opens an
  email to `NEXT_PUBLIC_DEMO_EMAIL` (default `sales@vornloerp.com`), so that mailbox has to exist.
- **Quality**: machine-assisted, as before; a native speaker should read the home page before it is used for advertising.
- **Tests**: E2E `vornlo-landing.spec.ts` opens the home page in all 13 languages (headline, each module tab, no text left in English, no
  sideways scrolling at 390 px), sends the form in Tamil, checks the sign-in page and its demo form, and Arabic with the menu on a phone;
  `i18n.spec.ts` also compares the heading marks in every catalogue; `enterprise-p6.spec.ts` checks the margins and gaps on twelve pages
  and in the assistant's answers, on a phone too.
- Verified locally on 2026-12-24: production build, `tsc` and lint clean; all 7,715 texts present in 13 catalogues with matching
  placeholders and heading marks; Playwright 86 passed, 1 skipped (password reset by e-mail, needs an SMTP server); backend suite 481/481
  (no backend file changed). The home page header measured in 14 languages at 32 widths, signed in and signed out (896 measurements), and
  the nine module tabs in 14 languages at five widths (630): nothing wider than the screen. Box spacing measured on all 258 routes of the
  app (342 page views, once at 1360 px and once at 390 px): no text on a border and no boxes without a gap.

### Screen languages, phase L5: messages from the server, notifications, e-mails and month names (built 2026-12-24)
- **What is translated now**, in the 13 languages: what the server answers when it refuses something (missing or wrong values, permissions,
  business rules, locked periods); the lines it writes on pages (steps of the year-end closing, reasons in data quality, approvals, the
  answers of the assistant …); notifications; the e-mails for notifications, payslips and password reset; month names in dates and under
  charts; the title of the browser tab; and some small words that were still English. 2,697 texts per language on the server (2,230
  sentences, 47 notification and e-mail texts, 53 templates, 367 words) and 7,721 in the web app.
- **Which language**: pages and messages are in the reader's language (own choice → company default → English), older notifications too.
  Notification and payslip e-mails go out in the company's default language (17.9 Localization), because the user who causes the e-mail is
  not the one who reads it. A password-reset e-mail is in the language of the page it was asked from.
- **English stays the source.** Code, logs, audit log and database keep the English sentence; it is translated when it is shown to someone.
  A sentence without a translation is shown in English. No database change, no migration; rollback is the previous version of the app.
- **How it works**: the web app sends the language of the screen in `Accept-Language` (`*`: the user has not chosen, the company decides).
  `ServerText` (`backend/src/Rajex.Infrastructure/Localization`) recognises the English sentence, takes the numbers, codes and names out of
  it and puts them unchanged into the translation from `Messages/<code>.json`. `[ServerText]` marks the fields of an answer that hold such
  a sentence. **Callers that send no `Accept-Language` (mobile app, integrations) get English, as before**; the `code` of an error is the
  same in every language, so programs should read `code` and not `title`.
- **Adding a message**: write the English sentence in the code and its 13 translations in the catalogues. `ServerTextTests` reads the
  source code and fails when a sentence is missing in the catalogues or a translation has lost one of its values; it names the place in
  the code and what to do. A language nobody can translate at that moment may hold the English text. An entry the code no longer needs does
  no harm.
- **Dates**: "24 Dec 2026" shows the month in the reader's language, in German as "24. Dez. 2026" and in Chinese as "2026年12月24日". Other
  date formats (with "/" or "-") are not affected. A date is no longer broken over two lines in a narrow table. Under a chart with
  twelve months only every second name is shown when all of them would overlap.
- **What stays in English**: files the server makes (PDF, Excel, CSV) and papers printed for a customer or supplier, with their dates;
  texts stored with a document (narrations, "Drafted by the assistant …") and whatever people typed themselves, notification wording
  changed under 17.8 included; the technical part of about 200 checks inside the database (`ledger_integrity: …`); errors reported by the
  mail server; amounts in words on invoices; and the mobile app.
- **Wrong words corrected**: words with two meanings in English had been translated with the wrong one in some or all languages, for example
  "Open documents" (a list, not a command), "On" (switched on, not a date), "Due" (a deadline, not an amount to pay), "Record", "Count",
  "Match" and "Dispatch" as headings, "Withdraw" (a request, not money) and "Lead time".
- **Unreadable values**: a request with a value that cannot be read is answered with the field, "equipmentId: the value is missing or not in the
  right format." (in English too), instead of the framework's sentence with the name of a .NET class.
- **Fixed along the way**: "New maintenance work order", "Assign shift" and "Record training" showed the first equipment, employee, shift or
  course as chosen but sent an empty value when the form was opened before the list had arrived. They now send what they show, and the
  button waits for the list.
- **Quality**: machine-assisted, as before. Messages about tax, payroll and safety also need a native speaker's check before anyone relies on
  their exact wording.
- **Tests**: `ServerTextTests` (every language has every text with the same values; every refusal, explanation, notification, template and word
  in the source code is known; recognition of a sentence with its values; every marked field of an answer is translated); `ServerLanguageTests`
  (refusals, the company's default language, unreadable and empty requests, what people typed is not translated, notifications are kept in
  English and shown and mailed translated, password-reset e-mail); E2E `i18n.spec.ts` (same placeholders in every catalogue, title of the
  browser tab, refused sign-in, "code already exists", a year-end line from Tamil to Hindi and back, Tamil and Arabic dates) and
  `enterprise-p4.spec.ts` (the maintenance form with a slow list).
- **Verified locally on 2026-12-24** (production build, fresh databases): backend 509 tests passed; Playwright 86 passed, 1 skipped
  (password reset by e-mail, needs a mail server); the maintenance and workforce specs nine times in a row without a failure;
  `dotnet build -warnaserror`, `tsc` and `eslint` without errors. 342 pages of a company with data (208 lists and forms, 134 details) were
  opened in Tamil without an error; what was still English there is company data, codes and the texts listed above.

### Nightly backup on the VPS (built 2026-12-24)
- **Before**: the live stack only made a database dump before each API deployment. Attachments and the key ring of two-factor sign-in were in no
  backup of ours, and System health always showed the backup as Unknown.
- **What changed**: `docker-compose.yml` has a `backup` service (behind the profile `backup`, so a local `docker compose up` does not start it):
  every night at 20:30 UTC a checked set of database, attachments and key ring, kept 30 days in `/opt/pro-erp-backups/nightly`, and once a week a
  restore drill. `deploy-vps.yml` builds it, makes a backup with it before it replaces the running one, and runs a restore drill; a failure is
  reported and leaves the site alone. The API reads the two times from a volume it cannot write to and never sees the sets.
- **The schedule** (`deploy/backup/run.sh`, also used by `deploy/compose.yml`): a missed backup or drill is made up for at once, a failed backup is
  tried again after 30 minutes, and a backup and a deployment at the same moment wait for each other.
- **The scripts**: an unfinished set is removed instead of looking like a backup; two runs in one second no longer clash;
  `RAJEX_BACKUP_MIN_FREE_MB` stops backups before they fill the disk the database works on (a drill counts the space for the restored copy as well).
- **Not covered**: the sets are on the same server; since 2026-12-26 a Google Drive can be connected that gets an encrypted copy of each (see
  "An encrypted copy of every backup in Google Drive"). A backup that stops was only visible in System health; since 2026-12-25 the app tells
  administrators (next section).
- **Rollback**: `docker compose --profile backup rm -sf backup` stops the service and leaves the sets. No migration, no change to stored data.
- **Tests**: `scripts/tests/vps-deploy-test.sh` (new, in the CI job "deploy") runs the real deploy script against a throwaway copy of the stack; the
  schedule and the disk limit are tested in `scripts/tests/backup-scripts-test.sh`; `scripts/tests/deploy-test.sh` checks System health as well.
- **Verified locally on 2026-12-24**: `vps-deploy-test.sh` 38 passed, `deploy-test.sh` 30 passed, `backup-scripts-test.sh` 44 passed, none failed; the
  deployment from the version that is live now (`main` at 032cdb2) to this one, on a throwaway copy; System health opened in a browser in English
  and Tamil.
- **On the VPS since 2026-12-25** (deployment of `main` at 3116b5b): the service was built and started, its first backup was made and the restore
  drill of a backup passed; the site and the API answered before and after. The first run at the nightly time and System health there have still to be
  looked at.

### Backup warnings in the app (built 2026-12-25)
- **Before**: when the nightly backup or the weekly restore drill stopped, only System health showed it, to somebody who opened that page. An old
  restore drill was not marked there at all.
- **What changed**: everyone who may open System health (`company.manage`) gets a notification in the app (🔔) when no backup has completed in 26
  hours, when no restore drill has passed in 9 days, or when the app cannot see the time of the last backup. It opens System health, is written in
  the reader's language (14 languages), and disappears by itself when the problem is solved. System health marks an old drill as Stale as well.
- **How often**: checked once an hour. One open notification per person, company and problem; it counts as new again after a week while the problem
  lasts. Nobody is warned in the first 2 hours after the app starts (`Notifications:BackupGraceMinutes`), because the backup service first makes
  up for what it missed while the server was off.
- **One rule**: `BackupMonitor` decides what is too old for both System health and the warnings, so the two cannot disagree. It reads the two times
  the backup service writes (`Backup:StatusFile`, `Backup:DrillStatusFile`); where the first is not configured nobody is warned.
- **Not covered**: the app cannot warn while it is down itself; that needs a check from outside (`docs/RUNBOOK.md` §1). E-mail goes out only once an
  SMTP relay is configured (none is) and the person has turned on e-mail notifications: one for each person, not one for each company.
- **Rollback**: deploy the previous version. No migration and no new setting on the server; notifications already created stay readable.
- **Tests**: `BackupMonitorTests` (limits, missing and unreadable files), `NotificationTests` (who is told, once, again after a week, solved, one
  e-mail per person); `ServerTextTests` now finds every notification text in the code, wherever it is written.
- **Verified locally on 2026-12-25**: backend 519 tests passed; browser suite 88 passed, and the password reset by e-mail, which needs a mail server
  and is skipped in CI, passed with a local one. On a running copy with old backup times the warnings appeared, opened System health and went away
  after a new backup, also in Tamil and Arabic and at 360 px; nobody was warned right after a start; an owner of two companies got one e-mail per
  problem. Not looked at on the VPS yet.

### Narrow windows, tablets and phones (built 2026-12-25)
- **What was wrong**: below about 1280 px the app's top bar was wider than the window. At 1024 px theme, account and "Sign out" lay outside it in
  every language (165 px too wide in English, 286 px in Malayalam). The ☰ button of the phone layout was also shown in wide windows, where it does
  nothing. On a phone the list of notifications began left of the screen. Some pages were too wide as well, mostly because of rows of buttons with
  long labels: at 1024 px 5 of the 181 menu pages in Tamil and 22 in Malayalam, at 360 px 33 in English. At 1101–1180 px so was the sales
  invoice in English (72 px), and up to 1366 px other documents in longer languages, because their two cards had to stand side by side.
- **Top bar**: above 1280 px it holds the same items as before; the pickers and the user's name now give way first. At 1280 px and below, phones
  included, language, theme, account and "Sign out" are a menu behind the user's name (`components/UserMenu.tsx`), so on a phone the language,
  the theme and the account page can be reached inside the app for the first time. The menu and the notifications close on Escape, on a press
  elsewhere and when the focus moves on (`lib/usePopover.ts`), and open inside the screen in Arabic too.
- **Pages** (`globals.css`, and one line each in four components): a row of buttons goes on in the next line when it does not fit; a label
  wider than the place for its button takes a second line; a table that stands directly in a card scrolls inside the card, like the other tables;
  the second card of a document goes below the first when both do not fit side by side.
- **Tests**: `frontend/e2e/top-bar.spec.ts` (the bar at 11 widths in 14 languages; the menu, the notifications and signing out in a narrow window
  and on a phone, also in Arabic). Checked by a script on local demo data, not part of CI: all 181 menu pages in 14 languages at 360, 641, 901,
  1024 and 1280 px, and 93 document pages and forms (every kind) in English, Tamil, Malayalam, Arabic and German at 360, 641, 1101 and 1280 px:
  none is wider than the window. At 1440 px the pages look as before in English, Tamil and Malayalam, except where something did not fit.
- **No** new texts, API change or migration. **Rollback**: revert the commit.

### Approval chains decide on documents (built 2026-12-25)
- **Before**: under Administration → Approval workflows a company could set up chains ("department head, then managing director, from ₹50,000"), but
  no document asked for them. Every document was approved by one other person as if there were no chain. Changing an existing chain always failed
  with 409.
- **What changed**: an active chain now decides on journals, purchase orders, amendments of approved purchase orders, supplier bills, sales orders
  and production orders. The server picks the chain from the document's own amount; each step is decided by a different person who holds its role for
  the branch; nobody decides on a document they prepared; the document is posted, approved or released only with the last step. A rejection returns
  it to its preparer and the chain starts again. All rules: `docs/erp-approval-matrix.md` §4.2.
- **Without a chain nothing changes**: the company's own approval settings, permissions and limits work as before, for every document type.
- **Production orders** can wait for approval for the first time (status *Pending approval*), and only under a chain. The amount is the planned cost:
  components at moving average, else the last receipt, else the released standard cost, plus overhead. A component without any cost counts as nothing
  and is named to the approver.
- **On the pages**: each of these documents shows its chain, whose turn it is, who decided what and when, and earlier rounds. The buttons follow the
  turn ("Approve step 1 of 2"). My approvals lists only what the reader can decide now, amendments and production orders included. The set-up page
  explains the rules, counts the active people of each role and warns about a chain that could get stuck. People of the next step get the
  notification, not everybody with the approval permission. The dashboard and the mobile app follow the same rules.
- **Migration** `20261225072948_ApprovalChains`: six nullable columns on `production_orders` (submitted, approved, rejection reason, planned cost)
  and the nullable `label` on `document_approval_records`. No existing row changes. `Down` first sets waiting production orders back to Draft, then
  drops the columns. Verified up → down → up on a scratch database.
- **When it is deployed**: a chain that is already active starts to decide at once, also on documents that already wait. Look at Administration →
  Approval workflows afterwards: a chain with a warning can be corrected or switched off there; documents that wait then take the ordinary approval.
- **Rollback**: deploy the previous version; it ignores the new columns and everything else works as before. It does not know a production order that
  waits for approval: while a company has one, its list of production orders answers with an error. So approve or reject those first, or set them back
  to Draft as the migration's `Down` does.
- **Not built**: deputies, reminders and escalation after a time limit, chains for other document types.
- **Texts**: 40 new sentences on the pages and 17 from the server in the 13 languages; the mobile app stays in English.
- **Tests**: `ApprovalChainTests` (15: order of steps, own documents, second step by the same person, rejection and new round, one posting only, planned
  cost, larger value of an amendment, chain changed while documents wait, several matching chains, role for one branch, two people at the same moment,
  notifications, dashboard, refused and flagged chains); `ServerTextTests`; browser test `approval-chain.spec.ts` (set-up page, a journal through both
  steps and back, production order, amendment, Tamil); mobile flow and model tests, and a chain through the real API in `test/live`.
- **Verified locally on 2026-12-25**: backend 534 tests passed; browser suite 90 passed, 1 skipped (password reset by e-mail, needs a mail server);
  mobile 48 passed, and 12 of 13 live tests against a local API (the 13th needs a server with a minimum app version, set in CI). Pages looked at in
  English, Tamil and German at 1360 and 390 px. Upgrade drill with documents made by the version that was live: nothing was lost; orders and journals
  that were waiting followed the chains; a chain that could not finish was flagged, switched off, and the ordinary approval posted its journal; going
  back to the live version and forward again worked, with the one limit described under Rollback. Not looked at on the VPS yet.

### Users' own addresses and limited logs on the VPS (built 2026-12-26)
- **Before**: on the VPS every request reaches the API from the web container, and the API did not believe the address that the Caddy in front
  passes on. So all users had one address (the container's, `172.…`): in the audit log, in the list of signed-in devices, and for the sign-in limit.
  20 sign-ins a minute was the limit for everybody together; one person, or a stranger, could use it up and nobody else could sign in. The logs of
  the containers had no size limit.
- **What changed** (`docker-compose.yml`): the API believes `X-Forwarded-For` and `X-Forwarded-Proto` when they come from one of the private
  networks Docker uses (`TRUSTED_PROXY_NETWORKS` in `.env`, optional), and takes the last entry only, the one Caddy writes. The web, API and database
  containers keep 5 log files of 20 MB each.
- **Limits per address**: an IPv6 line has a whole network of addresses, so its network (/64) counts as one caller. IPv4 addresses are recorded as
  `203.0.113.7`, no longer as `::ffff:203.0.113.7`.
- **The port of the site**: `docker compose up` now opens it on `127.0.0.1` only, because a header sent straight to the web container is passed on
  unchecked. On the VPS it was closed to others already. Whoever wants to open it elsewhere sets `WEB_PORT`.
- **A side effect**: the API now knows that the connection is https and tells browsers to use https only for this name for 30 days
  (`Strict-Transport-Security`; the reference stack does this for a year). It also shows from outside that the setting works.
- **When it is deployed**: web and API containers are replaced as in every deployment, their old logs go with them. The database container is not
  touched; it gets its log limit when it is replaced by hand (`docs/DEPLOYMENT.md` §7). Addresses recorded before stay as they are.
- **Rollback**: deploy the previous version, or `TRUSTED_PROXY_NETWORKS=` in `.env` and `docker compose up -d --no-deps api` for the old behaviour.
  No migration, no change to stored data.
- **Tests**: `ClientAddressTests` (whose address is recorded, made-up entries, unknown senders, limits per address and IPv6 network);
  `scripts/tests/vps-deploy-test.sh` signs in through a real Caddy in front of a copy of the VPS stack: own address recorded, a claimed one not, 25
  wrong sign-ins of one user lock nobody else out, log limits of all four containers, the port closed by default.
- **Verified locally on 2026-12-26**: on a copy of the VPS stack with Caddy in front, the version before recorded `172.18.0.4` for every user, and
  after 25 wrong sign-ins of one user another one with the right password was refused; with this version each user's own address is recorded and the
  other one signs in. Sign-in, renewing the session and a page reload in a browser also work over real https. `vps-deploy-test.sh` 50 passed,
  `deploy-test.sh` 30 passed; backend 536 tests passed; browser suite 90 passed, 1 skipped (password reset by e-mail, needs a mail server). The
  deployment from the version before to this one, on a throwaway copy: the database container stayed as it was, the session of a signed-in user went
  on; the database container was then replaced by hand, no data was lost.
- **On the VPS since 2026-12-26** (PR #40): API answers of the live site carry `Strict-Transport-Security`, which they did not before, so the API
  believes the proxy. Public pages, refused sign-ins in every language and protected routes answer as before, and the backup made during the
  deployment passed its restore drill. Still open: a signed-in user has to see their own public address under Account → Signed-in devices, and the
  database container has no log limit until it is replaced by hand.

### An encrypted copy of every backup in Google Drive (built 2026-12-26)
- **Before**: the nightly backups were on the same server as the database. When the server is lost, both are.
- **What changed**: the backup service can put an encrypted copy of every set into the owner's own Google Drive (`deploy/backup/offsite.sh`, in both
  Compose files). It does nothing until the owner has set it up once: a small script in their Google account that receives the copies
  (`deploy/backup/google-drive/`), and the command `offsite.sh setup` on the server. The steps are in `docs/DEPLOYMENT.md` §7.
- **Why a script in the owner's account**: the server gets no Google password and no key to the Drive, only the address of the script. The script may
  touch only the files it has made itself; whoever learns the address can add files to that folder, but neither read nor change a copy.
- **Encryption**: AES-256 with `gpg` and a random passphrase of 25 characters, shown once at the set-up, which wants it typed back. Google never gets
  it. Every copy is opened again and compared before it is sent, and Google Drive's own checksum is compared after it has arrived.
- **How it runs**: within a minute after every backup; tried again after 30 minutes when it fails, with the same encrypted file, so nothing is stored
  twice. Files larger than 4 MB go in parts. In Google Drive the copies of 35 days and the first one of each month for a year stay.
- **In the app**: System health has a line "Last copy outside this server" (or "Not configured"), and whoever may open it is warned in the app (🔔) when
  there has been no copy for 50 hours. Both in 14 languages.
- **The server is lost**: `offsite.sh open` turns a downloaded copy into a backup set again, for the usual restore (`docs/RUNBOOK.md` §3.6c). A copy
  also opens on any computer with `gpg` and `tar`.
- **Limits**: Google's own side can only be tried with the owner's account. A copy that is sent takes disk space for one more backup set until it has
  arrived. The server's own files of the last 30 days stay unencrypted, as before.
- **Also corrected**: two restore drills that started in the same second used the same scratch database, and the one that was refused removed it from
  under the other (seen in our tests only; the service makes one drill at a time). Every drill has a name of its own now, and one that is refused
  removes nothing (`scripts/backup-drill.sh`).
- **Rollback**: `offsite.sh off` ends the copies; or deploy the previous version, which ignores the settings. No migration, no change to stored data.
- **Tests**: `scripts/tests/google-script-test.mjs` (the script on Google's side), `scripts/tests/offsite-copy-test.sh` (set-up, encryption, parts,
  lost answers, no space here or there, damaged files, restore from a copy), `scripts/tests/vps-deploy-test.sh` (on a copy of the VPS stack: the
  nightly copy by itself, then the server is lost and a new one starts from the copy), all with a stand-in for Google that runs the real script;
  `scripts/tests/backup-scripts-test.sh` (two drills at once, a drill whose database name is taken); `BackupMonitorTests`, `NotificationTests`, `ServerTextTests`.
- **Verified locally on 2026-12-26**: `vps-deploy-test.sh` 64 passed, `deploy-test.sh` 30, `offsite-copy-test.sh` 43, `google-script-test.mjs` 12,
  `backup-scripts-test.sh` 47, backend 542, none failed; browser suite 90 passed, 1 skipped (password reset by e-mail, needs a mail server). 27
  deliberate faults in `offsite.sh` and `run.sh` were each found by a test. System health was looked at in English, Tamil and Arabic, on a wide
  screen and at the width of a phone. Not tried: Google itself.
- **On the VPS since 2026-12-26** (PR #41, `main` at 081a0cf): the new service made a backup (1.3 MB, so a copy is one file) and the restore test
  passed. Copies start when the owner has connected their Google Drive (`docs/DEPLOYMENT.md` §7); until then System health says "Not configured".

### Containers without rights on the VPS (built 2026-12-26)
- **Before**: the web and API containers on the VPS ran as ordinary users already, but their file systems were writable and Docker's usual rights were
  within reach. The program of the web server belonged to its own user, so somebody who broke into it could have changed it, and the change would have
  stayed until the next deployment. The backup service and the reference stack in `deploy/` were protected already.
- **What changed** (`docker-compose.yml`): web and API get the same protection. Their file systems are read-only (`read_only`), they have none of the
  special rights of Linux (`cap_drop: [ALL]`), and no program in them can hand some out (`no-new-privileges`). That also makes the way from a broken
  container to the server and to the other applications on it much harder.
- **What they still write**: attachments and the key ring in their volume, as before, and temporary files in memory: `/tmp` (API 256 MB, web 64 MB) and
  the pictures the web server has prepared (64 MB). Without them large uploads would fail; this was tried.
- **For the users nothing changes**: no screen, no address, no data, no migration.
- **Left as it is**: the database container. A deployment never touches it, its image needs rights while it starts, and it publishes no port. Also open
  from the list of `docs/erp-release-readiness.md` (SEC-1): logs as JSON, more shared memory for PostgreSQL, migrations as a step of their own.
- **Also corrected: backups while the application is in use.** The health check of the API writes a small file into the attachment folder every 10
  seconds and removes it again. When that happened while `scripts/backup.sh` packed the folder, `tar` said "file changed as we read it" and the backup
  failed. With few attachments packing takes a moment and this was rare; as soon as it had taken longer than 10 seconds, every nightly backup and
  every restore drill would have failed. A folder that changes is now accepted, because the files of the dump are all there before; a file that
  changes still fails the backup. Found by the deployment test, whose stack now holds a file of 9 MB.
- **When it is deployed**: web, API and backup service are replaced, as in every deployment that changes `docker-compose.yml`. `.env` and
  `docker-compose.override.yml` on the server are not touched; the settings of an override file still apply on top.
- **Rollback**: deploy the previous version. No migration, no change to stored data.
- **Tests**: `scripts/tests/vps-deploy-test.sh` starts with web and API as they were, deploys this version, and then tries in all three containers to
  change the program, as their own user and as root; it sends a file of 9 MB through web and API and back, and looks for refused writes in their logs.
  When the server is lost, that file comes back from a copy in two parts. `scripts/tests/backup-scripts-test.sh`: a backup while the application
  writes into the folder, and one while a file changes.
- **Verified locally on 2026-12-26**: `vps-deploy-test.sh` 73 passed, `deploy-test.sh` 30, `backup-scripts-test.sh` 52, `offsite-copy-test.sh` 43, none
  failed. The whole browser suite ran against the protected containers themselves: 90 passed, 1 skipped (password reset by e-mail, needs a mail
  server), and no refused write in their logs. With any single part of the protection taken away the new checks fail, and with the backup script as it
  was the new backup test fails. Compared with the containers as they were: the pages come at the same speed. Besides temporary files the web server
  used to write copies of its ready-made pages next to its program; that is refused now without a message, and it serves them from memory.
- **On the VPS since 2026-12-26** (pull request #43, 20:27 UTC): API healthy, a backup made with the new script, its restore test passed, all four
  containers running, home page and sign-in page without errors in a browser. The first attempt did not reach the server (port 22 did not answer for
  two and a half minutes) and changed nothing. To see the protection itself, on the server:
  `docker inspect --format '{{.Name}} {{.HostConfig.ReadonlyRootfs}} {{.HostConfig.CapDrop}}' pro-erp-web-1 pro-erp-api-1` answers `true [ALL]` for both.

### Deployments that leave no broken version on the VPS (built 2026-12-27)
- **Why**: on 26 December 2026 nobody could sign in for 30 minutes (19:32–20:02 UTC; no data was lost). A migration had been given another name after
  it was deployed. The new API therefore made the same change in the database a second time, failed, and stopped on every start. The deployment left it
  there. The next one had the correction, saw no difference to the last version that had worked, did not rebuild the API, and still reported success:
  it looked at the home page and the sign-in page only, which come from the web server.
- **What changed** (`.github/workflows/deploy-vps.yml`; the steps are in `docs/DEPLOYMENT.md` §7):
  - **A version that does not fit the database is refused**, before anything is built: every migration that the database has must be in it. A version
    that is older than the one that runs is not deployed over it either, when its checks end later.
  - **The migrations are a step of their own**, by the new version, while the version before goes on (this was open in SEC-1). If they fail, it is not
    replaced. Everything is built before that, and the copy of the database is now taken right before it.
  - **A version that does not start, or does not answer, is replaced by the one before**, by itself: containers, images and checkout.
  - **Success means that the sign-in service answers**, through the web server, on the server itself and from outside.
  - **What does not work is rebuilt**, also when nothing has changed since the last good version, and also after a deployment that was cut off.
  - One deployment at a time on the server, also when the connection to the first one broke.
- **Also corrected: how to restore the copy of the database.** The command that the log and `docs/erp-release-readiness.md` named (`pg_restore --clean`
  into the database that is there) leaves the tables of the newer version behind, and the next deployment stops at them (tried). The copy goes into a
  new database now: `docs/RUNBOOK.md` §3.7.
- **What it does not see**: a version that starts and answers but calculates wrongly or has a broken page; the tests before the merge are for that. The
  check asks the sign-in service without a password, so that no failed sign-in is recorded: it proves that web server, API and database work together.
- **For the users nothing changes**: no screen, no address, no data, no migration. `.env` and `docker-compose.override.yml` are not touched.
- **Rollback**: deploy the previous version of the workflow file.
- **Tests**: `scripts/tests/vps-deploy-test.sh` runs the real script against a copy of the VPS stack with a renamed migration, a migration that is
  impossible in this database, an API that does not start after it has changed the database (with the restore of the copy as in the runbook), a web server
  that does not start, the night of 26 December, a connection that breaks in the middle, a site that cannot be reached from outside, and an older
  version that comes later. A user signs in whenever the site has gone on or has come back.
- **Verified locally on 2026-12-27**: `vps-deploy-test.sh` 120 passed, `deploy-test.sh` 30 passed, none failed. Run against the
  script as it was, 29 checks failed; among them, as in the night of 26 December, a deployment that reports success while nobody can sign in. Measured
  there: an API that does not start takes the sign-in away for 8 seconds, a web server that does not start the site for 4, until the version before is
  back; the VPS is slower. The live site gives the answers that the new check asks for (home page 200, sign-in page 200, sign-in service 401).
- **On the VPS since 2026-12-27** (pull request #44, 03:59 UTC; nothing had to be replaced, all checks passed). The first deployment that really replaced
  something came right after it (04:10–04:23 UTC, commit `4fd07e5`, with one migration): the site went on during the 12 minutes of building, during the
  copy of the database and during the migration; the new API was healthy 13 seconds after the old one was replaced, and the web server answered 8 seconds
  after its turn.

### Optional services reach the application, and one report no longer stops the others (built 2026-12-27)
- **Why**: commit `7be560d` brought scheduled reports, outgoing webhooks, an AI service, an S3 store and a connection for GST, and a checklist for
  switching them on. Two things did not work:
  - **The settings never arrived.** The API gets only the settings that the compose file names. The one of the VPS named none of the 20 in the checklist,
    so whoever followed it saw nothing happen, and no message.
  - **One scheduled report that could not run ended the whole round**, for example because the role of its owner had changed. The reports after it, those of
    other companies too, waited behind it, and the next round ended at the same place.
- **Settings**: `docker-compose.yml` hands on every setting that `deploy/compose.yml` does (except two that describe the other stack's proxy and log
  format). What `.env` does not have stays off, as before. Half of a service's settings, or a wrong one, is refused at the start with a line that names it;
  the deployment and the command of the checklist find that before anything is replaced. Commit `9a8f9ec` handed on most of them too, on `main`, while this
  was being tested; the two lists are one now, with the defaults of that commit (mails come from "Vornlo ERP", their links go to https://vornloerp.com).
- **Checklist** (`docs/OPS_ACTIVATION_CHECKLIST.md`) written anew for the VPS: how a setting is entered, checked and put into effect, what leaves the server
  with an AI service, that GST needs a provider and an adaptation first, that an object store is outside the backups, and the real set-up of the copies in
  Google Drive (a command, not the env file).
- **Reports**: each one runs by itself. One that cannot run is recorded as failed, with the reason in its history, and gets its next date; the others run.
  Reasons that only a programmer understands go to the log, not to the screen.
- **Found on the way, and corrected**:
  - A webhook receiver that does not answer was asked again in every round, without a record, and held up the scheduled reports. Now it is a failed attempt.
  - A mail server that does not answer would have held up everything in the background for good. A mail has 30 seconds now, and notifications, mails, webhooks
    and reports run independently of each other. Port 465, which cannot work, is refused.
  - An object store would have hidden all attachments saved before it. They are read from the disk now. The health check asked the store every 10 seconds, which
    providers charge; a good answer counts for 5 minutes now.
  - AI: a refusal was shown as "An unexpected error occurred"; there are clear texts now, in 14 languages. The names of the models were fixed in the program,
    and providers take models away; the name is a setting now. The key goes in a header instead of the address, PDFs to OpenAI in the form it documents.
  - Reset links that expired while no mail account was set up are not sent when there is one.
  - The page API & integrations showed "Offline JSON" for GST. There is no such export; it says "Not configured".
- **Not tried with a real account**: mail, AI, object store and GST were tested with stand-ins on the test machine; the object store also with an S3-compatible
  server (versitygw).
- **For the users nothing changes** until a setting is there: no address, no data, no migration.
- **Rollback**: deploy the previous version. It does not hand the settings on, so the services are off again. Only when an object store was in use: copy its
  files back to the disk first (checklist, 5), because the previous version does not see them.
- **Tests**: backend 590 passed (25 new; of the first 16, nine failed on the program as it was). The test of the VPS deployment switches the services on in a
  copy of the VPS stack with the lines and the command of the checklist, resets a password through a mail that a stand-in mail server got, leaves out a
  setting and sees that nothing is replaced, and switches them off again: 139 checks passed. It also compares the settings that the two compose files
  hand on, and those named in the checklist and in `.env.example`; on the files as they were, all 20 settings of the checklist failed. Deployment test
  of the stack in `deploy/`: 30 passed. Browser suite: 90 passed, 1 skipped (it needs a mail server, and the deployment test does the same with one).
- **On the VPS since 2026-12-27** (pull request #46, 09:25 UTC; all checks passed before and after the merge). The site went on during the 15 minutes of
  building. The new API was healthy 12 seconds after the old one was replaced, the web server answered 7 seconds after its turn; no migration. A backup with
  the service of this version was made and restored in a test. `.env` was accepted as it is. Seen from outside the sign-in page, the refusal of a wrong
  password and the public settings of the API answer as before; which optional services are on, only an administrator sees.
- **Room on the server**: 26 GB were free on 25 December, 9.8 GB after this deployment. Every version that is built leaves parts in Docker's cache. The last
  four deployments did not take more. `docker system df` on the server shows what takes the room.

### Small corrections on the screens (built 2026-12-27, on the VPS since 2026-12-29)
- **Why**: a walk through the 15 business flows of `docs/erp-test-plan.md` found seven small mistakes on the screens, none of them in an amount. Four more were
  found while they were corrected. The list, with the test of each, is in section 2 of that document.
- **What is different for the users**:
  - My approvals is up to date by itself: it follows the bell, is read again when the window comes back to the front, and has a "Refresh" button. When the
    last document of the chosen kind is decided, it shows the others instead of "Nothing is waiting".
  - An RFQ has two links that do what they say: record a supplier quotation, and compare the quotations. Its heading no longer says "RFQ" twice.
  - An order on hold does not offer "Record confirmation". The server refused it already.
  - An inspection lot names its non-conformances by number and state.
  - The status filter of the journals, and that of EHS incidents in the report builder, offer the states these documents can have, and no others.
  - States are words in the reader's language everywhere ("Under investigation", "On hold", "Partly received").
  - Buttons, fields and links next to each other have a gap on every page. `.toolbar` and `.btn-row` had been used without a style.
- **API**: an inspection lot has one more member, `nonConformances` (id, number, status); `nonConformanceIds` stays. No migration.
- **How it was looked for**: every filter of all 182 pages of the menu was tried with every choice (131 filters, 576 choices; only the journals' was refused),
  and on the same pages and the first document of each list, controls closer than 4 px were measured at 1360 and 360 px width. What is left are links without a
  border in table cells.
- **Rollback**: deploy the previous version; nothing is stored differently.
- **Tests**: backend 590 passed. Browser suite 90 passed, 1 skipped (it needs a mail server). The six browser tests with new checks were run against the
  version before as well: each failed, at the new check. The pages were looked at in English, Tamil and Arabic.
- **On the VPS since 2026-12-29** (merge commit `87873fb` on main, 04:20 UTC, all checks passed before it). The site went on during the 12 minutes of building;
  no migration. The API was healthy 12 seconds after it was replaced, the web server answered 6 seconds after its turn. Seen from outside: the page files of
  the live site hold the corrections of My approvals, RFQ, production order, inspection lot, journals and report builder, and its style sheet the new rules.

### Corrections from the walk through all steps (built 2026-12-30, on the VPS since 2027-01-02)
- **Why**: all 193 steps of the 15 business flows and their set-up (`docs/erp-test-plan.md`, section 2) were walked through on a copy of the version that was on the
  VPS, with three sign-ins, shortly after midnight in India. Every flow went through and every amount was right. Fourteen mistakes were found around them; section 2
  of that document lists each with its test.
- **What is different for the users**:
  - **Today is the company's own day.** The server counted in UTC, so from midnight to 05:30 in India its "today" was still yesterday. Job work sent out and received
    in that time was posted on the day before, with its journal; goods in transit showed "−1 days"; "today" on a report or in a new form was the day before. Now
    Administration → Localization → Time zone decides which day it is, in the server and in the browser, whatever the clock of the device says.
  - **Reports as PDF are whole.** A report with more than six columns was printed on an upright page and cut off at the right: the general ledger came without
    Debit, Credit and Balance. Such a report lies on its side now, and every column has room for its longest word and amount.
  - **Quotations, orders, invoices and notes have room for large amounts.** From about a lakh a line, the tax and the total were printed over each other. The
    columns take the room they need now; with amounts in crores the letters get smaller. The same holds for the receipt of a counter sale. Documents with small
    amounts look as before.
  - **Files made at the same moment do not disturb each other.** When two people made a PDF at the same time, words and amounts could stand in the wrong place, in
    about one file of three. The files are made one after the other now; one takes some hundredths of a second.
  - **The place of supply names the state** ("33-Tamil Nadu") on printed quotations, orders, invoices and notes and on the page of an invoice, as a tax invoice to
    another state has to.
  - **Excel files can be calculated with.** In 17 reports, all stock reports among them, quantities, counts, percentages or dates were texts, and the sum of such a
    column was 0. They are numbers and dates now, also in the files of the report builder.
  - **A refusal is told in the dialog that is open**, just above its buttons. About 40 dialogs left it on the page behind them, where it could hardly be seen. What
    has been typed stays.
  - **A busy or restarting server does not end a sign-in.** People who opened a page during a deployment, or after many pages in a short time, were sent to the
    sign-in page. The page asks again by itself now and opens as soon as the server answers.
  - **Stock issues and counts are decided by what they are worth.** Before they are posted they had no amount: My approvals and the notification showed 0.00, and an
    approval chain "from 50,000" did not cover them. Their estimated value counts now: what goes out at the average cost in the warehouse, a count for its
    difference from the books. A person's own approval limit had always been checked against the posted value.
  - The menu entry of the page that is open loads it again, unless something has been typed into the page.
  - The ageing on the dashboard is as of today, not as of the end of the financial year, which had shown everything as overdue.
  - In the general ledger, the cash and bank book and the year-end closing, a long account name no longer covers the date field next to it.
  - Names from the program ("BankTransfer", "PartiallyDelivered", "CustomerReceipt") are words: on GSTR-2B results, runs of a scheduled report, asset book history,
    stock movements and the segregation-of-duties page, in all Excel, CSV and PDF files, on the vouchers, and in the text of new postings. What was posted before
    keeps its text.
- **How it works**: `CompanyClock` (Infrastructure, `Localization/`) holds the time zone of the company that a request or a piece of background work is for; the
  middleware starts it and the access check sets it, with the zone kept in memory for a minute. About 75 files took the day from `DateTime.UtcNow` and take it from
  there now. In the browser, `todayIso()` in `lib/format.ts` does the same with the zone that the page has loaded. `Modal` receives what `useAction` reports while it
  is open. `refreshSession()` tells "the sign-in is over" (only the server's own word) from "the server could not be asked". `StockAdjustmentWorth` is the one place
  that says what an adjustment is worth, for the chain, the notification and My approvals. `TableWidths` (Infrastructure, `Documents/`) measures the texts in the
  bundled font and gives every printed table its columns. `PdfSupport.Render` holds a lock, because MigraDoc 6.2.4 keeps the font it used last in one static field
  for all threads (`FontHandler.FontToXFont`). `PlainNumber` is a number of a report that is no amount; `Wording` (Domain) turns the name of a status
  or a kind into words.
- **Left as it was, on purpose**: the Integration API and its dates (UTC, as documented), the time a scheduled report runs, dates and texts that are already in the
  books.
- **API**: no new endpoint; a sales invoice has one more field to read, `placeOfSupplyState`. In the exported files, statuses, kinds and sources are words now
  ("Partially delivered"); a program that reads these files by such a name has to follow. No migration.
- **Tests**: 626 server tests and 95 browser tests pass, one browser test is left out because it needs a mail server. New are `CompanyClockTests`, `CompanyDayTests`,
  `WordingTests` and `everyday-use.spec.ts`; extended are above all `DocumentWriterTests`, `ApprovalChainTests` and `MisTests`. The new browser tests, and the test
  with files made at the same moment, fail on the version before.
- **Rollback**: deploy the previous version; nothing is stored differently, except that the text of postings made meanwhile says "Bank transfer" instead of
  "BankTransfer".
- **On the VPS since 2027-01-02** (pull request #47, merge commit `a748f00` on main, 07:43 UTC; all checks passed before and after the merge). The site went on
  during the 15 minutes of building; no migration. The API was healthy 12 seconds after it was replaced, the web server answered 8 seconds after its turn. Seen
  from outside: the page files of the live site hold the text that is shown while the server does not answer; nobody signed in to the live site for this.
- **Room on the server**: 34 GB of 48 GB were free after this deployment, against 9.4 GB on 29 December. The room was made on the server, not by a deployment. The
  database and the backup service had been started again about three hours before it, as after a restart of the server or of Docker; the site was up by itself.
- **A test that could fail by chance**: the test of the copies outside the server writes one letter into an encrypted copy and expects that it does not open any
  more. In one run of 256 that letter was there already and nothing had changed, which stopped the checks of this pull request once. The byte is turned over
  now, which always changes it. The scripts for the copies were right.

### EHS — Environment, health and safety (Implemented; optional module, approved 2026-12-20)
- Optional module **EHS** (module switch, on by default, refused by the API with `module.disabled` when switched off). Routes under `/companies/{id}/ehs/...`.
- **Permissions**: `ehs.view` (includes injury details, so it is *not* given to the Viewer role), `ehs.manage`, `ehs.approve`. New template roles **EHS officer** (view, manage) and **EHS manager** (view, manage, approve) for new companies; existing companies' Administrator role gets all three in the migration, other roles are assigned by the company.
- **Incidents** (`ehs/incidents`): injury, near miss, property damage, environmental, fire, other; severity; time, location, employee and equipment involved; injury nature, body part, lost time and lost days (injuries only); reportable flag and authority reference. Numbered `INC…` when reported (Idempotency-Key supported). Investigation records the root cause (Reported → UnderInvestigation). Closing (`ehs.approve`) needs the root cause, every action done or cancelled, a note when no action was completed, and the authority reference when reportable. Cancelling (logged in error) cancels its open actions and is refused once an action was carried out.
- **EHS actions** (`ehs/actions`): one tracker for actions raised from incidents, failed inspection lines and environmental exceedances — owner, due date (not in the past), overdue flag; done with an outcome or cancelled with a reason.
- **Permits to work** (`ehs/permits`): hot work, confined space, work at height, electrical, excavation, general; location, equipment or maintenance work order (same branch, not finished), work, hazards and precautions (required except for general work), workers, validity window. Draft → Requested (numbered `PTW…`) → Approved by an `ehs.approve` holder **who is not the requester** (also a database check) → Closed with a note that the area is safe; or Rejected / Cancelled (not after the window has started). Two approved permits of the same kind may not overlap on the same equipment (`permit.overlap`; approvals on one equipment are serialised). An approved permit shows as Pending, Active or Expired. The system records the permit; it does not isolate anything.
- **Safety inspections** (`ehs/checklists`, `ehs/inspections`): reusable checklists; an inspection (`SIN…`) copies the checklist's lines, records Pass / Fail / N/A with remarks, and on completion needs a result on every line and a remark on every failure, raising one action per failed line. Score = passed ÷ (passed + failed).
- **Environmental monitoring** (`ehs/parameters`, `ehs/readings`): parameters with category, unit and optional lower / upper limits; readings are **entered by hand** (labelled "Manual entry"; nothing is read from sensors or simulated), checked against the limits in force at entry and keep those limits. Readings are immutable — corrected by cancelling (not while an open action exists); an exceedance can raise one action.
- **Summary** (`ehs/summary?from&to&branchId&hoursWorked`): incidents by type and severity, injuries, lost-time injuries, lost days, near misses, reportable, open incidents, open and overdue actions, permits approved / active now / expired but not closed, inspections and average score, readings and exceedances (and those without an action). LTIFR (lost-time injuries × 1,000,000 ÷ hours) and severity rate (lost days × 1,000,000 ÷ hours) only when the hours worked are supplied — never estimated.
- **Database**: nine `ehs_*` tables with check constraints (lost days only for lost-time injuries, closed incidents have a root cause, approved permits have a different approver, readings' exceeded flag matches their limits). Guard triggers: EHS records are never deleted; closed / cancelled incidents, finished actions, closed / rejected / cancelled permits, completed / cancelled inspections and their lines are final; a reading may only be cancelled or linked to an action.
- **UI**: new module **Environment, Health & Safety** — EHS overview, Incidents (report, investigate, actions, close / cancel), EHS actions, Permits to work, Safety inspections (with checklists), Environmental monitoring. Not built (listed as planned): PPE issue register, sensor-based readings. (HIRA and safety training were added in Ph3-B.)
- **Migration** `20261220132622_EhsModule`: tables, indexes, guards and the Administrator grants. Rollback: `Down` removes the grants, triggers, functions and tables (EHS data would be lost, so take the pre-deploy backup first — the deploy workflow does). Verified up → down → up on a scratch database; no pending model changes.
- **Tests**: `EhsTests` (incident permissions, validation, idempotent report, investigation, action rules, closing rules and database guards; cancel and close-with-note; permit precautions and window, self-approval refused, overlap refused, reject, close, guard; inspection completion rules, actions from failed lines, line guard; reading limits, exceedance action, cancel rule, immutability, limits kept after a change; summary counts and LTIFR / severity rate; module switch); E2E `ehs.spec.ts`.

### P2.1–P2.6 verification (run on 2026-12-20, local)
- Backend: 412 integration tests, all passed (new: `CashBookTests`, `PaymentProposalTests`, `DunningTests`, `PoAmendmentTests`, `PickPackTests`, `BackflushMrpTests`).
- `dotnet build -warnaserror`: clean (a nullability warning in the payment-proposal service failed CI from P2.2 on; fixed).
- Playwright: 58 passed, 1 skipped (SMTP), including the new `cash-book`, `payment-proposal`, `dunning`, `po-amendment`, `pick-pack` and `backflush-mrp` specs.
- Migrations `P2PaymentProposals`, `P2Dunning`, `P2PoAmendments`, `P2PickPack`, `P2Backflush`: each verified up → down → up on a scratch database, with no pending model changes.
- `tsc` and `next lint`: clean.

### G1–G2 verification (run on 2026-12-20, local)
- Backend: 397 tests. All passed after the system-health test stopped pinning the newest migration's name; it now checks the id format.
- Playwright: 48 passed, 1 skipped (SMTP).

### G3–G6 verification (run on 2026-12-20, local)
- Backend: 401 integration tests, all passed (new: `SupplierBankTests`, `SupplierAdvanceTests`, `MaintenanceSparesTests`, `ProductionHoldTests`).
- Playwright: 52 passed, 1 skipped (SMTP), including the new `supplier-bank`, `supplier-advance`, `maintenance-spares` and `production-hold` specs.
- Migrations `G3SupplierBank`, `G4SupplierAdvances`, `G5MaintenanceSpares`, `G6ProductionHold`: each verified up → down → up on a scratch database, with no pending model changes.
- `tsc` and `next lint`: clean.
