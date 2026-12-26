# Vornlo ERP: menu hierarchy audit and gap analysis

| | |
|---|---|
| Audit date | 2026-12-19 / 20 (IST night) |
| Code inspected | `main` at `0b1112e` (branch `claude/rajex-erp-master-build-rptgd1` fast-forwarded to it) |
| Method | Read-only inspection of the repository: the menu config, the page tree, controllers, services, domain models, migrations and tests |
| Live site | Not reachable from the audit session (see section 11) |

> **Update log.** This audit records the state at `0b1112e`. Gaps closed since then are listed in `docs/ENTERPRISE_UPGRADE.md`, section 11. So far:
> - G1: the deploy now waits for API health.
> - G2: quality stock: hold, block, release. This closes the P1 items "Quality hold and quarantine", "Usage decision → stock" and "Rejected material".
> - G3: supplier bank accounts (masked, `suppliers.bank`, second-person approval, audited). This closes P1-b "Vendor bank details".
> - G4: supplier advance adjustment. **Correction to this audit:** it said every supplier payment must be allocated to invoices. That was wrong: a payment could already be posted with no or partial allocation, and the rest stayed on the supplier as an advance (see `SupplierPaymentService.PostCoreAsync`). The real gap was that such an advance could not be matched to a bill that arrived later. G4 adds that (adjust, reverse with reason), which closes P1-c except TDS on advances (see below).
> - G5: maintenance spares. Stock issues (and returns) can be linked to a maintenance work order; the order shows the spares cost from the posted documents and cannot be cancelled while spares are booked to it. This closes P1-d, except a cost-centre dimension on the journal (the user still picks the debit ledger).
> - G6: production orders can be put on hold (with a reason), resumed and rescheduled (with a reason, audited). A held order cannot issue materials, record shop-floor confirmations or complete, enforced by the API.
> - P2.1: cash and bank book report (day-wise receipts, payments, running balance, particulars, negative-cash warning, export).
> - P2.2: payment proposal (due list → proposal → one approval → execution into one posted payment per supplier, exactly once).
> - P2.3: dunning (escalating reminders with a printable letter, interval and promise-to-pay holds) and a collection follow-up log.
> - P2.4: purchase order amendments (quantities, rates, new lines, date, terms) with maker-checker approval, version numbers, history and database enforcement.
> - P2.5: pick lists (bin-wise, picked in full) and packages for delivery challans, with dispatch blocked until picked and fully packed; Pick lists queue under Sales & Distribution.
> - P2.6: backflush at production completion (components issued for good + scrap) and multi-level MRP with low-level codes, released-order component demand and loop checks on BOMs.
> - P2.7: sales margin report by item, customer or invoice (dispatch cost pro rata, credit notes and returns netted, uncosted revenue separate).
> - P2.8: financial ratios (liquidity, leverage, profitability, efficiency) from the ledger; n/a where a denominator is zero.
> - P2.9: accruals — journal vouchers with an auto-reversal date; due reversals posted from Finance → Accruals by a person with reversal rights.
> - P2.10: asset physical verification — count sheets per branch/location, found/not-found with condition, frozen on completion; no posting.
> - P2.11: PF ECR / ESI return files from approved payroll via company-mapped components; missing UAN/IP listed as exceptions.
> - P2.12: supplier statement reconciliation — bill-number and amount matching, explained difference, manual matching, frozen on completion.
> - P2.13: standard costing — BOM/routing roll-up with cost basis per line, manual standards, release by a second person, purchase price and production variance report.
> - P2.14: account (open-item) reconciliation — clear entries that net to zero on suspense / clearing / advance ledgers, open items with ageing, suggestions, undo.
> - P2.15: requests for quotation — RFQ to several suppliers with printable copies, technical and price scoring, award with reason raising a draft order.
> - P2.16: material reservation — released production orders and maintenance work orders hold branch stock (hard-reservation setting); issues, backflush and dispatch respect it.
> - P2.17: batch genealogy (backward / forward through production from the stock ledger), production yield & WIP with ledger comparison, rejection rate by supplier / item / inspection type.
> - P2.18: maintenance cost to the ledger — outside parts / services and labour of completed work orders booked through a draft journal approved in the normal workflow (spares already post through stock issues).

### How to read the status labels

| Label | Meaning in this report |
|---|---|
| **EXISTING & VERIFIED** | A screen and backend exist, and a test that was actually run on 2026-12-19 exercises the behaviour. That run was 395 backend integration tests (all passed) plus 47 Playwright E2E specs (all passed, 1 skipped). |
| **PARTIAL** | Something is built, but a named part of the baseline item is missing. |
| **UI ONLY** | A screen exists, but no test or backend evidence confirms that it works. |
| **BACKEND ONLY** | The API and service exist, but there is no screen. |
| **MISSING** | Nothing found after searching domain, services, controllers and pages. |
| **BLOCKED / UNVERIFIABLE** | Could not be checked from this session. |
| **OPTIONAL** | Listed as optional in the baseline. It needs business approval and is not counted as a defect. |

"Verified" never means only that a route or table exists. Every verified row names its test evidence.

---

> **Update 2026-12-20:** the menu now follows the user's 17-module numbered design (see `ENTERPRISE_UPGRADE.md`,
> "Numbered module menu and module overviews"). The tree in section 3 below is the earlier grouping, kept as the audit baseline;
> every page in it is still present in the new menu.

## 1. Executive summary

**Size of the product**
- 20 menu modules and 140 menu entries are defined in `frontend/src/lib/modules.ts`.
  - 117 entries link to a screen. Every one of those screens exists as a `page.tsx` file.
  - 23 entries are shown on purpose as **planned**: they have no link and are listed as not built. The menu does not hide gaps; it labels them.
- The page tree holds 178 company-scoped pages. None of them is orphaned (outside the menu).
- The backend has 87 API controllers in 30 files, and 39 integration test files.

**Coverage against the baseline**

| Module | Status |
|---|---|
| Finance, procurement, sales, inventory, tax, HR/payroll | Mostly EXISTING & VERIFIED |
| Production, quality, maintenance | Mostly PARTIAL: the core flows exist, but some links are missing |
| Reports | Broad. There is no report builder |
| Administration | Strong on security, weaker on configuration screens |

**Security**
- All 87 controllers enforce permissions in the backend.
- An automated permission sweep (`PermissionSweepTests.cs`) checks every company endpoint for three things:
  - an anonymous caller gets 401;
  - a caller from another company gets 403/404;
  - a read-only (Viewer) user cannot write.
- No P0 security defect was found.

**Main gaps**

P1 (blocks a core workflow):
1. **The quality usage decision does not change stock status.** Rejected or under-inspection material is not quarantined or blocked; `QualityService` makes no stock calls.
2. **Vendor bank details are missing**: the supplier record has no bank fields. Payments to suppliers cannot carry verified bank data.
3. **Supplier (vendor) advance payments are missing.** Every supplier payment must be allocated to invoices. *(Corrected later: on-account payments existed; adjusting them against later bills was the gap. See the update log.)*
4. **Maintenance work orders do not issue spare parts from stock.** There is only a manually entered `PartsCost`.
5. **Production orders cannot be put on hold or rescheduled.** The status list is Draft → Released → InProgress → Completed / Cancelled.

P2 (important functional gaps):
- PO amendment history
- cash book
- dunning / collection follow-up
- payment due list / payment proposal
- vendor statement reconciliation
- RFQ as its own document
- pick list / packing
- backflush
- financial ratios
- standard cost roll-up
- maintenance-cost-to-GL posting

P3 (enhancements):
- report builder
- recruitment
- employee self-service
- performance appraisals
- API key management
- notification templates

**Not verified (environment)**
- The live website and the production migration state could not be checked from this session.
- After the 19:02 UTC deploy, the API was still in `health: starting`. Migrations were not confirmed (section 11).

## 2. Actual existing module list

From `frontend/src/lib/modules.ts`. "Linked" = has a screen; "Planned" = shown as not built.

| # | Module (as labelled in the app) | Linked menus | Planned (not built) |
|---|---|---|---|
| 1 | EXEC Overview | 3 | 1 |
| 2 | FI/CO Finance & Controlling | 12 | 2 |
| 3 | TAX Tax & Compliance | 4 | 0 |
| 4 | MM Procurement | 11 | 0 |
| 5 | SD Sales & Distribution | 11 | 0 |
| 6 | IM Inventory | 11 | 1 |
| 7 | WM Warehouse | 2 | 4 |
| 8 | PP Production Planning | 5 | 2 |
| 9 | MES Shop Floor | 1 | 1 |
| 10 | QM Quality | 5 | 1 |
| 11 | PM Plant Maintenance | 4 | 2 |
| 12 | SCM Supply Chain | 2 | 2 |
| 13 | HR Human Resources | 8 | 1 |
| 14 | PLM Engineering | 2 | 1 |
| 15 | PS Projects | 2 | 1 |
| 16 | TM Logistics | 3 | 1 |
| 17 | CRM Customer Service | 3 | 1 |
| 18 | AI & Automation | 2 | 2 |
| 19 | RPT Reports | 18 | 0 |
| 20 | ADM Administration | 8 | 0 |

**Root (non-company) pages**
- `/login`, `/forgot-password`, `/reset-password`, `/account` (profile, MFA, sessions), `/companies` (company picker / creation)
- the public landing page `/`

**Global navigation**
- Sidebar driven by `modules.ts`.
- Module launcher (`/c/{id}/modules`).
- Command palette (Ctrl+K / Alt+G, `components/CommandPalette.tsx`).
- Breadcrumbs in the company shell.
- Menu items are filtered by permission and by module switch. The backend also enforces both.

**Mobile**
- A Flutter app (`mobile/`) covers approvals, dashboards and documents.
- It is not part of this menu audit.

## 3. Complete existing menu tree (Report A)

**Path format**
- Module → Menu → Screen (list) → Sub-screens.
- "detail" = the `[id]` record screen, which carries that document's actions: approve, post, cancel, print and so on.
- "new" = the create form.
- Sources are relative to `frontend/src/app/c/[companyId]/`.
- The menu definition lines are in `frontend/src/lib/modules.ts`.

**What the "E2E specs" column means**
- It counts the Playwright specs in `frontend/e2e/` that open the route.
- The "Status" column here is evidence of build only. The verification status per baseline item is in section 4.

#### EXEC Overview

| Menu | Route (/c/{companyId}/…) | Sub-screens | Permission | Source | Status | E2E specs |
|---|---|---|---|---|---|---|
| Dashboard | `dashboard` |  | `any member` | `…/dashboard/page.tsx` | Screen + API, E2E-covered | 20 |
| All modules | `modules` |  | `any member` | `…/modules/page.tsx` | Screen + API, E2E-covered | 1 |
| Notifications | `notifications` |  | `any member` | `…/notifications/page.tsx` | Screen + API, E2E-covered | 1 |
| Production, quality and maintenance KPIs on this dashboard | — |  | — | `modules.ts` | MISSING (listed as planned, no link) | 0 |

#### FI/CO Finance & Controlling

| Menu | Route (/c/{companyId}/…) | Sub-screens | Permission | Source | Status | E2E specs |
|---|---|---|---|---|---|---|
| Journals | `journals` | detail, new | `journal.view` | `…/journals/page.tsx` | Screen + API, E2E-covered | 10 |
| Chart of accounts | `accounts` |  | `accounts.view` | `…/accounts/page.tsx` | Screen + API, E2E-covered | 4 |
| Budgets | `budgets` | detail | `budget.view` | `…/budgets/page.tsx` | Screen + API, E2E-covered | 1 |
| Profit centres | `profit-centres` |  | `accounts.view` | `…/profit-centres/page.tsx` | Screen + API, E2E-covered | 1 |
| Internal orders | `internal-orders` | detail | `accounts.view` | `…/internal-orders/page.tsx` | Screen + API, E2E-covered | 1 |
| Year-end closing | `year-end` |  | `fy.manage|journal.approve` | `…/year-end/page.tsx` | Screen + API, E2E-covered | 1 |
| Bank reconciliation | `bank` | detail | `bank.view` | `…/bank/page.tsx` | Screen + API, E2E-covered | 2 |
| Contra vouchers | `contra-vouchers` | detail, new | `payments.create|payments.approve|bank.view` | `…/contra-vouchers/page.tsx` | Screen + API, E2E-covered | 1 |
| Multi-currency & Forex | `currencies` |  | `company.view` | `…/currencies/page.tsx` | Screen + API, no E2E | 0 |
| Assets | `assets` | detail | `assets.view` | `…/assets/page.tsx` | Screen + API, E2E-covered | 1 |
| Depreciation | `depreciation` |  | `assets.view` | `…/depreciation/page.tsx` | Screen + API, E2E-covered | 1 |
| Asset reports | `reports/assets` |  | `assets.view` | `…/reports/assets/page.tsx` | Screen + API, E2E-covered | 1 |
| Cost allocation cycles | — |  | — | `modules.ts` | MISSING (listed as planned, no link) | 0 |
| Profitability analysis (CO-PA) | — |  | — | `modules.ts` | MISSING (listed as planned, no link) | 0 |

#### TAX Tax & Compliance

| Menu | Route (/c/{companyId}/…) | Sub-screens | Permission | Source | Status | E2E specs |
|---|---|---|---|---|---|---|
| Tax setup | `tax` |  | `tax.view` | `…/tax/page.tsx` | Screen + API, E2E-covered | 1 |
| TDS challans | `tds-challans` | detail, new | `tax.view|tds.deposit` | `…/tds-challans/page.tsx` | Screen + API, E2E-covered | 1 |
| GST & TDS reports | `reports/tax` |  | `tax.view` | `…/reports/tax/page.tsx` | Screen + API, E2E-covered | 1 |
| GST returns & 2B | `reports/gst-compliance` |  | `tax.view` | `…/reports/gst-compliance/page.tsx` | Screen + API, no E2E | 0 |

#### MM Procurement

| Menu | Route (/c/{companyId}/…) | Sub-screens | Permission | Source | Status | E2E specs |
|---|---|---|---|---|---|---|
| Suppliers | `suppliers` |  | `suppliers.view` | `…/suppliers/page.tsx` | Screen + API, E2E-covered | 5 |
| Requisitions | `purchase-requisitions` | detail, new | `purchase.view` | `…/purchase-requisitions/page.tsx` | Screen + API, E2E-covered | 2 |
| Supplier quotations | `supplier-quotations` | detail, compare, new | `purchase.view` | `…/supplier-quotations/page.tsx` | Screen + API, E2E-covered | 1 |
| Purchase contracts | `purchase-contracts` | detail, new | `purchase.view` | `…/purchase-contracts/page.tsx` | Screen + API, E2E-covered | 1 |
| Purchase orders | `purchase-orders` | detail, new | `purchase.view` | `…/purchase-orders/page.tsx` | Screen + API, E2E-covered | 3 |
| Goods receipts | `goods-receipts` | detail, new | `purchase.view` | `…/goods-receipts/page.tsx` | Screen + API, E2E-covered | 1 |
| Supplier invoices | `supplier-invoices` | detail, new | `purchase.view` | `…/supplier-invoices/page.tsx` | Screen + API, E2E-covered | 3 |
| Supplier payments | `supplier-payments` | detail, new | `purchase.view` | `…/supplier-payments/page.tsx` | Screen + API, no E2E | 0 |
| Debit notes & returns | `supplier-debit-notes` | detail, new | `purchase.view` | `…/supplier-debit-notes/page.tsx` | Screen + API, no E2E | 0 |
| Landed cost | `landed-costs` | detail, new | `inventory.view` | `…/landed-costs/page.tsx` | Screen + API, E2E-covered | 1 |
| Supplier evaluation | `reports/supplier-scorecard` |  | `purchase.view` | `…/reports/supplier-scorecard/page.tsx` | Screen + API, no E2E | 0 |

#### SD Sales & Distribution

| Menu | Route (/c/{companyId}/…) | Sub-screens | Permission | Source | Status | E2E specs |
|---|---|---|---|---|---|---|
| Customers | `customers` |  | `customers.view` | `…/customers/page.tsx` | Screen + API, E2E-covered | 7 |
| Price lists | `price-lists` |  | `sales.view|purchase.view` | `…/price-lists/page.tsx` | Screen + API, no E2E | 0 |
| Quotations | `quotations` | detail, new | `sales.view` | `…/quotations/page.tsx` | Screen + API, E2E-covered | 1 |
| Sales contracts | `sales-contracts` | detail, new | `sales.view` | `…/sales-contracts/page.tsx` | Screen + API, E2E-covered | 1 |
| Sales orders | `sales-orders` | detail, new | `sales.view` | `…/sales-orders/page.tsx` | Screen + API, E2E-covered | 3 |
| Deliveries | `deliveries` | detail, new | `sales.view` | `…/deliveries/page.tsx` | Screen + API, E2E-covered | 1 |
| Sales invoices | `sales-invoices` | detail, new | `sales.view` | `…/sales-invoices/page.tsx` | Screen + API, E2E-covered | 1 |
| Receipts | `customer-receipts` | detail, new | `sales.view` | `…/customer-receipts/page.tsx` | Screen + API, E2E-covered | 1 |
| Credit & debit notes | `customer-notes` | detail, new | `sales.view` | `…/customer-notes/page.tsx` | Screen + API, no E2E | 0 |
| Refunds | `customer-refunds` | detail, new | `sales.view` | `…/customer-refunds/page.tsx` | Screen + API, E2E-covered | 1 |
| Retail POS | `pos` |  | `sales.invoice|receipts.create` | `…/pos/page.tsx` | Screen + API, E2E-covered | 1 |

#### IM Inventory

| Menu | Route (/c/{companyId}/…) | Sub-screens | Permission | Source | Status | E2E specs |
|---|---|---|---|---|---|---|
| Items & warehouses | `items` |  | `inventory.view` | `…/items/page.tsx` | Screen + API, E2E-covered | 6 |
| Stock adjustments | `stock-adjustments` | detail, new | `inventory.view` | `…/stock-adjustments/page.tsx` | Screen + API, E2E-covered | 4 |
| Cycle counting | `cycle-counts` | detail | `inventory.view` | `…/cycle-counts/page.tsx` | Screen + API, E2E-covered | 1 |
| Stock transfers | `stock-transfers` | detail, new | `inventory.view` | `…/stock-transfers/page.tsx` | Screen + API, E2E-covered | 2 |
| Stock valuation | `inventory/stock-summary` |  | `inventory.view` | `…/inventory/stock-summary/page.tsx` | Screen + API, E2E-covered | 1 |
| Movement ledger | `inventory/movements` |  | `inventory.view` | `…/inventory/movements/page.tsx` | Screen + API, E2E-covered | 1 |
| Availability | `inventory/availability` |  | `inventory.view` | `…/inventory/availability/page.tsx` | Screen + API, E2E-covered | 3 |
| Slow-moving stock | `inventory/slow-moving` |  | `inventory.view` | `…/inventory/slow-moving/page.tsx` | Screen + API, no E2E | 0 |
| Batch expiry | `inventory/batch-expiry` |  | `inventory.view` | `…/inventory/batch-expiry/page.tsx` | Screen + API, no E2E | 0 |
| Serial numbers | `inventory/serials` |  | `inventory.view` | `…/inventory/serials/page.tsx` | Screen + API, E2E-covered | 1 |
| Safety stock & reorder points | `supply-chain` |  | `inventory.view` | `…/supply-chain/page.tsx` | Screen + API, E2E-covered | 1 |
| Cycle counting of batch and serial items | — |  | — | `modules.ts` | MISSING (listed as planned, no link) | 0 |

#### WM Warehouse

| Menu | Route (/c/{companyId}/…) | Sub-screens | Permission | Source | Status | E2E specs |
|---|---|---|---|---|---|---|
| Warehouse bins | `warehouse-bins` |  | `inventory.view` | `…/warehouse-bins/page.tsx` | Screen + API, no E2E | 0 |
| Goods in transit | `inventory/in-transit` |  | `inventory.view` | `…/inventory/in-transit/page.tsx` | Screen + API, E2E-covered | 1 |
| Inbound putaway tasks | — |  | — | `modules.ts` | MISSING (listed as planned, no link) | 0 |
| Picking and packing | — |  | — | `modules.ts` | MISSING (listed as planned, no link) | 0 |
| Handling units | — |  | — | `modules.ts` | MISSING (listed as planned, no link) | 0 |
| Warehouse performance dashboard | — |  | — | `modules.ts` | MISSING (listed as planned, no link) | 0 |

#### PP Production Planning

| Menu | Route (/c/{companyId}/…) | Sub-screens | Permission | Source | Status | E2E specs |
|---|---|---|---|---|---|---|
| Bills of materials | `boms` | detail | `inventory.view` | `…/boms/page.tsx` | Screen + API, E2E-covered | 2 |
| MRP planning | `mrp` |  | `inventory.view` | `…/mrp/page.tsx` | Screen + API, no E2E | 0 |
| Production orders | `production-orders` | detail, new | `inventory.view` | `…/production-orders/page.tsx` | Screen + API, E2E-covered | 1 |
| Job work & ITC-04 | `job-work` |  | `inventory.view` | `…/job-work/page.tsx` | Screen + API, no E2E | 0 |
| Work centres | `work-centres` |  | `inventory.view` | `…/work-centres/page.tsx` | Screen + API, E2E-covered | 1 |
| Capacity planning | — |  | — | `modules.ts` | MISSING (listed as planned, no link) | 0 |
| Production scheduling | — |  | — | `modules.ts` | MISSING (listed as planned, no link) | 0 |

#### MES Shop Floor (MES)

| Menu | Route (/c/{companyId}/…) | Sub-screens | Permission | Source | Status | E2E specs |
|---|---|---|---|---|---|---|
| Shop-floor dashboard | `shop-floor` |  | `inventory.view` | `…/shop-floor/page.tsx` | Screen + API, E2E-covered | 1 |
| Machine data integration | — |  | — | `modules.ts` | MISSING (listed as planned, no link) | 0 |

#### QM Quality

| Menu | Route (/c/{companyId}/…) | Sub-screens | Permission | Source | Status | E2E specs |
|---|---|---|---|---|---|---|
| Quality overview | `quality` |  | `quality.view` | `…/quality/page.tsx` | Screen + API, E2E-covered | 1 |
| Inspection lots | `inspection-lots` | detail | `quality.view` | `…/inspection-lots/page.tsx` | Screen + API, E2E-covered | 2 |
| Inspection plans | `inspection-plans` |  | `quality.view` | `…/inspection-plans/page.tsx` | Screen + API, E2E-covered | 1 |
| Non-conformances & CAPA | `ncrs` | detail | `quality.view` | `…/ncrs/page.tsx` | Screen + API, no E2E | 0 |
| Gauges & calibration | `gauges` |  | `quality.view` | `…/gauges/page.tsx` | Screen + API, E2E-covered | 1 |
| Sampling plans (AQL tables) | — |  | — | `modules.ts` | MISSING (listed as planned, no link) | 0 |

#### PM Plant Maintenance

| Menu | Route (/c/{companyId}/…) | Sub-screens | Permission | Source | Status | E2E specs |
|---|---|---|---|---|---|---|
| Maintenance overview | `maintenance` |  | `maintenance.view` | `…/maintenance/page.tsx` | Screen + API, E2E-covered | 1 |
| Equipment | `equipment` |  | `maintenance.view` | `…/equipment/page.tsx` | Screen + API, E2E-covered | 2 |
| Maintenance plans | `maintenance-plans` |  | `maintenance.view` | `…/maintenance-plans/page.tsx` | Screen + API, E2E-covered | 1 |
| Maintenance work orders | `maintenance-orders` | detail | `maintenance.view` | `…/maintenance-orders/page.tsx` | Screen + API, E2E-covered | 1 |
| Spare-parts reservation against work orders | `maintenance-orders` | detail panel | `maintenance.manage` | `components/MaterialReservations.tsx` | IMPLEMENTED (P2.16), E2E-covered | 2 |
| Counter-based (running hours) maintenance | — |  | — | `modules.ts` | MISSING (listed as planned, no link) | 0 |

#### SCM Supply Chain

| Menu | Route (/c/{companyId}/…) | Sub-screens | Permission | Source | Status | E2E specs |
|---|---|---|---|---|---|---|
| Demand planning | `supply-chain` |  | `inventory.view` | `…/supply-chain/page.tsx` | Screen + API, E2E-covered | 1 |
| Lead-time monitoring | `lead-times` |  | `purchase.view` | `…/lead-times/page.tsx` | Screen + API, no E2E | 0 |
| Supplier collaboration portal | — |  | — | `modules.ts` | MISSING (listed as planned, no link) | 0 |
| Sales and operations planning | — |  | — | `modules.ts` | MISSING (listed as planned, no link) | 0 |

#### HR Human Resources

| Menu | Route (/c/{companyId}/…) | Sub-screens | Permission | Source | Status | E2E specs |
|---|---|---|---|---|---|---|
| Employees | `employees` | detail | `hr.view` | `…/employees/page.tsx` | Screen + API, E2E-covered | 3 |
| Leave & attendance | `attendance` |  | `hr.view` | `…/attendance/page.tsx` | Screen + API, E2E-covered | 2 |
| Payroll | `payroll` | detail | `payroll.view` | `…/payroll/page.tsx` | Screen + API, E2E-covered | 3 |
| Provisions | `provisions` | detail | `payroll.view` | `…/provisions/page.tsx` | Screen + API, E2E-covered | 1 |
| Full & final | `final-settlements` | detail | `payroll.view` | `…/final-settlements/page.tsx` | Screen + API, E2E-covered | 1 |
| Shifts & roster | `shifts` |  | `hr.view` | `…/shifts/page.tsx` | Screen + API, E2E-covered | 1 |
| Timesheets | `timesheets` |  | `hr.view` | `…/timesheets/page.tsx` | Screen + API, E2E-covered | 1 |
| Training | `training` |  | `hr.view` | `…/training/page.tsx` | Screen + API, E2E-covered | 1 |
| Performance appraisals | — |  | — | `modules.ts` | MISSING (listed as planned, no link) | 0 |

#### PLM Engineering (PLM)

| Menu | Route (/c/{companyId}/…) | Sub-screens | Permission | Source | Status | E2E specs |
|---|---|---|---|---|---|---|
| Engineering changes | `engineering-changes` | detail | `inventory.view` | `…/engineering-changes/page.tsx` | Screen + API, E2E-covered | 1 |
| BOM versions | `boms` | detail | `inventory.view` | `…/boms/page.tsx` | Screen + API, E2E-covered | 2 |
| Document and drawing management | — |  | — | `modules.ts` | MISSING (listed as planned, no link) | 0 |

#### PS Projects

| Menu | Route (/c/{companyId}/…) | Sub-screens | Permission | Source | Status | E2E specs |
|---|---|---|---|---|---|---|
| Projects & costing | `projects` | detail | `reports.view` | `…/projects/page.tsx` | Screen + API, E2E-covered | 2 |
| Project timesheets | `timesheets` |  | `hr.view` | `…/timesheets/page.tsx` | Screen + API, E2E-covered | 1 |
| Resource capacity planning | — |  | — | `modules.ts` | MISSING (listed as planned, no link) | 0 |

#### TM Logistics

| Menu | Route (/c/{companyId}/…) | Sub-screens | Permission | Source | Status | E2E specs |
|---|---|---|---|---|---|---|
| Shipments & POD | `shipments` | detail | `sales.view` | `…/shipments/page.tsx` | Screen + API, E2E-covered | 2 |
| Carriers | `carriers` |  | `sales.view` | `…/carriers/page.tsx` | Screen + API, E2E-covered | 1 |
| Carrier performance | `transport-report` |  | `sales.view` | `…/transport-report/page.tsx` | Screen + API, E2E-covered | 1 |
| Route planning and load optimisation | — |  | — | `modules.ts` | MISSING (listed as planned, no link) | 0 |

#### CRM Customer Service

| Menu | Route (/c/{companyId}/…) | Sub-screens | Permission | Source | Status | E2E specs |
|---|---|---|---|---|---|---|
| CRM leads | `crm` |  | `sales.view` | `…/crm/page.tsx` | Screen + API, E2E-covered | 1 |
| Service & AMC | `service-tickets` |  | `sales.view` | `…/service-tickets/page.tsx` | Screen + API, E2E-covered | 1 |
| Service contracts | `service-contracts` | detail | `sales.view` | `…/service-contracts/page.tsx` | Screen + API, E2E-covered | 1 |
| Field technician scheduling | — |  | — | `modules.ts` | MISSING (listed as planned, no link) | 0 |

#### AI AI & Automation

| Menu | Route (/c/{companyId}/…) | Sub-screens | Permission | Source | Status | E2E specs |
|---|---|---|---|---|---|---|
| Business assistant | `assistant` |  | `company.view` | `…/assistant/page.tsx` | Screen + API, E2E-covered | 1 |
| Demand forecasting | `supply-chain` |  | `inventory.view` | `…/supply-chain/page.tsx` | Screen + API, E2E-covered | 1 |
| Invoice and document extraction | — |  | — | `modules.ts` | MISSING (listed as planned, no link) | 0 |
| Free-form questions via a language model | — |  | — | `modules.ts` | MISSING (listed as planned, no link) | 0 |

#### RPT Reports

| Menu | Route (/c/{companyId}/…) | Sub-screens | Permission | Source | Status | E2E specs |
|---|---|---|---|---|---|---|
| Trial balance | `reports/trial-balance` |  | `reports.view` | `…/reports/trial-balance/page.tsx` | Screen + API, E2E-covered | 5 |
| General ledger | `reports/ledger` |  | `reports.view` | `…/reports/ledger/page.tsx` | Screen + API, E2E-covered | 2 |
| Profit & loss | `reports/profit-and-loss` |  | `reports.view` | `…/reports/profit-and-loss/page.tsx` | Screen + API, E2E-covered | 1 |
| Balance sheet | `reports/balance-sheet` |  | `reports.view` | `…/reports/balance-sheet/page.tsx` | Screen + API, E2E-covered | 1 |
| Cash flow | `reports/cash-flow` |  | `reports.view` | `…/reports/cash-flow/page.tsx` | Screen + API, E2E-covered | 1 |
| Cost centre P&L | `reports/cost-centres` |  | `reports.view` | `…/reports/cost-centres/page.tsx` | Screen + API, no E2E | 0 |
| Profit centre P&L | `reports/profit-centres` |  | `reports.view` | `…/reports/profit-centres/page.tsx` | Screen + API, E2E-covered | 1 |
| Group consolidation | `reports/consolidation` |  | `reports.view` | `…/reports/consolidation/page.tsx` | Screen + API, E2E-covered | 1 |
| Budget vs actual | `reports/budget-vs-actual` |  | `budget.view` | `…/reports/budget-vs-actual/page.tsx` | Screen + API, E2E-covered | 1 |
| Payables aging | `reports/supplier-aging` |  | `purchase.view` | `…/reports/supplier-aging/page.tsx` | Screen + API, E2E-covered | 2 |
| Supplier ledger | `reports/supplier-ledger` |  | `purchase.view` | `…/reports/supplier-ledger/page.tsx` | Screen + API, E2E-covered | 2 |
| Received not invoiced | `reports/grni` |  | `purchase.view` | `…/reports/grni/page.tsx` | Screen + API, E2E-covered | 1 |
| PO variance | `reports/po-variance` |  | `purchase.view` | `…/reports/po-variance/page.tsx` | Screen + API, E2E-covered | 1 |
| Receivables aging | `reports/customer-aging` |  | `sales.view` | `…/reports/customer-aging/page.tsx` | Screen + API, E2E-covered | 2 |
| Customer ledger | `reports/customer-ledger` |  | `sales.view` | `…/reports/customer-ledger/page.tsx` | Screen + API, E2E-covered | 2 |
| Sales register | `reports/sales-register` |  | `sales.view` | `…/reports/sales-register/page.tsx` | Screen + API, E2E-covered | 1 |
| Pending orders | `reports/pending-orders` |  | `sales.view` | `…/reports/pending-orders/page.tsx` | Screen + API, E2E-covered | 1 |
| Overdue interest | `reports/interest-calculation` |  | `sales.view` | `…/reports/interest-calculation/page.tsx` | Screen + API, no E2E | 0 |

#### ADM Administration

| Menu | Route (/c/{companyId}/…) | Sub-screens | Permission | Source | Status | E2E specs |
|---|---|---|---|---|---|---|
| Company setup | `settings` |  | `company.view` | `…/settings/page.tsx` | Screen + API, E2E-covered | 7 |
| Approval workflows | `workflows` |  | `company.view` | `…/workflows/page.tsx` | Screen + API + E2E (`approval-chain.spec.ts`) | 1 |
| Bulk CSV import | `import` |  | `items.manage|customers.manage|suppliers.manage|accounts.manage` | `…/import/page.tsx` | Screen + API, no E2E | 0 |
| Tally import & export | `tally-xml` |  | `reports.view|items.manage|customers.manage` | `…/tally-xml/page.tsx` | Screen + API, E2E-covered | 1 |
| Users & roles | `users` |  | `users.view` | `…/users/page.tsx` | Screen + API, E2E-covered | 5 |
| Audit log | `audit` |  | `audit.view` | `…/audit/page.tsx` | Screen + API, no E2E | 0 |
| Module switches | `module-switches` |  | `company.view` | `…/module-switches/page.tsx` | Screen + API, E2E-covered | 1 |
| System health | `system-health` |  | `company.manage` | `…/system-health/page.tsx` | Screen + API, E2E-covered | 1 |


## 4. Proposed vs existing gap matrix (Reports B and C)

**Column meanings**

| Column | Meaning |
|---|---|
| Evidence | FE = screen; API = controller/service; DB = entity/table; T = integration test file in `backend/tests/Rajex.Tests/Integration/`; E2E = Playwright spec. |
| Core/Opt | Every row is core unless it says otherwise. |
| Depends on | Listed only where it matters. |

### Module 01: Executive dashboard

| Baseline menu | Existing path / label | Status | Evidence | Missing / required work | Priority |
|---|---|---|---|---|---|
| Business overview | Overview → Dashboard | EXISTING & VERIFIED | FE `dashboard/page.tsx`; API `MisService` (executive dashboard); T `MisTests`; E2E many specs | — | — |
| Manufacturing overview | MES → Shop-floor dashboard | PARTIAL | FE `shop-floor`; E2E enterprise-p4 | Not on the main dashboard, which the menu itself marks as planned | P3 |
| Inventory overview | Dashboard tiles + Inventory → Stock valuation | EXISTING & VERIFIED | `MisService`, `inventory/stock-summary`; E2E p9-inventory | — | — |
| Sales overview | Dashboard tiles | EXISTING & VERIFIED | `MisService`; T `MisTests` | — | — |
| Procurement overview | Dashboard tiles | EXISTING & VERIFIED | `MisService`; T `MisTests` | — | — |
| Alerts & approvals | Overview → Notifications; approval inbox | EXISTING & VERIFIED | `ApprovalInboxService`, `NotificationWorker`; E2E notifications.spec | — | — |
| KPI dashboards | Dashboard + quality/maintenance overviews | PARTIAL | `quality`, `maintenance` overview pages | No configurable KPI dashboards | P3 |

### Module 02: Finance & accounting

**General ledger**

| Baseline menu | Existing path / label | Status | Evidence | Missing / required work | Priority |
|---|---|---|---|---|---|
| Chart of accounts | FI/CO → Chart of accounts | EXISTING & VERIFIED | FE `accounts`; DB `Accounts`; E2E accounting.spec | — | — |
| Journals: approval, posting, reversal | FI/CO → Journals | EXISTING & VERIFIED | `JournalService`; DB guard triggers (`ledger_integrity`); T `JournalWorkflowTests`; E2E accounting.spec | — | — |
| GL, trial balance | RPT → General ledger, Trial balance | EXISTING & VERIFIED | `ReportsController`; E2E accounting, p9-accounting | — | — |
| Account reconciliation | Finance → Account reconciliation | IMPLEMENTED (P2.14) | Bank, GRNI and GST reconciliation, plus open-item clearing of balance-sheet ledgers | — | P2 |
| Financial period management | Administration → Company setup (periods) | EXISTING & VERIFIED | Close/reopen endpoints (`CompaniesController.cs:110,113`); T `EnterpriseP3Tests`, `YearEndTests` | — | — |

**Accounts payable**

| Baseline menu | Existing path / label | Status | Evidence | Missing / required work | Priority |
|---|---|---|---|---|---|
| Vendor master | MM → Suppliers | EXISTING & VERIFIED | E2E purchasing.spec | — | — |
| **Vendor bank details** | — | **MISSING** | `Supplier` entity has no bank fields | Bank account / IFSC with masked display, permission-gated view, change audit and second-person approval of changes | **P1** |
| Supplier invoices | MM → Supplier invoices | EXISTING & VERIFIED | T `P9AccountingTests`; E2E purchasing | — | — |
| PO/GRN/invoice matching | Supplier invoice detail (match exceptions) | EXISTING & VERIFIED | `Company.PurchasePriceTolerancePercent`, three-way match; T `EnterpriseP3Tests` | — | — |
| Invoice verification and approval | Supplier invoice detail | EXISTING & VERIFIED | Maker-checker approval | — | — |
| Payment due list / proposals | — | **MISSING** | No due-list or proposal entity | Due list by due date, and a proposal → approve → batch payment flow | P2 |
| Outgoing payments and history | MM → Supplier payments | EXISTING & VERIFIED | T `P9AccountingTests`, `TdsTests` | No E2E | — |
| **Vendor advances** | — | **MISSING** | `SupplierPaymentService` requires invoice allocations | Advance (on-account) payment to a supplier advance account, with later adjustment against invoices | **P1** |
| Credit/debit notes | MM → Debit notes & returns | EXISTING & VERIFIED | T `P9AccountingTests` | No E2E | — |
| Vendor open items / ledger | RPT → Supplier ledger, Payables aging | EXISTING & VERIFIED | E2E purchasing, p9-accounting | — | — |
| Vendor reconciliation | — | MISSING | No vendor balance-confirmation statement | Statement / balance confirmation | P2 |
| GR/IR clearing | RPT → Received not invoiced | EXISTING & VERIFIED | Account 2160 `GrniClearing`, ledger vs report difference | — | — |
| GST/TDS processing | TAX menus | EXISTING & VERIFIED | T `TdsTests`, `TaxReportTests`; E2E tax.spec | — | — |
| AP aging and AP–GL reconciliation | RPT → Payables aging | EXISTING & VERIFIED | The aging report shows `LedgerBalance` | — | — |
| AP period closing | Period close (company-wide) | PARTIAL | Periods close all modules together | No sub-ledger-specific close (AP open, GL closed) | P3 |

**Accounts receivable**

| Baseline menu | Existing path / label | Status | Evidence | Missing / required work | Priority |
|---|---|---|---|---|---|
| Customer master | SD → Customers | EXISTING & VERIFIED | E2E sales.spec | — | — |
| Customer invoices | SD → Sales invoices | EXISTING & VERIFIED | E2E sales.spec | — | — |
| Receipts and allocation | SD → Receipts | EXISTING & VERIFIED | E2E sales.spec | — | — |
| Customer advances | Receipts (unapplied) + Refunds | EXISTING & VERIFIED | Unapplied receipts; T sales tests | — | — |
| Credit/debit notes | SD → Credit & debit notes | EXISTING & VERIFIED | T `InventoryTests`, `TaxReportTests` | No E2E | — |
| Customer ledger and open items | RPT → Customer ledger | EXISTING & VERIFIED | E2E sales | — | — |
| **Collection follow-up** | RPT → Overdue interest only | **MISSING** | No dunning / follow-up log | Dunning levels, reminder letters and a follow-up log | P2 |
| AR aging and AR–GL reconciliation | RPT → Receivables aging | EXISTING & VERIFIED | Shows `LedgerBalance` | — | — |

**Bank accounting**

| Baseline menu | Existing path / label | Status | Evidence | Missing / required work | Priority |
|---|---|---|---|---|---|
| Bank master and accounts | Company setup / bank | EXISTING & VERIFIED | E2E bank.spec | — | — |
| **Cash book** | — | **MISSING** | GL on the cash account only | Cash-book report (day-wise, running balance) | P2 |
| Receipts and payments | Receipts, supplier payments, contra vouchers | EXISTING & VERIFIED | E2E bank, sales | — | — |
| Bank statement import | Bank reconciliation | EXISTING & VERIFIED | `BankReconciliationService.ImportAsync` (CSV mapping); E2E bank.spec | — | — |
| Bank reconciliation / unmatched | Bank reconciliation | EXISTING & VERIFIED | `UnmatchedStatementLines` / `UnmatchedBookLines` | — | — |

**Fixed assets, cost centres and costing**

| Baseline menu | Existing path / label | Status | Evidence | Missing / required work | Priority |
|---|---|---|---|---|---|
| Asset master, acquisition, capitalisation, depreciation | FI/CO → Assets, Depreciation | EXISTING & VERIFIED | T `AssetTests`; E2E hr-assets | — | — |
| Asset transfer / disposal | Asset detail | EXISTING & VERIFIED | `AssetTransactionType`; T `AssetTests` | — | — |
| **Asset physical verification** | — | MISSING | — | Verification run with found / missing / condition | P2 |
| Cost centre master and budget vs actual | Company setup; RPT → Cost centre P&L, Budget vs actual | EXISTING & VERIFIED | E2E budgets.spec | — | — |
| Cost allocation | — | MISSING | Menu lists "Cost allocation cycles" as planned | Allocation cycles | P3 |

**Product costing, budgets, tax and statements**

| Baseline menu | Existing path / label | Status | Evidence | Missing / required work | Priority |
|---|---|---|---|---|---|
| Product costing: standard / actual | Production order costing | IMPLEMENTED (P2.13) | Production orders post actual cost; standard cost roll-up (BOM + routing + overhead), release by a second person, variance report | Labour/overhead absorption postings at standard (standards are benchmarks only) | P2 |
| Budget setup, revision, approval, BvA | FI/CO → Budgets | EXISTING & VERIFIED | T budget tests; E2E budgets.spec | — | — |
| Tax codes, GST, I/O review, TDS, reconciliation | TAX menus, GST returns & 2B | EXISTING & VERIFIED | T `TaxReportTests`, `TdsTests`; E2E tax.spec | GST returns & 2B page has no E2E | — |
| P&L, balance sheet, cash flow, trial balance | RPT menus | EXISTING & VERIFIED | E2E accounting, year-end | — | — |
| Financial ratios | — | MISSING | — | Ratio report (current, quick, D/E, margins) | P2 |
| Period close: AP/AR/bank, GR/IR, lock/unlock | Period close + reports | EXISTING & VERIFIED | `EnterpriseP3Tests`, `YearEndTests` | — | — |
| Inventory–GL reconciliation | Inventory → Stock valuation (reconciliation panel) | EXISTING & VERIFIED | `stock-summary/page.tsx:34-50`, stock vs ledger per account; E2E p9-inventory | — | — |
| Accruals | Payroll provisions; GRNI | PARTIAL | `Provisions`, GRNI | No generic accrual with auto-reversal journal | P2 |

### Module 03: Materials management / procurement

| Baseline menu | Existing path / label | Status | Evidence | Missing / required work | Priority |
|---|---|---|---|---|---|
| Material master | Inventory → Items & warehouses | EXISTING & VERIFIED | E2E inventory | — | — |
| Supplier management and evaluation | Suppliers; Supplier evaluation | EXISTING & VERIFIED | Scorecard; T `EnterpriseP3Tests` | — | — |
| Purchase requisitions | MM → Requisitions | EXISTING & VERIFIED | E2E purchasing | — | — |
| RFQ | Purchasing → Requests for quotation; Supplier quotations (+ compare) | IMPLEMENTED (P2.15) | RFQ document per supplier, technical and commercial weighted evaluation, award to quotation → draft PO | E-mailing RFQs from the system | P2 |
| PO creation, approval, closure | MM → Purchase orders | EXISTING & VERIFIED | Auto-close in `PurchaseOrderService.cs:175`; E2E purchasing | — | — |
| **PO amendment** | — | **MISSING** | An approved PO cannot be revised with history | Amendment with version number, re-approval and a diff | P2 |
| Contracts and rate agreements | MM → Purchase contracts | EXISTING & VERIFIED | E2E enterprise-p3 | — | — |
| GRN: partial / excess / short | MM → Goods receipts | EXISTING & VERIFIED | E2E purchasing | — | — |
| Rejected material | Inspection lots (accepted / rejected quantities) | PARTIAL | Rejected quantity is recorded | **Stock is not moved to a blocked or reject state** (see module 08) | P1 |
| Service procurement and service entry | — | MISSING | PO lines are goods; services can be bought as non-stock items only | Service entry sheet | P3 |
| Supplier returns | Debit notes & returns | EXISTING & VERIFIED | T `P9AccountingTests` | — | — |
| Planning and reorder | MRP, Safety stock & reorder | EXISTING & VERIFIED | MRP: T `Phase10TallySapTests` | MRP page has no E2E | — |
| Procurement reports | PO variance, GRNI, aging, lead times | EXISTING & VERIFIED | E2E purchasing | — | — |

### Module 04: Inventory and warehouse

| Baseline menu | Existing path / label | Status | Evidence | Missing / required work | Priority |
|---|---|---|---|---|---|
| Warehouse / bin master | Items & warehouses; WM → Warehouse bins | EXISTING & VERIFIED | Bins: T `Phase10TallySapTests` | Bins page has no E2E | — |
| Stock overview and valuation | Stock valuation | EXISTING & VERIFIED | E2E p9-inventory | — | — |
| Goods receipt and issue | GRN, deliveries, adjustments | EXISTING & VERIFIED | E2E inventory | — | — |
| Transfers (warehouse / bin / branch) | Stock transfers, Goods in transit | EXISTING & VERIFIED | E2E inventory, p9-inventory | — | — |
| Material reservation | Sales orders; production order and work order "Reserved stock" panels | IMPLEMENTED (P2.16) | `StockReservationService`, `MaterialReservationService`, issue/dispatch guards | Reservation per warehouse or batch (branch level only) | P2 |
| Production issue and return | Production order detail | EXISTING & VERIFIED | `ManufacturingService`; T `Phase10TallySapTests` | — | — |
| Batch / serial tracking | Batch expiry, Serial numbers | EXISTING & VERIFIED | `Item.TrackBatch`; E2E p9-inventory | Planned: cycle count of batch/serial items | P3 |
| **Quality hold and quarantine** | — | **MISSING** | No blocked or quality stock status; `QualityService` has 0 stock calls | Quality-hold stock type, released or rejected by the usage decision | **P1** |
| Physical inventory and cycle counting | Cycle counting | EXISTING & VERIFIED | E2E enterprise-p3 | — | — |
| Adjustment and reconciliation | Stock adjustments | EXISTING & VERIFIED | E2E inventory | — | — |
| Replenishment / reorder | Safety stock & reorder points | EXISTING & VERIFIED | E2E enterprise-p5 | — | — |
| Ledger, aging, reports | Movement ledger, Slow-moving | EXISTING & VERIFIED | E2E inventory | Slow-moving has no E2E | — |

### Module 05: Sales and distribution

| Baseline menu | Existing path / label | Status | Evidence | Missing / required work | Priority |
|---|---|---|---|---|---|
| Customer master | Customers | EXISTING & VERIFIED | E2E sales | — | — |
| Sales enquiry | Sales enquiries | DONE (2026-12-21) | `sales-enquiries` | — | — |
| Quotation | SD → Quotations | EXISTING & VERIFIED | E2E sales | — | — |
| Sales orders: credit check, availability, approval | SD → Sales orders | EXISTING & VERIFIED | `SalesSupport.cs:170` credit limit; Availability page; E2E sales | — | — |
| Order scheduling | Delivery dates on lines | PARTIAL | — | No delivery scheduling board | P3 |
| **Pick list / packing** | — | MISSING | The menu lists "Picking and packing" as planned | Pick list and packing slip before delivery | P2 |
| Dispatch and POD | Deliveries; TM → Shipments & POD | EXISTING & VERIFIED | E2E enterprise-p5 | — | — |
| Billing | Sales invoices, e-invoice | EXISTING & VERIFIED | `EInvoiceService`; E2E tax, sales | — | — |
| Pricing and discounts | Price lists, line discounts | EXISTING & VERIFIED | `SalesSupport`; T sales tests | Price-lists page has no E2E | — |
| Returns / credit notes | Credit & debit notes | EXISTING & VERIFIED | T `InventoryTests` | — | — |
| Register, margin, delivery reports | Sales register, Pending orders | PARTIAL | E2E sales | No margin report per invoice/item | P2 |

### Module 06: Production planning

| Baseline menu | Existing path / label | Status | Evidence | Missing / required work | Priority |
|---|---|---|---|---|---|
| BOM, versions, approval | PP → Bills of materials; PLM → BOM versions / engineering changes | EXISTING & VERIFIED | E2E enterprise-p4, p10-12 | — | — |
| Multi-level BOM | BOM | PARTIAL | `MrpAsync` explodes one level from the finished good | Multi-level explosion for semi-finished goods | P2 |
| Routing and work centres | PP → Work centres | EXISTING & VERIFIED | E2E enterprise-p4 | — | — |
| Demand planning / forecasting | SCM → Demand planning | EXISTING & VERIFIED | `SupplyChainService`; E2E enterprise-p5 | — | — |
| MRP and shortage analysis | PP → MRP planning | EXISTING & VERIFIED | T `Phase10TallySapTests` | No E2E | — |
| Capacity planning, scheduling | — | MISSING | Menu lists both as planned | Finite capacity view / schedule board | P3 |
| Production orders: create, release, close | PP → Production orders | EXISTING & VERIFIED | E2E enterprise-p4 | — | — |
| **Production order hold / reschedule** | — | **MISSING** | `ProductionOrderStatus` has no OnHold | Hold/resume with reason, reschedule dates, audit | P1 |
| Subcontracting | PP → Job work & ITC-04 | EXISTING & VERIFIED | T `Phase12EnterpriseTests` | No E2E | — |

### Module 07: Manufacturing execution

| Baseline menu | Existing path / label | Status | Evidence | Missing / required work | Priority |
|---|---|---|---|---|---|
| Shop-floor dashboard, operation start / complete, confirmation | MES → Shop-floor dashboard | EXISTING & VERIFIED | `ShopFloorService`; E2E enterprise-p4 | — | — |
| Consumption | Production order issue | EXISTING & VERIFIED | `ManufacturingService` | — | — |
| **Backflush** | — | MISSING | — | Auto-consumption on confirmation | P2 |
| Labour / machine time, downtime | Confirmation setup/run/downtime minutes, downtime reasons | EXISTING & VERIFIED | E2E enterprise-p4 | — | — |
| Finished goods receipt, scrap | Production order completion | EXISTING & VERIFIED | `ManufacturingService` scrap | Rework order not separate | P3 |
| Traceability / genealogy | Batch and serial on movements; Production Planning → Batch genealogy | IMPLEMENTED (P2.17) | `ManufacturingReportService.GenealogyAsync` from stock movements | Serial-number genealogy (batches only) | P2 |
| Shift / WIP / yield reports | Shop-floor KPIs; Production Planning → Production yield & WIP | IMPLEMENTED (P2.17) | Yield / plan attainment / cost per unit; WIP vs ledger | Shift-wise report; WIP as of a past date | P2 |
| Machine data integration | — | MISSING (planned) | — | Must not be simulated as real (rule from master prompt) | P3 |

### Module 08: Quality management

| Baseline menu | Existing path / label | Status | Evidence | Missing / required work | Priority |
|---|---|---|---|---|---|
| Quality master, inspection plans | QM → Inspection plans | EXISTING & VERIFIED | E2E enterprise-p4 | — | — |
| IQC / IPQC / FQC | QM → Inspection lots (origin Incoming / InProcess / Final) | EXISTING & VERIFIED | E2E enterprise-p4 | — | — |
| Sampling (AQL) | — | MISSING (planned) | — | AQL tables | P3 |
| Results and acceptance criteria | Inspection lot detail | EXISTING & VERIFIED | Characteristics with limits | — | — |
| **Usage decision → stock** | Inspection lot decision | **PARTIAL** | Decision is recorded only | Release / reject must move stock out of quality hold | **P1** |
| NCR, root cause, CAPA | QM → Non-conformances & CAPA | EXISTING & VERIFIED | `RootCause` fields; T quality tests | No E2E for the NCR page | — |
| Supplier / customer complaints | Service tickets (customer) | PARTIAL | `service-tickets` | Supplier complaint linked to NCR | P3 |
| Quality / rejection reports | Quality overview; Quality → Rejection rate | IMPLEMENTED (P2.17) | Rejection rate by supplier / item / inspection type with NCR counts | PPM and trend charts | P2 |
| Calibration | QM → Gauges & calibration | EXISTING & VERIFIED | E2E enterprise-p4 | — | — |

### Module 09: Plant maintenance

| Baseline menu | Existing path / label | Status | Evidence | Missing / required work | Priority |
|---|---|---|---|---|---|
| Equipment master | PM → Equipment | EXISTING & VERIFIED | E2E enterprise-p4 | — | — |
| Requests, breakdown, corrective WOs | PM → Maintenance work orders | EXISTING & VERIFIED | E2E enterprise-p4 | — | — |
| Preventive plans | PM → Maintenance plans | EXISTING & VERIFIED | E2E enterprise-p4 | — | — |
| **Spare parts management** | — | **MISSING** | Only a manual `PartsCost` on the order (`Maintenance.cs:62`) | Issue spares from stock against the work order, with a cost-centre journal | **P1** |
| Calibration | QM → Gauges & calibration | EXISTING & VERIFIED | — | — | — |
| Downtime / cost reports, MTBF / MTTR | Maintenance overview | PARTIAL | `MtbfHours`, `MttrHours`, `PartsCost` | Cost is not posted to GL | P2 |
| Counter-based maintenance | — | MISSING (planned) | — | — | P3 |

### Module 10: Human resources

| Baseline menu | Existing path / label | Status | Evidence | Missing / required work | Priority |
|---|---|---|---|---|---|
| Employee master | HR → Employees | EXISTING & VERIFIED | E2E hr-assets | — | — |
| Recruitment / ATS | — | MISSING | — | — | P3 |
| Attendance, shift roster, leave | HR → Leave & attendance, Shifts & roster | EXISTING & VERIFIED | E2E hr-assets, enterprise-p5 | — | — |
| Payroll and payslips, GL posting | HR → Payroll | EXISTING & VERIFIED | Journal IDs on runs; E2E hr-assets | — | — |
| Statutory processing (PF / ESI / TDS) | Salary components, employer contributions; TDS | PARTIAL | `EmployerContributions` and configurable components; employee UAN / ESI numbers | No PF ECR or ESI challan file export | P2 |
| Benefits and reimbursements, advances | Payroll (reimbursements, advances) | EXISTING & VERIFIED | `Payroll.cs` | — | — |
| Training | HR → Training | EXISTING & VERIFIED | E2E enterprise-p5 | — | — |
| Performance | — | MISSING (planned) | — | — | P3 |
| Employee self-service | — | MISSING | Users are not linked to their own employee record | Own payslip, leave and attendance requests | P3 |
| HR reports | Payroll and attendance reports | EXISTING & VERIFIED | E2E p9-reports-hr | — | — |

### Module 11: Reports and analytics

| Baseline menu | Status | Evidence / gap | Priority |
|---|---|---|---|
| Financial, procurement, inventory, sales, HR reports | EXISTING & VERIFIED | 18 RPT menus and module reports; E2E specs | — |
| Production and quality reports | PARTIAL | Overviews only | P2 |
| Report builder | MISSING | — | P3 |
| Export to Excel / PDF / CSV | EXISTING & VERIFIED | `XlsxWriter`, `DocumentPdfService`, CSV; E2E attachments / reports | — |
| KPI dashboards / trends | PARTIAL | MIS dashboard | P3 |

### Module 12: Administration

| Baseline menu | Status | Evidence / gap | Priority |
|---|---|---|---|
| Company, branch (plant), department setup | EXISTING & VERIFIED | Company setup; E2E | — |
| Fiscal year and periods | EXISTING & VERIFIED | `YearEndTests` | — |
| Users, roles, permissions | EXISTING & VERIFIED | Users & roles; `PermissionSweepTests` | — |
| Module / menu / action access | EXISTING & VERIFIED | Module switches (backend 403 `module.disabled`); E2E enterprise-p6 | — |
| SoD | EXISTING & VERIFIED | Second-person approval on journals, payments, payroll | — |
| Workflow / approval configuration | EXISTING & VERIFIED | `WorkflowService`; `ApprovalChainTests`; E2E approval-chain | Chains decide on the documents since 2026-12-25 |
| Master data governance | PARTIAL | Audit on masters | No approval flow for master changes (needed for bank details) — P1 together with vendor bank |
| Document numbering | PARTIAL | `DocumentSequence` per branch, read-only in UI (`settings/page.tsx:110`) | Prefix configuration screen — P3 |
| Notifications and templates | PARTIAL | Notification settings | No editable templates — P3 |
| API / integration management | MISSING | E-invoice settings only | API keys — P3 |
| Audit trail, security events | EXISTING & VERIFIED | Audit log incl. `auth.login`, `login_failed` | No E2E for the audit page |
| Background jobs and error logs | PARTIAL | System health page; `NotificationWorker` | No job / error list — P3 |
| Backup status | PARTIAL | Deploy keeps verified pre-migration dumps | Not shown in the UI — P3 |
| Localisation, currency, units | EXISTING & VERIFIED | Multi-currency & Forex, units | The Forex page has no E2E |

### Optional modules

These are not counted as defects.

| Optional | Present? | Status |
|---|---|---|
| CRM | Leads, service tickets, service contracts | OPTIONAL — built, E2E enterprise-p5 |
| Project management | Projects & costing | OPTIONAL — built, E2E |
| PLM | Engineering changes, BOM versions | OPTIONAL — built, E2E |
| EHS | Incidents, actions, permits to work, safety inspections, environmental monitoring (manual readings) | OPTIONAL — approved and built (2026-12-20), E2E `ehs.spec.ts` |
| Document management | Attachments on documents only | OPTIONAL — needs approval |
| Logistics / transport | Shipments, carriers | OPTIONAL — built, E2E |

## 5. Functional integration findings (Report D)

| Flow | Links | Finding |
|---|---|---|
| PR → RFQ → PO → GRN → invoice → AP → payment | PR→PO ✔, quotation→PO ✔, PO→GRN ✔, GRN→invoice (3-way match) ✔, invoice→AP / GL ✔, payment ✔ | **Verified** by E2E `purchasing.spec` and `P9AccountingTests`. RFQ document and evaluation added in P2.15. |
| SO → planning → production → FG → delivery → invoice → AR | SO→availability/MRP ✔, MRP→production order ✔, production→FG receipt ✔, delivery ✔, invoice ✔, AR ✔ | **Verified** per link (sales.spec, enterprise-p4, Phase10 tests). There is no automatic SO→production order creation; planners act on MRP. That link is partial. |
| BOM → MRP → production order → consumption → WIP → FG | BOM→MRP ✔, order ✔, consumption ✔, FG ✔ | **Partial**: single-level explosion, no WIP valuation account, no backflush. |
| Inventory txn → stock ledger → valuation → GL | ✔ ✔ ✔ | **Verified**: the stock valuation reconciliation panel compares stock value with the inventory ledgers (E2E p9-inventory). |
| Quality inspection → release / reject → inventory status | Inspection ✔, decision ✔, **stock status ✘** | **Missing link**: P1. |
| Maintenance → spare parts → WO → cost | WO ✔, spares ✔ (G5, posted through stock issues), outside cost and labour ✔ (P2.18, approved journal) | **Implemented**; verified by `MaintenanceSparesTests`, `MaintenanceCostTests` and E2E. |
| Payroll → approval → GL | ✔ | **Verified** (E2E hr-assets: approve, post, pay; `JournalIds` on the run). |
| AP / AR sub-ledgers → GL → statements | ✔ | **Verified**: aging reports show the ledger balance and difference. GL immutability is enforced by DB triggers. Retry-safety uses idempotency keys. |

## 6. Security and permission findings (Report E)

| Area | Finding | Status |
|---|---|---|
| Role / permission enforcement | Each company controller carries `[Authorize, CompanyAccess]`, and each action checks `actor.Require(...)`. The frontend hides menus, but the backend is authoritative. | Verified (`PermissionSweepTests`: every endpoint) |
| Unauthorised route / API access | Anonymous → 401. Other company → 403/404. Viewer writes are never 2xx, except 3 own-data endpoints (assistant ask, own notification settings / read-all). | Verified |
| Module switches | A disabled module returns 403 `module.disabled` in the API, not only in the menu. | Verified (`EnterpriseP6Tests`) |
| SoD | Maker-checker on journals, supplier invoices / payments, payroll and stock adjustments. The creator cannot approve their own document where configured. | Verified (workflow tests) |
| Vendor bank data | No vendor bank data is stored, so none is exposed. When the field is added it must be masked, permission-gated, audited and approved by a second person (fraud risk). | Gap — P1 together with the vendor bank feature |
| Employee sensitive data | PAN, UAN, ESI and bank details are returned only in `EmployeePersonalView` with `hr.personal` (HR role). Payroll and Viewer roles do not get them. | Verified by code inspection and HR tests |
| Audit logging | Audit log for documents and masters, plus login success / failure. | Verified (code + tests); the audit page has no E2E |
| Secrets | No secrets in the repository. The deploy uses GitHub secrets. Server details on the System health page are hidden from non-system-admins. | Inspected — no finding |
| Risky production write paths | Deploy runs migrations automatically. A pre-migration `pg_dump` is verified with `pg_restore --list`, and there is a completion-marker check (fixed after the 2026-12-19 incident). **Gap:** the deploy does not wait for API health, so a failed migration would not fail the job. | P2 (deploy hardening — first development item) |

## 7. Missing / partial feature list

**P1: core workflow blockers**
1. Quality hold / quarantine stock, driven by the inspection usage decision.
2. Vendor bank details (masked, approved, audited).
3. Vendor advance payments and their adjustment.
4. Maintenance spare-parts issue from stock to the work order, with cost.
5. Production order hold / resume / reschedule.

**P2: important gaps**
6. Deploy: wait for API health (detects a failed migration).
7. Cash book.
8. Payment due list / payment proposal.
9. Dunning / collection follow-up.
10. Vendor statement / reconciliation.
11. PO amendment with versions.
12. RFQ document with evaluation. — done (P2.15)
13. Pick list / packing.
14. Backflush.
15. Multi-level BOM explosion in MRP.
16. Production / maintenance material reservation. — done (P2.16)
17. Genealogy report. — done (P2.17)
18. Yield / WIP reports. — done (P2.17)
19. Standard cost roll-up and variance. — done (P2.13)
20. Accruals with auto-reversal.
21. Financial ratios.
22. Asset physical verification.
23. Sales margin report.
24. Rejection-rate report. — done (P2.17)
25. Maintenance cost to GL. — done (P2.18)
26. PF ECR / ESI export.
27. Generic GL account reconciliation. — done (P2.14)

**P3: enhancements**
- Report builder
- Recruitment
- ESS
- Appraisals
- Capacity planning / scheduling board
- AQL sampling
- Counter-based PM
- API keys
- Notification templates
- Numbering configuration
- Job / error log screen
- Backup status UI
- Sub-ledger period close
- Service entry sheet
- Enquiry → quotation
- Machine data integration (real data only)

**Planned items already labelled in the app (23)**
- These are listed in Report A under "MISSING (listed as planned, no link)".
- They are honest placeholders without a link, not fake screens.

## 8. Priority-wise recommendations (Report F)

| Priority | Recommendation | Depends on |
|---|---|---|
| P0 | None found. Keep the permission sweep and ledger triggers in CI. | — |
| P1-a | Quality stock status: GRN/production into quality hold when the item needs inspection; the usage decision releases to unrestricted or moves to blocked/return. Stock availability and MRP must exclude held stock. | IM, QM |
| P1-b | Vendor bank details with masked display, `suppliers.bank` permission, change audit and second-person approval before use in payments. | MM, FI |
| P1-c | Vendor advances: on-account payment to an advance account, adjusted against later invoices, with TDS where applicable. | FI, TAX |
| P1-d | Maintenance spare issue: issue stock against the WO (stock movement + journal to maintenance expense / cost centre); `PartsCost` becomes the computed value. | PM, IM, FI |
| P1-e | Production order hold / resume / reschedule with reason and audit. Held orders block confirmations and issues. | PP, MES |
| P2 | In order of business value: deploy health wait, cash book, payment proposal, dunning, PO amendment, pick / pack, backflush, multi-level MRP, reports (margin, rejection, genealogy, ratios), accruals, asset verification, PF/ESI files, standard costing. | various |
| P3 | Optional and enhancement items. Optional modules (EHS, document management) only after approval. EHS approved and built 2026-12-20; document management still awaits approval. | — |

## 9. Acceptance test plan (Report G)

**Status of these tests**
- Every row below is **Not Tested** in this audit.
- They are the acceptance tests for the gap work and for a user acceptance run on the live site.
- Existing automated evidence is cited in section 4. It is not repeated here as a "pass".

| ID | Menu | Role | Preconditions | Steps | Expected result | Evidence required | Actual | Pass/Fail |
|---|---|---|---|---|---|---|---|---|
| AT-01 | Journals | Accountant + Approver | Open period | Create a journal, submit, approve as a second user, post, then reverse | Posted once; the reversal nets to zero; the creator cannot self-approve | Journal numbers, TB before/after | Not Tested | Not Tested |
| AT-02 | Period close | Administrator | Posted entries in the month | Close the period; try to post into it; reopen | Posting is refused while closed | Error message, audit entry | Not Tested | Not Tested |
| AT-03 | P2P flow | Purchaser, Storekeeper, Accountant | Supplier, item | PR → PO → approve → GRN (partial) → invoice (within / outside tolerance) → payment | Match exception above tolerance; GRNI clears; AP aging = ledger | Document chain, GRNI report | Not Tested | Not Tested |
| AT-04 | Vendor bank (new) | Purchaser, Approver | Feature built | Add bank details; view as a Viewer; change; approve | Masked for users without permission; change needs approval; audited | Screens, audit rows | Not Tested | Not Tested |
| AT-05 | Vendor advance (new) | Accountant | Feature built | Pay an advance; book an invoice; adjust | Advance account clears; supplier ledger correct | Ledger, journal | Not Tested | Not Tested |
| AT-06 | O2C flow | Sales, Storekeeper, Accountant | Customer with credit limit | Quotation → SO (over limit is blocked) → delivery → invoice → receipt | Credit block; stock reduced; AR = ledger | Documents, aging | Not Tested | Not Tested |
| AT-07 | Quality hold (new) | QC inspector | Item needs inspection | GRN → stock in quality hold → reject part, accept the rest | Held stock not available; accepted moves to unrestricted; rejected to blocked | Availability page, movements | Not Tested | Not Tested |
| AT-08 | Production | Planner, Operator | BOM, routing | MRP → create order → release → hold (new) → resume → confirm → FG receipt | Hold blocks confirmation; FG stock and cost posted | Order history, ledger | Not Tested | Not Tested |
| AT-09 | Maintenance spares (new) | Maintenance | Equipment, spare item | WO → issue spares → complete | Stock reduced; cost on the WO and in GL | Movement, journal | Not Tested | Not Tested |
| AT-10 | Payroll | HR, Payroll approver | Employees, attendance | Run → approve (second person) → post → pay | Journal posted once; payslips generated | Journal, payslip PDF | Not Tested | Not Tested |
| AT-11 | Inventory–GL | Accountant | Stock movements | Open Stock valuation | "Agrees with the inventory ledgers" | Screenshot | Not Tested | Not Tested |
| AT-12 | Bank reconciliation | Accountant | Bank account | Import CSV → match → review unmatched | Balances agree after matching | Summary | Not Tested | Not Tested |
| AT-13 | Security | Viewer, another-company user | Two companies | Call a write API as a Viewer; open another company URL | 403 / 404, never data | API responses | Not Tested | Not Tested |
| AT-14 | Module switch | Administrator | — | Disable Quality; open the quality URL and API | Menu hidden; API 403 `module.disabled` | Response | Not Tested | Not Tested |
| AT-15 | Employee privacy | Payroll user vs HR | Employee with PAN / bank | Open the employee as each role | Only HR sees PAN / UAN / ESI / bank | Screens | Not Tested | Not Tested |
| AT-16 | Audit | Administrator | Some activity | Open the audit log; filter on login_failed | Entries present with user / time / IP | Screen | Not Tested | Not Tested |
| AT-17 | Exports | Any reporting user | Data | Export TB / aging to Excel, PDF, CSV | Files open; totals match the screen | Files | Not Tested | Not Tested |
| AT-18 | Deploy safety | Operator | Release | Run a deploy | Backup verified; API healthy; migrations applied | Workflow log | Not Tested | Not Tested |

## 10. Files and routes inspected

- **Navigation:**
  - `frontend/src/lib/modules.ts` (all 140 entries; transpiled and enumerated)
  - `frontend/src/components/CommandPalette.tsx`
  - the company layout and shell
- **Pages:** all 178 `page.tsx` files under `frontend/src/app/c/[companyId]/`, plus the root pages.
- **Backend:**
  - all controller files in `backend/src/Rajex.Api/Controllers/`
  - `CompanyAccessAttribute`
  - `NotificationWorker`
  - `SystemController`
  - services under `backend/src/Rajex.Infrastructure/Services/`: Purchasing, Sales, Inventory, Manufacturing, Quality, Maintenance, Hr, Banking, Tax, MisService, WorkflowService, ApprovalInboxService, PermissionService
- **Domain:**
  - `backend/src/Rajex.Domain/`: Inventory, Manufacturing, Quality, Maintenance, Hr/Payroll, Banking, Purchasing (Supplier), Workflows
- **Persistence:** `RajexDbContext*.cs` partials and the migrations list.
- **Tests:**
  - 39 files in `backend/tests/Rajex.Tests/Integration/`
  - 23 Playwright specs in `frontend/e2e/`
- **Deploy:** `.github/workflows/deploy-vps.yml`.

## 11. Access limitations and unverified items

1. **Live website not inspected.** The audit session's network blocks `vornloerp.com`. Every finding comes from the source at `0b1112e`. Last deploy evidence: GitHub Actions run 50527168689 (2026-12-19 19:02 UTC). That run showed:
   - the backup was taken and verified;
   - the web and API containers were rebuilt;
   - the `/` and `/login` checks passed;
   - the script completed.
2. **Production migration state unverified.** At the end of that deploy the API container reported `health: starting`. The workflow's live check covers only the web pages. To confirm, log in and open Administration → System health, which shows the database status and the pending migration count to a system administrator.
3. **Production data not touched.** No production write was made to prove any feature.
4. **Basis of "verified".** It refers to the local test runs of 2026-12-19:
   - backend: 395/395 passed;
   - Playwright: 47 passed, 1 skipped (SMTP).
   These ran on a disposable database. They show that the code works; they do not prove the production configuration.
5. **Not inspected:**
   - Flutter mobile screens beyond their API usage;
   - real e-invoice / e-way bill provider connectivity (sandbox interface only);
   - email delivery (SMTP test skipped without credentials).
6. **Entries without an E2E spec.** These have backend tests only:
   - supplier payments, debit notes, customer notes;
   - warehouse bins, MRP, job work;
   - NCR, workflows, audit log;
   - forex, price lists, GST returns & 2B, slow-moving, batch expiry, overdue interest, supplier scorecard, cost-centre P&L, import.
   Adding E2E for them is part of the P2 work.
