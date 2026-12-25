# VORNLO ERP — Complete Screen Inventory & Pattern Coverage Audit (209 Routes)

| Audit Field | Verified Value |
|---|---|
| **Baseline Commit** | `dev/erp-master-build` at `bf2336f` (post PR #13 `G1–G6` & PR #14–#16 `P2.1–P2.18`) |
| **Total Next.js Routes (`page.tsx`)** | **209** (6 root/auth + 1 `/c/[companyId]` redirect + 202 company functional screens) |
| **Menu Catalogue Entries** | **157** (**135** linked across **131** unique `href`s + **22** honest unlinked `planned` items) |
| **UI-Only / Stub Screens** | **0** (every functional route is API-backed) |
| **Playwright E2E Coverage** | **186 / 209** `page.tsx` routes covered (**113 / 131** unique company menu `href`s + all **6** root routes); **23** `page.tsx` routes (**18** unique menu `href`s) lack UI E2E (all backed by backend integration tests) |

> **Legend:** `✔` = Pattern present in screen or dedicated feature component; `—` = Not applicable or absent; `Attach` = Supports `Attachments.tsx` upload/download; `⚠ No UI E2E` = Real API-backed screen with backend tests, lacking Playwright browser spec.

## 1. Pattern Coverage Summary by Module

| Module | Name | Pages (`page.tsx`) | List/Table | Filter/Search | Create/Edit | Detail/Sub-View | Export/Print | Attachments | UI E2E Covered | Missing UI E2E |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| `ROOT` | Public, Auth & User Shell | 7 | 2 | 1 | 6 | 0 | 2 | 0 | 7 | 0 |
| `EXEC` | Overview | 3 | 1 | 2 | 1 | 1 | 0 | 0 | 3 | 0 |
| `FI/CO` | Finance & Controlling | 25 | 25 | 17 | 23 | 18 | 4 | 3 | 24 | 1 |
| `TAX` | Tax & Compliance | 6 | 6 | 4 | 5 | 4 | 3 | 1 | 5 | 1 |
| `MM` | Procurement | 37 | 37 | 28 | 30 | 27 | 5 | 7 | 33 | 4 |
| `SD` | Sales & Distribution | 31 | 31 | 27 | 26 | 22 | 8 | 5 | 26 | 5 |
| `IM` | Inventory | 16 | 16 | 15 | 10 | 6 | 5 | 1 | 14 | 2 |
| `WM` | Warehouse | 2 | 2 | 1 | 1 | 1 | 1 | 0 | 1 | 1 |
| `PP` | Production Planning | 11 | 10 | 5 | 9 | 6 | 4 | 1 | 10 | 1 |
| `MES` | Shop Floor (MES) | 1 | 1 | 1 | 0 | 1 | 0 | 0 | 1 | 0 |
| `QM` | Quality | 8 | 8 | 5 | 6 | 4 | 1 | 0 | 6 | 2 |
| `PM` | Plant Maintenance | 5 | 5 | 2 | 4 | 3 | 0 | 0 | 5 | 0 |
| `SCM` | Supply Chain | 1 | 1 | 1 | 0 | 0 | 0 | 0 | 0 | 1 |
| `HR` | Human Resources | 13 | 13 | 8 | 13 | 8 | 7 | 0 | 13 | 0 |
| `PLM` | Engineering (PLM) | 2 | 2 | 1 | 2 | 2 | 0 | 0 | 2 | 0 |
| `PS` | Projects | 2 | 2 | 1 | 2 | 2 | 1 | 0 | 2 | 0 |
| `TM` | Logistics | 4 | 4 | 1 | 3 | 2 | 0 | 0 | 4 | 0 |
| `CRM` | Customer Service | 4 | 4 | 2 | 4 | 2 | 0 | 0 | 4 | 0 |
| `AI` | AI & Automation | 1 | 1 | 1 | 1 | 0 | 0 | 0 | 1 | 0 |
| `RPT` | Reports | 22 | 22 | 13 | 1 | 10 | 21 | 0 | 20 | 2 |
| `ADM` | Administration | 8 | 8 | 2 | 6 | 0 | 2 | 0 | 5 | 3 |
| **TOTAL** | **All 20 Modules + Root** | **209** | **201** | **138** | **153** | **119** | **64** | **18** | **186** | **23** |

## 2. Complete Route-by-Route Screen Inventory (All 209 `page.tsx` Routes)

### 2.1 `ROOT` — Public, Auth & User Shell (7 pages)

| Route | Type | List | Filter | Create/Edit | Detail | Workflow / Lifecycle Actions | Export / Print | Permissions | API Backing | E2E Coverage / Flags |
|---|---|:-:|:-:|:-:|:-:|---|---|---|---|---|
| `/` | Public Landing | — | — | ✔ | — | — (Static landing + Demo CTA) | — | Public | Optional `NEXT_PUBLIC_DEMO_API_URL` (fallback `mailto:`) | `vornlo-landing.spec.ts` |
| `/account` | User Shell | ✔ | — | ✔ | — | Revoke Sessions / 2FA Enrol-Disable / Change Password | TXT (2FA codes) | Authenticated | `/auth/sessions`, `/auth/change-password`, `/auth/2fa` | `p9-security.spec.ts`, `sessions.spec.ts` |
| `/c/[companyId]` | Redirect | — | — | — | — | Redirect → `/dashboard` | — | Authenticated | Next.js server redirect → `/dashboard` | `redirect → dashboard` |
| `/companies` | User Shell | ✔ | — | ✔ | — | Select / Create Company | — | Authenticated | `/companies` | `43 specs` |
| `/forgot-password` | Public Auth | — | — | ✔ | — | Request Reset | — | Public | `/auth/password-reset` | `p9-security.spec.ts` |
| `/login` | Public Auth | — | — | ✔ | — | Sign in / 2FA Verify / 2FA Enrol | TXT (2FA codes) | Public | `/auth/login`, `/auth/2fa` | `all 46 specs` |
| `/reset-password` | Public Auth | — | ✔ | ✔ | — | Confirm Reset | — | Public | `/auth/password-reset` | `p9-security.spec.ts` |

### 2.2 `EXEC` — Overview (3 pages)

| Route | Type | List | Filter | Create/Edit | Detail | Workflow / Lifecycle Actions | Export / Print | Permissions | API Backing | E2E Coverage / Flags |
|---|---|:-:|:-:|:-:|:-:|---|---|---|---|---|
| `/c/[companyId]/dashboard` | Overview / Hub | ✔ | ✔ | — | ✔ | Read-Only KPIs + Drill-Down | — | Authenticated (sections gated by module view perms) | `/reports/executive` | `budgets.spec.ts`, `notifications.spec.ts` (+2) |
| `/c/[companyId]/modules` | Overview / Hub | — | ✔ | — | — | Catalogue Filter & Launch | — | Authenticated | Client `MODULES` + `CompanyContext` | `enterprise-shell.spec.ts` |
| `/c/[companyId]/notifications` | Config / Utility | — | — | ✔ | — | Mark Read / Read-All / Email Opt-In | — | Authenticated | `/notifications` | `notifications.spec.ts` |

### 2.3 `FI/CO` — Finance & Controlling (25 pages)

| Route | Type | List | Filter | Create/Edit | Detail | Workflow / Lifecycle Actions | Export / Print | Permissions | API Backing | E2E Coverage / Flags |
|---|---|:-:|:-:|:-:|:-:|---|---|---|---|---|
| `/c/[companyId]/account-clearing` | List / Workspace | ✔ | — | ✔ | — | Match / Clear (`GLC`) / Reverse | CSV/XLSX/PDF | `journal.view`, `journal.post` | `/gl-clearings` | `account-clearing.spec.ts` |
| `/c/[companyId]/accounts` | List / Workspace | ✔ | ✔ | ✔ | — | Create / Edit / Activate-Deactivate | — | `accounts.view`, `accounts.manage` | `/accounts` | `accounting.spec.ts`, `enterprise-shell.spec.ts` |
| `/c/[companyId]/accruals` | List / Workspace | ✔ | — | ✔ | ✔ | Run Due Auto-Reversals | — | `journal.view`, `journal.reverse` | `/journals` | `accruals.spec.ts` |
| `/c/[companyId]/asset-verifications` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Create | — | `assets.view`, `assets.manage` | `/asset-verifications` | `asset-verification.spec.ts` |
| `/c/[companyId]/asset-verifications/[id]` | Detail / Action | ✔ | — | ✔ | ✔ | Record Found-NotFound / Complete (Freeze) / Cancel | — | `assets.view`, `assets.manage` | `/asset-verifications` | `asset-verification.spec.ts` |
| `/c/[companyId]/assets` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Create / Edit / Approve / Reject Txns | — | `assets.view`, `assets.approve`, `assets.manage` | `/asset-categories`, `/assets`, `/asset-transactions` | `hr-assets.spec.ts` |
| `/c/[companyId]/assets/[id]` | Detail / Action | ✔ | ✔ | ✔ | ✔ | Capitalise / Transfer / Impair / Dispose / Revise / Approve / Reject / Withdraw | Attach | `assets.view`, `assets.approve`, `assets.manage` | `/assets`, `/asset-transactions`, `/suppliers` | `hr-assets.spec.ts` |
| `/c/[companyId]/bank` | List / Workspace | ✔ | — | — | ✔ | Summary Overview | — | `bank.view` | `/bank/accounts`, `/bank/provider` | `bank.spec.ts` |
| `/c/[companyId]/bank/[accountId]` | Detail / Action | ✔ | ✔ | ✔ | ✔ | Import CSV / Auto-Match / Manual Match / Unmatch / Reconcile | CSV/XLSX/PDF, Print | `bank.view`, `bank.reconcile` | `/bank/accounts`, `/bank/statements`, `/bank/matches` | `bank.spec.ts` |
| `/c/[companyId]/budgets` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Create | — | `budget.view`, `budget.manage` | `/budgets`, `/financial-years` | `budgets.spec.ts` |
| `/c/[companyId]/budgets/[id]` | Detail / Action | ✔ | ✔ | ✔ | ✔ | Draft / Edit / Delete / Submit / Approve / Reject / Revise | — | `budget.view`, `budget.approve`, `budget.manage` | `/budgets`, `/financial-years` | `budgets.spec.ts` |
| `/c/[companyId]/contra-vouchers` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Register / Navigate | — | `payments.create`, `payments.approve`, `bank.view` | `/contra-vouchers` | `p9-accounting.spec.ts` |
| `/c/[companyId]/contra-vouchers/[id]` | Detail / Action | ✔ | ✔ | ✔ | ✔ | Draft / Edit / Submit / Approve / Reject / Cancel (Reverse) | Attach | `payments.create`, `payments.approve`, `bank.view` | `/contra-vouchers` | `p9-accounting.spec.ts` |
| `/c/[companyId]/contra-vouchers/new` | Create Form | ✔ | ✔ | ✔ | — | Draft / Create | — | `payments.create`, `payments.approve`, `bank.view` | `POST /contra-vouchers` (`AccountingDocForms`) | `p9-accounting.spec.ts` |
| `/c/[companyId]/currencies` | List / Workspace | ✔ | — | ✔ | ✔ | Add Currency / Add Rate / Post Realized FX | — | `company.view`, `company.manage`, `journal.post` | `/currencies` | ⚠ **No UI E2E** (API tests only) |
| `/c/[companyId]/depreciation` | List / Workspace | ✔ | ✔ | ✔ | — | Prepare / Delete Draft / Post / Reverse Latest | — | `assets.view`, `assets.approve`, `assets.manage` | `/depreciation-runs` | `hr-assets.spec.ts` |
| `/c/[companyId]/internal-orders` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Create / Edit | — | `accounts.view`, `accounts.manage` | `/internal-orders` | `enterprise-p3.spec.ts` |
| `/c/[companyId]/internal-orders/[id]` | Detail / Action | ✔ | — | ✔ | ✔ | Edit / Release / Complete / Reopen / Close | — | `accounts.view`, `accounts.manage` | `/internal-orders` | `enterprise-p3.spec.ts` |
| `/c/[companyId]/journals` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Register / Navigate | — | `journal.view`, `journal.create` | `/journals` | `accounting.spec.ts`, `accruals.spec.ts` (+8) |
| `/c/[companyId]/journals/[id]` | Detail / Action | ✔ | ✔ | ✔ | ✔ | Draft / Edit / Submit / Approve / Reject / Post / Reverse / Cancel | Print, Attach | `journal.view`, `audit.view`, `journal.approve`, `journal.create` (+2) | `/journals`, `/internal-orders` | `accounting.spec.ts`, `accruals.spec.ts` (+8) |
| `/c/[companyId]/journals/new` | Create Form | ✔ | ✔ | ✔ | — | Draft / Create | — | `journal.view`, `journal.create` | `POST /journals` (`JournalForm`) | `accounting.spec.ts`, `accruals.spec.ts` (+8) |
| `/c/[companyId]/maintenance-costs` | List / Workspace | ✔ | — | ✔ | ✔ | Raise Draft Cost Journal | — | `journal.view`, `journal.create` | `/maintenance/costs`, `/maintenance/work-orders` | `maintenance-cost.spec.ts` |
| `/c/[companyId]/profit-centres` | List / Workspace | ✔ | — | ✔ | — | Create / Edit / Activate-Deactivate | — | `accounts.view`, `accounts.manage`, `reports.view` | `/profit-centres` | `enterprise-p3.spec.ts` |
| `/c/[companyId]/reports/assets` | Report / Inquiry | ✔ | ✔ | — | — | Read-Only Inquiry | CSV/XLSX/PDF | `assets.view` | `/asset-categories`, `/reports/asset-register`, `/reports/asset-depreciation` | `hr-assets.spec.ts` |
| `/c/[companyId]/year-end` | Config / Utility | ✔ | ✔ | ✔ | ✔ | Preview / Post Closing / Approve / Reject / Reverse / Close FY | — | `fy.manage`, `journal.approve`, `journal.reverse` | `/year-end`, `/financial-years` | `year-end.spec.ts` |

### 2.4 `TAX` — Tax & Compliance (6 pages)

| Route | Type | List | Filter | Create/Edit | Detail | Workflow / Lifecycle Actions | Export / Print | Permissions | API Backing | E2E Coverage / Flags |
|---|---|:-:|:-:|:-:|:-:|---|---|---|---|---|
| `/c/[companyId]/reports/gst-compliance` | Report / Inquiry | ✔ | ✔ | ✔ | ✔ | GSTR-1/3B JSON Download / Run GSTR-2B CSV Match | CSV/XLSX/PDF, JSON | `tax.view` | `/reports/tax` | ⚠ **No UI E2E** (API tests only) |
| `/c/[companyId]/reports/tax` | Report / Inquiry | ✔ | — | — | ✔ | Read-Only Inquiry | CSV/XLSX/PDF, Print | `tax.view` | `/reports/tax`, `/tds-sections` | `tax.spec.ts` |
| `/c/[companyId]/tax` | Config / Utility | ✔ | — | ✔ | — | Edit GST Settings / Manage Slabs & TDS Sections | — | `tax.view`, `tax.manage` | `/tax-settings`, `/gst-rates`, `/tds-sections` | `tax.spec.ts` |
| `/c/[companyId]/tds-challans` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Create / Edit | — | `tax.view`, `tds.deposit` | `/tds-challans` | `tax.spec.ts` |
| `/c/[companyId]/tds-challans/[id]` | Detail / Action | ✔ | ✔ | ✔ | ✔ | Draft / Edit / Submit / Approve / Reject / Cancel (Reverse) | Print, Attach | `tax.view`, `tds.deposit`, `payments.approve` | `/tds-challans` | `tax.spec.ts` |
| `/c/[companyId]/tds-challans/new` | Create Form | ✔ | ✔ | ✔ | — | Draft / Create | — | `tax.view`, `tds.deposit` | `POST /tds-challans` (`TdsChallanForm`) | `tax.spec.ts` |

### 2.5 `MM` — Procurement (37 pages)

| Route | Type | List | Filter | Create/Edit | Detail | Workflow / Lifecycle Actions | Export / Print | Permissions | API Backing | E2E Coverage / Flags |
|---|---|:-:|:-:|:-:|:-:|---|---|---|---|---|
| `/c/[companyId]/goods-receipts` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Register / Navigate | — | `purchase.view`, `purchase.receive` | `/goods-receipts` | `enterprise-shell.spec.ts` |
| `/c/[companyId]/goods-receipts/[id]` | Detail / Action | ✔ | — | — | ✔ | Draft / Post / Cancel (Reverse) | Print | `purchase.view`, `purchase.approve`, `purchase.receive` | `/goods-receipts`, `/items`, `/warehouses` | `enterprise-shell.spec.ts` |
| `/c/[companyId]/goods-receipts/new` | Create Form | ✔ | ✔ | ✔ | — | Draft / Create / Post | — | `purchase.view` | `/purchase-orders`, `/goods-receipts`, `/items` | `enterprise-shell.spec.ts` |
| `/c/[companyId]/landed-costs` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Register / Navigate | — | `inventory.view`, `inventory.adjust` | `/landed-costs` | `p9-inventory.spec.ts` |
| `/c/[companyId]/landed-costs/[id]` | Detail / Action | ✔ | ✔ | ✔ | ✔ | Draft / Edit / Post / Cancel (Reverse) | Attach | `inventory.view`, `inventory.adjust`, `inventory.approve` | `/landed-costs`, `/items`, `/warehouses` | `p9-inventory.spec.ts` |
| `/c/[companyId]/landed-costs/new` | Create Form | ✔ | ✔ | ✔ | — | Draft / Create | — | `inventory.view` | `POST /landed-costs` (`LandedCostForm`) | `p9-inventory.spec.ts` |
| `/c/[companyId]/payment-proposals` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Register / Navigate | — | `purchase.view`, `payments.create` | `/payment-proposals` | `payment-proposal.spec.ts` |
| `/c/[companyId]/payment-proposals/[id]` | Detail / Action | ✔ | — | — | ✔ | Draft / Submit / Approve / Reject / Execute Batch / Cancel | — | `purchase.view`, `payments.approve`, `payments.create` | `/payment-proposals` | `payment-proposal.spec.ts` |
| `/c/[companyId]/payment-proposals/new` | Create Form | ✔ | ✔ | ✔ | — | Draft / Create | — | `purchase.view` | `/payment-proposals` | `payment-proposal.spec.ts` |
| `/c/[companyId]/purchase-contracts` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Register / Navigate | — | `purchase.view`, `purchase.create` | `/purchase-contracts` | `enterprise-p3.spec.ts` |
| `/c/[companyId]/purchase-contracts/[id]` | Detail / Action | ✔ | ✔ | ✔ | ✔ | Draft / Edit / Submit / Approve / Reject / Release PO / Close / Cancel | — | `purchase.view`, `purchase.approve`, `purchase.create` | `/purchase-contracts` | `enterprise-p3.spec.ts` |
| `/c/[companyId]/purchase-contracts/new` | Create Form | ✔ | ✔ | ✔ | — | Draft / Create | — | `purchase.view` | `POST /purchase-contracts` (`PurchaseContractForm`) | `enterprise-p3.spec.ts` |
| `/c/[companyId]/purchase-orders` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Register / Navigate | — | `purchase.view`, `purchase.create` | `/purchase-orders` | `enterprise-shell.spec.ts`, `p9-inventory.spec.ts` (+2) |
| `/c/[companyId]/purchase-orders/[id]` | Detail / Action | ✔ | ✔ | ✔ | ✔ | Draft / Edit / Submit / Approve / Reject / Amend / Receive / Short-Close / Cancel | PDF, Print, Attach | `purchase.view`, `purchase.approve`, `purchase.create`, `purchase.invoice` (+1) | `/purchase-orders`, `/goods-receipts` | `enterprise-shell.spec.ts`, `p9-inventory.spec.ts` (+2) |
| `/c/[companyId]/purchase-orders/new` | Create Form | ✔ | ✔ | ✔ | — | Draft / Create | — | `purchase.view` | `POST /purchase-orders` (`PurchaseOrderForm`) | `enterprise-shell.spec.ts`, `p9-inventory.spec.ts` (+2) |
| `/c/[companyId]/purchase-requisitions` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Register / Navigate | — | `purchase.view`, `purchase.create` | `/purchase-requisitions` | `p9-accounting.spec.ts` |
| `/c/[companyId]/purchase-requisitions/[id]` | Detail / Action | ✔ | ✔ | ✔ | ✔ | Draft / Edit / Submit / Approve / Reject / Close / Cancel | Attach | `purchase.view`, `purchase.approve`, `purchase.create` | `/purchase-requisitions` | `p9-accounting.spec.ts` |
| `/c/[companyId]/purchase-requisitions/new` | Create Form | ✔ | ✔ | ✔ | — | Draft / Create | — | `purchase.view` | `POST /purchase-requisitions` (`RequisitionForm`) | `p9-accounting.spec.ts` |
| `/c/[companyId]/reports/supplier-scorecard` | Report / Inquiry | ✔ | — | — | — | Read-Only Inquiry | CSV/XLSX/PDF, Print | `purchase.view` | `/reports/purchasing` | ⚠ **No UI E2E** (API tests only) |
| `/c/[companyId]/rfqs` | List / Workspace | ✔ | — | ✔ | ✔ | Create | — | `purchase.view`, `purchase.create` | `/rfqs`, `/purchase-requisitions`, `/suppliers` | `rfq.spec.ts` |
| `/c/[companyId]/rfqs/[id]` | Detail / Action | ✔ | — | ✔ | ✔ | Draft / Edit / Issue / Score / Award → PO / Cancel | Print | `purchase.view`, `purchase.create` | `/rfqs` | `rfq.spec.ts` |
| `/c/[companyId]/supplier-debit-notes` | List / Workspace | ✔ | ✔ | — | ✔ | Register / Navigate | — | `purchase.view` | `/supplier-debit-notes` | ⚠ **No UI E2E** (API tests only) |
| `/c/[companyId]/supplier-debit-notes/[id]` | Detail / Action | ✔ | ✔ | ✔ | ✔ | Draft / Edit / Submit / Approve / Reject / Cancel (Reverse) | Attach | `purchase.view`, `purchase.approve`, `purchase.invoice` | `/supplier-debit-notes`, `/supplier-invoices`, `/items` | ⚠ **No UI E2E** (API tests only) |
| `/c/[companyId]/supplier-debit-notes/new` | Create Form | ✔ | ✔ | ✔ | ✔ | Draft / Create | — | `purchase.view` | `POST /supplier-debit-notes` (`AccountingDocForms`) | ⚠ **No UI E2E** (API tests only) |
| `/c/[companyId]/supplier-invoices` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Register / Navigate | — | `purchase.view`, `purchase.invoice` | `/supplier-invoices` | `p9-accounting.spec.ts`, `purchasing.spec.ts` (+1) |
| `/c/[companyId]/supplier-invoices/[id]` | Detail / Action | ✔ | — | — | ✔ | Draft / Approve-Reject Match / Post / Pay / Cancel (Reverse) | Attach | `purchase.view`, `payments.create`, `purchase.approve`, `purchase.invoice` | `/supplier-invoices` | `p9-accounting.spec.ts`, `purchasing.spec.ts` (+1) |
| `/c/[companyId]/supplier-invoices/new` | Create Form | ✔ | ✔ | ✔ | — | Draft / Create / Post | — | `purchase.view` | `/goods-receipts`, `/supplier-invoices`, `/purchase-orders` | `p9-accounting.spec.ts`, `purchasing.spec.ts` (+1) |
| `/c/[companyId]/supplier-payments` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Register / Navigate | — | `purchase.view`, `payments.create` | `/supplier-payments` | `supplier-advance.spec.ts` |
| `/c/[companyId]/supplier-payments/[id]` | Detail / Action | ✔ | — | ✔ | ✔ | Draft / Submit / Approve / Reject / Adjust Advance / Reverse Adj / Cancel | PDF, Print, Attach | `purchase.view`, `payments.approve`, `payments.create` | `/supplier-payments`, `/supplier-invoices` | `supplier-advance.spec.ts` |
| `/c/[companyId]/supplier-payments/new` | Create Form | ✔ | ✔ | ✔ | — | Draft / Create | — | `purchase.view` | `/supplier-invoices`, `/supplier-payments` | `supplier-advance.spec.ts` |
| `/c/[companyId]/supplier-quotations` | List / Workspace | ✔ | ✔ | — | ✔ | Register / Navigate | — | `purchase.view` | `/supplier-quotations` | `p9-accounting.spec.ts` |
| `/c/[companyId]/supplier-quotations/[id]` | Detail / Action | ✔ | ✔ | ✔ | ✔ | Draft / Edit / Select → PO / Cancel | Attach | `purchase.view`, `purchase.create` | `/supplier-quotations`, `/purchase-requisitions` | `p9-accounting.spec.ts` |
| `/c/[companyId]/supplier-quotations/compare/[requisitionId]` | Comparison View | ✔ | — | — | ✔ | Compare / Select Winner → PO | — | `purchase.view`, `purchase.create` | `/supplier-quotations`, `/purchase-requisitions` | `p9-accounting.spec.ts` |
| `/c/[companyId]/supplier-quotations/new` | Create Form | ✔ | ✔ | ✔ | ✔ | Draft / Create | — | `purchase.view` | `POST /supplier-quotations` (`AccountingDocForms`) | `p9-accounting.spec.ts` |
| `/c/[companyId]/suppliers` | List / Workspace | ✔ | ✔ | ✔ | — | Create / Edit / Bank Request / Approve / Reject | — | `suppliers.view`, `suppliers.manage` | `/suppliers`, `/tds-sections` | `enterprise-p3.spec.ts`, `p9-accounting.spec.ts` (+4) |
| `/c/[companyId]/vendor-reconciliations` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Create / Clear/Match | — | `purchase.view`, `purchase.invoice` | `/vendor-reconciliations` | `vendor-reconciliation.spec.ts` |
| `/c/[companyId]/vendor-reconciliations/[id]` | Detail / Action | ✔ | — | ✔ | ✔ | Import Paste / Auto-Match / Pin-Clear / Complete (Freeze) / Cancel | — | `purchase.view`, `purchase.invoice` | `/vendor-reconciliations`, `/lines`, `/complete` | `vendor-reconciliation.spec.ts` |

### 2.6 `SD` — Sales & Distribution (31 pages)

| Route | Type | List | Filter | Create/Edit | Detail | Workflow / Lifecycle Actions | Export / Print | Permissions | API Backing | E2E Coverage / Flags |
|---|---|:-:|:-:|:-:|:-:|---|---|---|---|---|
| `/c/[companyId]/collections` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Run Escalating Dunning (Levels 1–3) | — | `sales.view`, `sales.create` | `/dunning/candidates`, `/dunning/notices`, `/dunning/runs` | `dunning.spec.ts` |
| `/c/[companyId]/collections/customers/[id]` | Detail / Action | ✔ | — | ✔ | ✔ | Log Call / Promise / Dispute Note | — | `sales.view`, `sales.create` | `/dunning/customers` | `dunning.spec.ts` |
| `/c/[companyId]/collections/notices/[id]` | Detail / Action | ✔ | — | — | ✔ | Print Letter / Cancel Notice | Print | `sales.view`, `sales.approve` | `/dunning/notices` | `dunning.spec.ts` |
| `/c/[companyId]/customer-notes` | List / Workspace | ✔ | ✔ | — | ✔ | Register / Navigate | — | `sales.view` | `/customer-notes` | ⚠ **No UI E2E** (API tests only) |
| `/c/[companyId]/customer-notes/[id]` | Detail / Action | ✔ | ✔ | ✔ | ✔ | Draft / Edit / Submit / Approve (Maker-Checker) / Reject / Cancel (Reverse) | PDF, Print, Attach | `sales.view`, `customers.view`, `sales.approve`, `sales.invoice` | `/customer-notes`, `/customers`, `/sales-invoices` | ⚠ **No UI E2E** (API tests only) |
| `/c/[companyId]/customer-notes/new` | Create Form | ✔ | ✔ | ✔ | ✔ | Draft / Create | — | `sales.view` | `POST /customer-notes` (`CustomerNoteForm`) | ⚠ **No UI E2E** (API tests only) |
| `/c/[companyId]/customer-receipts` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Register / Navigate | — | `sales.view`, `receipts.create` | `/customer-receipts` | `p9-accounting.spec.ts` |
| `/c/[companyId]/customer-receipts/[id]` | Detail / Action | ✔ | — | — | ✔ | Draft / Post / Cancel (Reverse) | PDF, Print, Attach | `sales.view`, `receipts.create`, `sales.approve` | `/customer-receipts` | `p9-accounting.spec.ts` |
| `/c/[companyId]/customer-receipts/new` | Create Form | ✔ | ✔ | ✔ | — | Draft / Create / Post | — | `sales.view` | `/sales-invoices`, `/customer-receipts` | `p9-accounting.spec.ts` |
| `/c/[companyId]/customer-refunds` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Register / Navigate | — | `sales.view`, `receipts.create` | `/customer-refunds` | `p9-accounting.spec.ts` |
| `/c/[companyId]/customer-refunds/[id]` | Detail / Action | ✔ | ✔ | ✔ | ✔ | Draft / Edit / Submit / Approve / Reject / Cancel (Reverse) | Attach | `sales.view`, `payments.approve`, `receipts.create` | `/customer-refunds` | `p9-accounting.spec.ts` |
| `/c/[companyId]/customer-refunds/new` | Create Form | ✔ | ✔ | ✔ | — | Draft / Create | — | `sales.view` | `POST /customer-refunds` (`AccountingDocForms`) | `p9-accounting.spec.ts` |
| `/c/[companyId]/customers` | List / Workspace | ✔ | ✔ | ✔ | — | Create / Edit / Credit Exposure / Salespersons | — | `customers.view`, `customers.manage`, `sales.view` | `/customers`, `/salespersons`, `/tds-sections` | `dunning.spec.ts`, `enterprise-p3.spec.ts` (+5) |
| `/c/[companyId]/deliveries` | List / Workspace | ✔ | ✔ | — | ✔ | Register / Navigate | — | `sales.view` | `/deliveries` | `pick-pack.spec.ts` |
| `/c/[companyId]/deliveries/[id]` | Detail / Action | ✔ | ✔ | ✔ | ✔ | Draft / Pick List / Pack / Dispatch / Confirm POD / Cancel (Reverse) | PDF, Print | `sales.view`, `inventory.view`, `sales.approve`, `sales.deliver` (+1) | `/deliveries`, `/sales-orders`, `/items` | `pick-pack.spec.ts` |
| `/c/[companyId]/deliveries/new` | Create Form | ✔ | ✔ | ✔ | — | Draft / Create | — | `sales.view`, `customers.view` | `POST /deliveries` (`DeliveryForm`) | `pick-pack.spec.ts` |
| `/c/[companyId]/pick-lists` | List / Workspace | ✔ | ✔ | — | ✔ | Confirm Picking / Cancel Pick List | — | `sales.view` | `/pick-lists` | `pick-pack.spec.ts` |
| `/c/[companyId]/pos` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Scan / Cart / Atomic Checkout (Stock+COGS+Invoice+Receipt) | PDF, Print | `sales.invoice`, `receipts.create` | `/warehouses`, `/customers`, `/pos/items` | ⚠ **No UI E2E** (API tests only) |
| `/c/[companyId]/price-lists` | List / Workspace | ✔ | — | ✔ | — | Create / Edit Price Lists & Rules | — | `sales.view`, `purchase.view`, `customers.manage`, `suppliers.manage` | `/price-lists`, `/items` | ⚠ **No UI E2E** (API tests only) |
| `/c/[companyId]/quotations` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Register / Navigate | — | `sales.view`, `sales.create` | `/quotations` | `sales.spec.ts` |
| `/c/[companyId]/quotations/[id]` | Detail / Action | ✔ | ✔ | ✔ | ✔ | Draft / Edit / Send / Convert → SO / Mark Lost / Cancel | PDF, Print | `sales.view`, `sales.create` | `/quotations` | `sales.spec.ts` |
| `/c/[companyId]/quotations/new` | Create Form | ✔ | ✔ | ✔ | — | Draft / Create | — | `sales.view` | `POST /quotations` (`SalesDocForm`) | `sales.spec.ts` |
| `/c/[companyId]/sales-contracts` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Register / Navigate | — | `sales.view`, `sales.create` | `/sales-contracts` | `enterprise-p3.spec.ts` |
| `/c/[companyId]/sales-contracts/[id]` | Detail / Action | ✔ | ✔ | ✔ | ✔ | Draft / Edit / Submit / Approve / Reject / Release SO / Close / Cancel | — | `sales.view`, `sales.approve`, `sales.create` | `/sales-contracts` | `enterprise-p3.spec.ts` |
| `/c/[companyId]/sales-contracts/new` | Create Form | ✔ | ✔ | ✔ | — | Draft / Create | — | `sales.view` | `POST /sales-contracts` (`SalesDocForm`) | `enterprise-p3.spec.ts` |
| `/c/[companyId]/sales-invoices` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Register / Navigate | — | `sales.view`, `sales.invoice` | `/sales-invoices` | `tax.spec.ts` |
| `/c/[companyId]/sales-invoices/[id]` | Detail / Action | ✔ | ✔ | ✔ | ✔ | Draft / Edit / Approve Credit / Post / IRN & EWB / Cancel (Reverse) | PDF, Print, Attach | `sales.view`, `customers.view`, `receipts.create`, `sales.approve` (+1) | `/sales-invoices`, `/customers`, `/customer-notes` | `tax.spec.ts` |
| `/c/[companyId]/sales-invoices/new` | Create Form | ✔ | ✔ | ✔ | — | Draft / Create | — | `sales.view` | `POST /sales-invoices` (`SalesInvoiceForm`) | `tax.spec.ts` |
| `/c/[companyId]/sales-orders` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Register / Navigate | — | `sales.view`, `sales.create` | `/sales-orders` | `inventory.spec.ts`, `p9-inventory.spec.ts` |
| `/c/[companyId]/sales-orders/[id]` | Detail / Action | ✔ | ✔ | ✔ | ✔ | Draft / Edit / Submit (Credit) / Approve / Reject / Reserve / Short-Close / Cancel | PDF, Print, Attach | `sales.view`, `sales.approve`, `sales.create`, `sales.deliver` (+1) | `/sales-orders`, `/deliveries`, `/sales-invoices` | `inventory.spec.ts`, `p9-inventory.spec.ts` |
| `/c/[companyId]/sales-orders/new` | Create Form | ✔ | ✔ | ✔ | — | Draft / Create | — | `sales.view` | `POST /sales-orders` (`SalesDocForm`) | `inventory.spec.ts`, `p9-inventory.spec.ts` |

### 2.7 `IM` — Inventory (16 pages)

| Route | Type | List | Filter | Create/Edit | Detail | Workflow / Lifecycle Actions | Export / Print | Permissions | API Backing | E2E Coverage / Flags |
|---|---|:-:|:-:|:-:|:-:|---|---|---|---|---|
| `/c/[companyId]/cycle-counts` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Create / Edit | — | `inventory.view`, `inventory.adjust` | `/cycle-counts`, `/items`, `/warehouses` | `enterprise-p3.spec.ts` |
| `/c/[companyId]/cycle-counts/[id]` | Detail / Action | ✔ | — | ✔ | ✔ | Record Counts / Submit → Stock Adj / Cancel | — | `inventory.view`, `inventory.adjust` | `/cycle-counts` | `enterprise-p3.spec.ts` |
| `/c/[companyId]/inventory/availability` | Report / Inquiry | ✔ | ✔ | — | — | Read-Only Inquiry | CSV/XLSX/PDF, Print | `inventory.view` | `/inventory/availability`, `/items`, `/warehouses` | `inventory.spec.ts`, `p9-inventory.spec.ts` (+2) |
| `/c/[companyId]/inventory/batch-expiry` | Report / Inquiry | ✔ | ✔ | — | — | Read-Only Inquiry | CSV/XLSX/PDF, Print | `inventory.view` | `/inventory/batch-expiry`, `/items`, `/warehouses` | ⚠ **No UI E2E** (API tests only) |
| `/c/[companyId]/inventory/movements` | Report / Inquiry | ✔ | ✔ | — | — | Read-Only Inquiry | CSV/XLSX/PDF, Print | `inventory.view` | `/inventory/movements`, `/items`, `/warehouses` | `inventory.spec.ts` |
| `/c/[companyId]/inventory/serials` | Report / Inquiry | ✔ | ✔ | — | — | Read-Only Inquiry | — | `inventory.view` | `/serial-numbers`, `/items`, `/warehouses` | `p9-inventory.spec.ts` |
| `/c/[companyId]/inventory/slow-moving` | Report / Inquiry | ✔ | ✔ | — | — | Read-Only Inquiry | CSV/XLSX/PDF, Print | `inventory.view` | `/inventory/slow-moving`, `/items`, `/warehouses` | ⚠ **No UI E2E** (API tests only) |
| `/c/[companyId]/inventory/stock-summary` | Report / Inquiry | ✔ | ✔ | — | — | Read-Only Inquiry | CSV/XLSX/PDF, Print | `inventory.view` | `/inventory/stock-summary`, `/items`, `/warehouses` | `inventory.spec.ts` |
| `/c/[companyId]/items` | List / Workspace | ✔ | ✔ | ✔ | — | Create / Edit Items, Units, Categories, UoM, Warehouses | — | `inventory.view`, `items.manage` | `/items`, `/purchase-orders`, `/warehouses` | `enterprise-p3.spec.ts`, `inventory.spec.ts` (+1) |
| `/c/[companyId]/stock-adjustments` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Register / Navigate | — | `inventory.view`, `inventory.adjust` | `/stock-adjustments`, `/items`, `/warehouses` | `enterprise-p3.spec.ts`, `inventory.spec.ts` |
| `/c/[companyId]/stock-adjustments/[id]` | Detail / Action | ✔ | ✔ | ✔ | ✔ | Draft / Edit / Submit / Approve / Reject / Reverse / Cancel | Attach | `inventory.view`, `inventory.adjust`, `inventory.approve` | `/stock-adjustments`, `/items`, `/warehouses` | `enterprise-p3.spec.ts`, `inventory.spec.ts` |
| `/c/[companyId]/stock-adjustments/new` | Create Form | ✔ | ✔ | ✔ | — | Draft / Create | — | `inventory.view` | `POST /stock-adjustments` (`StockAdjustmentForm`) | `enterprise-p3.spec.ts`, `inventory.spec.ts` |
| `/c/[companyId]/stock-transfers` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Register / Navigate | — | `inventory.view`, `inventory.transfer` | `/stock-transfers`, `/items`, `/warehouses` | `inventory.spec.ts`, `p9-inventory.spec.ts` |
| `/c/[companyId]/stock-transfers/[id]` | Detail / Action | ✔ | ✔ | ✔ | ✔ | Draft / Edit / Post-Dispatch / Receive In-Transit / Reverse / Cancel | — | `inventory.view`, `inventory.approve`, `inventory.transfer` | `/stock-transfers`, `/items`, `/warehouses` | `inventory.spec.ts`, `p9-inventory.spec.ts` |
| `/c/[companyId]/stock-transfers/new` | Create Form | ✔ | ✔ | ✔ | — | Draft / Create | — | `inventory.view` | `POST /stock-transfers` (`StockTransferForm`) | `inventory.spec.ts`, `p9-inventory.spec.ts` |
| `/c/[companyId]/supply-chain` *(also SCM, AI)* | List / Workspace | ✔ | ✔ | ✔ | — | Forecast / Set Safety Stock / Apply Reorder Point | — | `inventory.view`, `items.manage` | `/supply-chain/demand`, `/supply-chain/items` | `enterprise-p5.spec.ts` |

### 2.8 `WM` — Warehouse (2 pages)

| Route | Type | List | Filter | Create/Edit | Detail | Workflow / Lifecycle Actions | Export / Print | Permissions | API Backing | E2E Coverage / Flags |
|---|---|:-:|:-:|:-:|:-:|---|---|---|---|---|
| `/c/[companyId]/inventory/in-transit` | Report / Inquiry | ✔ | — | — | ✔ | Read-Only Inquiry | Print | `inventory.view` | `/inventory/in-transit` | `p9-inventory.spec.ts` |
| `/c/[companyId]/warehouse-bins` | List / Workspace | ✔ | ✔ | ✔ | — | Create Bins / Assign Item Default Bin | — | `inventory.view`, `items.manage` | `/warehouses`, `/warehouse-bins` | ⚠ **No UI E2E** (API tests only) |

### 2.9 `PP` — Production Planning (11 pages)

| Route | Type | List | Filter | Create/Edit | Detail | Workflow / Lifecycle Actions | Export / Print | Permissions | API Backing | E2E Coverage / Flags |
|---|---|:-:|:-:|:-:|:-:|---|---|---|---|---|
| `/c/[companyId]/boms` *(also PLM)* | List / Workspace | ✔ | — | ✔ | ✔ | Create / Edit BOMs & Routing Ops / Toggle Change Control | — | `inventory.view`, `items.manage` | `/manufacturing/boms`, `/items`, `/manufacturing/work-centres` | `enterprise-p4.spec.ts`, `enterprise-p5.spec.ts` |
| `/c/[companyId]/boms/[id]/versions` *(also PLM)* | Sub-View (Versions) | ✔ | — | ✔ | ✔ | View Revisions / Toggle Change Control | — | `inventory.view`, `plm.approve`, `plm.manage` | `/engineering-changes` | `enterprise-p4.spec.ts`, `enterprise-p5.spec.ts` |
| `/c/[companyId]/job-work` | List / Workspace | ✔ | ✔ | ✔ | — | Create / Dispatch / Receive FG / Export ITC-04 | CSV/XLSX/PDF | `inventory.view`, `inventory.adjust` | `/job-work`, `/suppliers`, `/warehouses` | ⚠ **No UI E2E** (API tests only) |
| `/c/[companyId]/mrp` | List / Workspace | ✔ | — | — | — | Run Multi-Level MRP Explosion | CSV/XLSX/PDF | `inventory.view` | `/manufacturing/mrp` | `backflush-mrp.spec.ts` |
| `/c/[companyId]/production-orders` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Register / Navigate | — | `inventory.view`, `inventory.adjust` | `/manufacturing/orders` | `backflush-mrp.spec.ts`, `enterprise-p4.spec.ts` (+2) |
| `/c/[companyId]/production-orders/[id]` | Detail / Action | ✔ | — | ✔ | ✔ | Release or submit for approval / Approve / Reject / Reserve / Hold-Resume / Reschedule / Issue / Confirm / Backflush / Complete / Cancel | Attach | `inventory.view`, `inventory.adjust`, `inventory.approve` | `/manufacturing/orders`, `/manufacturing/boms`, `/manufacturing/work-centres` | `backflush-mrp.spec.ts`, `enterprise-p4.spec.ts` (+2) |
| `/c/[companyId]/production-orders/new` | Create Form | — | ✔ | ✔ | — | Draft / Create | — | `inventory.view` | `/manufacturing/boms`, `/warehouses`, `/manufacturing/orders` | `backflush-mrp.spec.ts`, `enterprise-p4.spec.ts` (+2) |
| `/c/[companyId]/reports/batch-genealogy` | Report / Inquiry | ✔ | — | ✔ | ✔ | Read-Only Inquiry | CSV/XLSX/PDF | `reports.view` | `/reports/batch-genealogy`, `/items`, `/warehouses` | `mfg-reports.spec.ts` |
| `/c/[companyId]/reports/production-yield` | Report / Inquiry | ✔ | ✔ | — | ✔ | Read-Only Inquiry | CSV/XLSX/PDF, Print | `reports.view` | `/reports/production-yield` | `mfg-reports.spec.ts` |
| `/c/[companyId]/standard-costs` | List / Workspace | ✔ | ✔ | ✔ | — | Roll-Up / Manual Entry / Release (Maker-Checker) / Cancel | — | `inventory.view`, `inventory.approve`, `items.manage` | `/standard-costs`, `/items`, `/manufacturing/boms` | `standard-costs.spec.ts` |
| `/c/[companyId]/work-centres` | List / Workspace | ✔ | — | ✔ | — | Create / Edit Work Centres | — | `inventory.view`, `shopfloor.manage` | `/manufacturing/work-centres` | `enterprise-p4.spec.ts` |

### 2.10 `MES` — Shop Floor (MES) (1 page)

| Route | Type | List | Filter | Create/Edit | Detail | Workflow / Lifecycle Actions | Export / Print | Permissions | API Backing | E2E Coverage / Flags |
|---|---|:-:|:-:|:-:|:-:|---|---|---|---|---|
| `/c/[companyId]/shop-floor` | Overview / Hub | ✔ | ✔ | — | ✔ | OEE / Utilisation / Downtime Overview | — | `inventory.view` | `/manufacturing/shop-floor` | `enterprise-p4.spec.ts` |

### 2.11 `QM` — Quality (8 pages)

| Route | Type | List | Filter | Create/Edit | Detail | Workflow / Lifecycle Actions | Export / Print | Permissions | API Backing | E2E Coverage / Flags |
|---|---|:-:|:-:|:-:|:-:|---|---|---|---|---|
| `/c/[companyId]/gauges` | List / Workspace | ✔ | — | ✔ | — | Create / Edit Gauges / Record Calibration | — | `quality.view`, `quality.manage` | `/quality/gauges` | `enterprise-p4.spec.ts` |
| `/c/[companyId]/inspection-lots` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Create | — | `quality.view`, `quality.manage` | `/quality/lots`, `/goods-receipts`, `/manufacturing/orders` | `enterprise-p4.spec.ts`, `enterprise-shell.spec.ts` (+1) |
| `/c/[companyId]/inspection-lots/[id]` | Detail / Action | ✔ | — | ✔ | ✔ | Record Results / Usage Decision (Free/Blocked) / Release Blocked | — | `quality.view`, `quality.manage` | `/quality/lots`, `/quality/ncrs` | `enterprise-p4.spec.ts`, `enterprise-shell.spec.ts` (+1) |
| `/c/[companyId]/inspection-plans` | List / Workspace | ✔ | ✔ | ✔ | — | Create / Edit Plans & Characteristics | — | `quality.view`, `quality.manage` | `/quality/plans`, `/items`, `/warehouses` | `enterprise-p4.spec.ts` |
| `/c/[companyId]/ncrs` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Create | — | `quality.view`, `quality.manage` | `/quality/ncrs`, `/items`, `/warehouses` | ⚠ **No UI E2E** (API tests only) |
| `/c/[companyId]/ncrs/[id]` | Detail / Action | ✔ | — | ✔ | ✔ | Record Root Cause & CAPA / Complete CAPA / Close / Cancel | — | `quality.view`, `quality.manage` | `/quality/ncrs`, `/actions`, `/close` | ⚠ **No UI E2E** (API tests only) |
| `/c/[companyId]/quality` | Overview / Hub | ✔ | ✔ | — | — | Quality KPIs & Supplier Reject Overview | — | `quality.view` | `/quality/summary` | `enterprise-p4.spec.ts` |
| `/c/[companyId]/reports/rejection-rate` | Report / Inquiry | ✔ | ✔ | — | — | Read-Only Inquiry | CSV/XLSX/PDF, Print | `reports.view` | `/reports/rejection-rate` | `mfg-reports.spec.ts` |

### 2.12 `PM` — Plant Maintenance (5 pages)

| Route | Type | List | Filter | Create/Edit | Detail | Workflow / Lifecycle Actions | Export / Print | Permissions | API Backing | E2E Coverage / Flags |
|---|---|:-:|:-:|:-:|:-:|---|---|---|---|---|
| `/c/[companyId]/equipment` | List / Workspace | ✔ | — | ✔ | — | Create / Edit Equipment | — | `maintenance.view`, `inventory.view`, `maintenance.manage` | `/maintenance/equipment`, `/manufacturing/work-centres` | `enterprise-p4.spec.ts` |
| `/c/[companyId]/maintenance` | Overview / Hub | ✔ | ✔ | — | — | MTTR / MTBF / Downtime / Cost Overview | — | `maintenance.view` | `/maintenance/report` | `enterprise-p4.spec.ts` |
| `/c/[companyId]/maintenance-orders` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Create | — | `maintenance.view`, `maintenance.manage` | `/maintenance/work-orders`, `/maintenance/equipment` | `enterprise-p4.spec.ts`, `maintenance-cost.spec.ts` (+2) |
| `/c/[companyId]/maintenance-orders/[id]` | Detail / Action | ✔ | — | ✔ | ✔ | Start / Reserve Spares / Issue Spares / Complete / Book Cost to GL / Cancel | — | `maintenance.view`, `inventory.adjust`, `inventory.view`, `journal.create` (+1) | `/maintenance/work-orders`, `/stock-adjustments`, `/material-reservations` | `enterprise-p4.spec.ts`, `maintenance-cost.spec.ts` (+2) |
| `/c/[companyId]/maintenance-plans` | List / Workspace | ✔ | — | ✔ | ✔ | Create / Edit PM Plans / Generate Due WOs | — | `maintenance.view`, `maintenance.manage` | `/maintenance/plans`, `/maintenance/equipment` | `enterprise-p4.spec.ts` |

### 2.13 `SCM` — Supply Chain (1 page)

| Route | Type | List | Filter | Create/Edit | Detail | Workflow / Lifecycle Actions | Export / Print | Permissions | API Backing | E2E Coverage / Flags |
|---|---|:-:|:-:|:-:|:-:|---|---|---|---|---|
| `/c/[companyId]/lead-times` | List / Workspace | ✔ | ✔ | — | — | Read-Only Lead-Time Analytics | — | `purchase.view` | `/supply-chain/lead-times` | ⚠ **No UI E2E** (API tests only) |

### 2.14 `HR` — Human Resources (13 pages)

| Route | Type | List | Filter | Create/Edit | Detail | Workflow / Lifecycle Actions | Export / Print | Permissions | API Backing | E2E Coverage / Flags |
|---|---|:-:|:-:|:-:|:-:|---|---|---|---|---|
| `/c/[companyId]/attendance` | List / Workspace | ✔ | ✔ | ✔ | — | Mark Attendance / Submit-Approve-Reject Leave / Lock-Unlock Month | — | `hr.view`, `hr.approve`, `hr.attendance`, `hr.manage` | `/leave-applications`, `/leave-types`, `/attendance` | `hr-assets.spec.ts` |
| `/c/[companyId]/employees` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Create / Edit Employees & Designations | — | `hr.view`, `hr.manage` | `/employees`, `/designations`, `/departments` | `enterprise-p5.spec.ts`, `hr-assets.spec.ts` |
| `/c/[companyId]/employees/[id]` | Detail / Action | ✔ | ✔ | ✔ | ✔ | Edit Core & PII / Exit / Reinstate / Leave / Salary / Payslips | PDF | `hr.view`, `hr.attendance`, `hr.manage`, `hr.personal` (+2) | `/employees`, `/leave-types`, `/leave-credits` | `enterprise-p5.spec.ts`, `hr-assets.spec.ts` |
| `/c/[companyId]/final-settlements` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Register / Navigate | — | `payroll.view`, `payroll.manage` | `/final-settlements`, `/employees` | `p9-reports-hr.spec.ts` |
| `/c/[companyId]/final-settlements/[id]` | Detail / Action | ✔ | — | ✔ | ✔ | Draft / Submit / Approve / Reject / Pay / Cancel | PDF | `payroll.view`, `payroll.approve`, `payroll.manage` | `/final-settlements`, `/employees` | `p9-reports-hr.spec.ts` |
| `/c/[companyId]/payroll` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Prepare Run / Components / Advances / Reimbursements / Settings | CSV/XLSX/PDF | `payroll.view`, `payroll.approve`, `payroll.manage` | `/payroll-runs`, `/pay-components`, `/employee-advances` | `enterprise-shell.spec.ts`, `hr-assets.spec.ts` (+1) |
| `/c/[companyId]/payroll/[id]` | Detail / Action | ✔ | — | ✔ | ✔ | Recalculate / Submit / Approve (Post GL) / Pay / Cancel / Bank CSV / Email | CSV, PDF, Print | `payroll.view`, `hr.personal`, `payroll.approve`, `payroll.manage` | `/payroll-runs`, `/salary-payments`, `/employees` | `enterprise-shell.spec.ts`, `hr-assets.spec.ts` (+1) |
| `/c/[companyId]/provisions` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Create / Edit / Pay | CSV/XLSX/PDF | `payroll.view`, `payroll.manage` | `/pay-components`, `/leave-types`, `/provision-rules` | `p9-reports-hr.spec.ts` |
| `/c/[companyId]/provisions/[id]` | Detail / Action | ✔ | — | ✔ | ✔ | Delete Draft / Post GL / Reverse | CSV/XLSX/PDF | `payroll.view`, `payroll.approve`, `payroll.manage` | `/provision-runs` | `p9-reports-hr.spec.ts` |
| `/c/[companyId]/shifts` | List / Workspace | ✔ | ✔ | ✔ | — | Create / Edit Shifts & Employee Roster | — | `hr.view`, `hr.manage` | `/workforce/roster`, `/workforce/shifts`, `/workforce/shift-assignments` | `enterprise-p5.spec.ts` |
| `/c/[companyId]/statutory-returns` | List / Workspace | ✔ | — | ✔ | — | Save Component Mapping / Preview Exceptions / Download ECR & ESI | CSV, TXT | `payroll.view`, `hr.personal`, `payroll.manage` | `/statutory-return-settings`, `/payroll-runs`, `/pay-components` | `statutory-returns.spec.ts` |
| `/c/[companyId]/timesheets` *(also PS)* | List / Workspace | ✔ | ✔ | ✔ | — | Create / Edit / Submit / Approve (2nd Person) / Reject | — | `hr.view`, `hr.approve`, `hr.attendance` | `/workforce/timesheets`, `/employees`, `/workforce/bookable-projects` | `enterprise-p5.spec.ts` |
| `/c/[companyId]/training` | List / Workspace | ✔ | — | ✔ | — | Create Courses / Record Completion / Void Record | — | `hr.view`, `hr.manage` | `/workforce/courses`, `/workforce/employees`, `/workforce/training` | `enterprise-p5.spec.ts` |

### 2.15 `PLM` — Engineering (PLM) (2 pages)

| Route | Type | List | Filter | Create/Edit | Detail | Workflow / Lifecycle Actions | Export / Print | Permissions | API Backing | E2E Coverage / Flags |
|---|---|:-:|:-:|:-:|:-:|---|---|---|---|---|
| `/c/[companyId]/engineering-changes` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Create | — | `inventory.view`, `plm.manage` | `/engineering-changes`, `/manufacturing/boms`, `/items` | `enterprise-p5.spec.ts` |
| `/c/[companyId]/engineering-changes/[id]` | Detail / Action | ✔ | — | ✔ | ✔ | Draft / Submit / Approve / Reject / Implement → BOM Rev / Cancel | — | `inventory.view`, `plm.approve`, `plm.manage` | `/engineering-changes` | `enterprise-p5.spec.ts` |

### 2.16 `PS` — Projects (2 pages)

| Route | Type | List | Filter | Create/Edit | Detail | Workflow / Lifecycle Actions | Export / Print | Permissions | API Backing | E2E Coverage / Flags |
|---|---|:-:|:-:|:-:|:-:|---|---|---|---|---|
| `/c/[companyId]/projects` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Create / Edit Projects & Milestones / Profitability | CSV/XLSX/PDF | `reports.view`, `company.manage` | `/projects`, `/customers` | `enterprise-p5.spec.ts`, `p10-12-enterprise.spec.ts` |
| `/c/[companyId]/projects/[id]/wbs` | Sub-View (WBS) | ✔ | — | ✔ | ✔ | Create / Edit 6-Level WBS / Timesheet Labour Roll-Up | — | `reports.view`, `company.manage` | `/projects` | `enterprise-p5.spec.ts`, `p10-12-enterprise.spec.ts` |

### 2.17 `TM` — Logistics (4 pages)

| Route | Type | List | Filter | Create/Edit | Detail | Workflow / Lifecycle Actions | Export / Print | Permissions | API Backing | E2E Coverage / Flags |
|---|---|:-:|:-:|:-:|:-:|---|---|---|---|---|
| `/c/[companyId]/carriers` | List / Workspace | ✔ | — | ✔ | — | Create / Edit Carriers | — | `sales.view`, `sales.deliver` | `/transport/carriers` | `enterprise-p5.spec.ts` |
| `/c/[companyId]/shipments` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Create | — | `sales.view`, `sales.deliver` | `/transport/shipments`, `/transport/carriers`, `/transport/open-deliveries` | `enterprise-p5.spec.ts`, `enterprise-p6.spec.ts` |
| `/c/[companyId]/shipments/[id]` | Detail / Action | ✔ | — | ✔ | ✔ | Planned → Dispatch (`InTransit`) → Confirm POD / Cancel | — | `sales.view`, `sales.deliver` | `/transport/shipments` | `enterprise-p5.spec.ts`, `enterprise-p6.spec.ts` |
| `/c/[companyId]/transport-report` | Report / Inquiry | ✔ | — | — | — | Read-Only Inquiry | — | `sales.view` | `/transport/report` | `enterprise-p5.spec.ts` |

### 2.18 `CRM` — Customer Service (4 pages)

| Route | Type | List | Filter | Create/Edit | Detail | Workflow / Lifecycle Actions | Export / Print | Permissions | API Backing | E2E Coverage / Flags |
|---|---|:-:|:-:|:-:|:-:|---|---|---|---|---|
| `/c/[companyId]/crm` | List / Workspace | ✔ | — | ✔ | — | Create / Edit Leads / Log Activity / Close / Convert → Customer | — | `sales.view`, `customers.manage`, `sales.create` | `/crm/leads`, `/crm/pipeline` | `p10-12-enterprise.spec.ts` |
| `/c/[companyId]/service-contracts` | List / Workspace | ✔ | ✔ | ✔ | ✔ | Create | — | `sales.view`, `sales.create` | `/service-contracts`, `/customers`, `/items` | `enterprise-p5.spec.ts` |
| `/c/[companyId]/service-contracts/[id]` | Detail / Action | ✔ | — | ✔ | ✔ | Draft / Activate (Maker-Checker) / Renew / Cancel | — | `sales.view`, `sales.approve`, `sales.create` | `/service-contracts`, `/crm/tickets` | `enterprise-p5.spec.ts` |
| `/c/[companyId]/service-tickets` | List / Workspace | ✔ | ✔ | ✔ | — | Create / Edit / Match Contract Visit / Resolve | — | `sales.view`, `sales.create` | `/crm/tickets`, `/customers`, `/items` | `enterprise-p5.spec.ts` |

### 2.19 `AI` — AI & Automation (1 page)

| Route | Type | List | Filter | Create/Edit | Detail | Workflow / Lifecycle Actions | Export / Print | Permissions | API Backing | E2E Coverage / Flags |
|---|---|:-:|:-:|:-:|:-:|---|---|---|---|---|
| `/c/[companyId]/assistant` | Config / Utility | ✔ | ✔ | ✔ | — | Ask Scoped Q&A / Draft Requisition (Idempotent) | — | `company.view` | `/assistant/topics`, `/assistant/ask`, `/assistant/actions` | `enterprise-p6.spec.ts` |

### 2.20 `RPT` — Reports (22 pages)

| Route | Type | List | Filter | Create/Edit | Detail | Workflow / Lifecycle Actions | Export / Print | Permissions | API Backing | E2E Coverage / Flags |
|---|---|:-:|:-:|:-:|:-:|---|---|---|---|---|
| `/c/[companyId]/reports/balance-sheet` | Report / Inquiry | ✔ | ✔ | — | — | Read-Only Inquiry | CSV/XLSX/PDF, Print | `reports.view` | `/reports/balance-sheet` | `accounting.spec.ts` |
| `/c/[companyId]/reports/budget-vs-actual` | Report / Inquiry | ✔ | ✔ | — | ✔ | Read-Only Inquiry | CSV/XLSX/PDF, Print | `budget.view` | `/reports/budget-vs-actual`, `/financial-years` | `budgets.spec.ts` |
| `/c/[companyId]/reports/cash-book` | Report / Inquiry | ✔ | ✔ | — | ✔ | Read-Only Inquiry | CSV/XLSX/PDF, Print | `reports.view` | `/reports/cash-book` | `cash-book.spec.ts` |
| `/c/[companyId]/reports/cash-flow` | Report / Inquiry | ✔ | ✔ | — | — | Read-Only Inquiry | CSV/XLSX/PDF, Print | `reports.view` | `/reports/cash-flow` | `year-end.spec.ts` |
| `/c/[companyId]/reports/consolidation` | Report / Inquiry | ✔ | ✔ | ✔ | — | Select Companies & Run Group Consolidation | — | `reports.view` | `/consolidation` | `p10-12-enterprise.spec.ts` |
| `/c/[companyId]/reports/cost-centres` | Report / Inquiry | ✔ | ✔ | — | — | Read-Only Inquiry | CSV/XLSX/PDF | `reports.view` | `/reports/cost-centres` | ⚠ **No UI E2E** (API tests only) |
| `/c/[companyId]/reports/customer-aging` | Report / Inquiry | ✔ | — | — | — | Read-Only Inquiry | CSV/XLSX/PDF, Print | `sales.view` | `/reports/sales` | `p9-accounting.spec.ts`, `sales.spec.ts` |
| `/c/[companyId]/reports/customer-ledger` | Report / Inquiry | ✔ | — | — | ✔ | Read-Only Inquiry | CSV/XLSX/PDF, Print | `sales.view`, `journal.view` | `/reports/sales` | `p9-accounting.spec.ts`, `sales.spec.ts` |
| `/c/[companyId]/reports/financial-ratios` | Report / Inquiry | ✔ | ✔ | — | — | Read-Only Inquiry | CSV/XLSX/PDF, Print | `reports.view` | `/reports/financial-ratios` | `financial-ratios.spec.ts` |
| `/c/[companyId]/reports/grni` | Report / Inquiry | ✔ | — | — | ✔ | Read-Only Inquiry | CSV/XLSX/PDF, Print | `purchase.view` | `/reports/purchasing` | `purchasing.spec.ts` |
| `/c/[companyId]/reports/interest-calculation` | Report / Inquiry | ✔ | — | — | ✔ | Read-Only Inquiry | CSV/XLSX/PDF | `sales.view` | `/customers`, `/reports/sales` | ⚠ **No UI E2E** (API tests only) |
| `/c/[companyId]/reports/ledger` | Report / Inquiry | ✔ | ✔ | — | ✔ | Read-Only Inquiry | CSV/XLSX/PDF, Print | `reports.view` | `/reports/ledger` | `p9-reports-hr.spec.ts` |
| `/c/[companyId]/reports/pending-orders` | Report / Inquiry | ✔ | — | — | ✔ | Read-Only Inquiry | CSV/XLSX/PDF, Print | `sales.view` | `/reports/sales` | `sales.spec.ts` |
| `/c/[companyId]/reports/po-variance` | Report / Inquiry | ✔ | — | — | ✔ | Read-Only Inquiry | CSV/XLSX/PDF, Print | `purchase.view` | `/reports/purchasing` | `purchasing.spec.ts` |
| `/c/[companyId]/reports/profit-and-loss` | Report / Inquiry | ✔ | ✔ | — | — | Read-Only Inquiry | CSV/XLSX/PDF, Print | `reports.view` | `/reports/profit-and-loss` | `year-end.spec.ts` |
| `/c/[companyId]/reports/profit-centres` | Report / Inquiry | ✔ | ✔ | — | — | Read-Only Inquiry | CSV/XLSX/PDF | `reports.view` | `/reports/profit-centres` | `enterprise-p3.spec.ts` |
| `/c/[companyId]/reports/sales-margin` | Report / Inquiry | ✔ | ✔ | — | — | Read-Only Inquiry | CSV/XLSX/PDF, Print | `reports.view` | `/reports/sales-margin` | `sales-margin.spec.ts` |
| `/c/[companyId]/reports/sales-register` | Report / Inquiry | ✔ | — | — | ✔ | Read-Only Inquiry | CSV/XLSX/PDF, Print | `sales.view` | `/reports/sales` | `sales.spec.ts` |
| `/c/[companyId]/reports/standard-cost-variance` | Report / Inquiry | ✔ | ✔ | — | — | Read-Only Inquiry | CSV/XLSX/PDF, Print | `reports.view` | `/reports/standard-cost-variance` | `standard-costs.spec.ts` |
| `/c/[companyId]/reports/supplier-aging` | Report / Inquiry | ✔ | — | — | — | Read-Only Inquiry | CSV/XLSX/PDF, Print | `purchase.view` | `/reports/purchasing` | `p9-accounting.spec.ts`, `purchasing.spec.ts` |
| `/c/[companyId]/reports/supplier-ledger` | Report / Inquiry | ✔ | — | — | ✔ | Read-Only Inquiry | CSV/XLSX/PDF, Print | `purchase.view`, `journal.view` | `/reports/purchasing` | `p9-accounting.spec.ts`, `purchasing.spec.ts` |
| `/c/[companyId]/reports/trial-balance` | Report / Inquiry | ✔ | ✔ | — | — | Read-Only Inquiry | CSV/XLSX/PDF, Print | `reports.view` | `/reports/trial-balance` | `accounting.spec.ts`, `hr-assets.spec.ts` (+3) |

### 2.21 `ADM` — Administration (8 pages)

| Route | Type | List | Filter | Create/Edit | Detail | Workflow / Lifecycle Actions | Export / Print | Permissions | API Backing | E2E Coverage / Flags |
|---|---|:-:|:-:|:-:|:-:|---|---|---|---|---|
| `/c/[companyId]/audit` | Config / Utility | ✔ | ✔ | — | — | Filter (10 Phase-1 types + All) & Paginate Append-Only Log | — | `audit.view`, `users.view` | `/audit-logs`, `/users` | ⚠ **No UI E2E** (API tests only) |
| `/c/[companyId]/import` | Config / Utility | ✔ | — | ✔ | — | Download Template / Dry-Run Validate / Atomic CSV Import | CSV | `items.manage`, `customers.manage`, `suppliers.manage`, `accounts.manage` | `/import` | ⚠ **No UI E2E** (API tests only) |
| `/c/[companyId]/module-switches` | Config / Utility | ✔ | — | ✔ | — | Toggle 8 Optional Modules (API-Enforced) | — | `company.view`, `company.manage` | `/modules` | `enterprise-p6.spec.ts` |
| `/c/[companyId]/settings` | Config / Utility | ✔ | — | ✔ | — | Edit Company / CRUD Branches, Depts, Cost Centres / Close-Reopen Periods / 2FA Policy | — | `company.view`, `company.manage`, `fy.manage`, `period.close` | `/companies/{id}`, `/branches`, `/departments`, `/cost-centres`, `/financial-years`, `/security-policy` | `enterprise-p3.spec.ts`, `inventory.spec.ts` (+5) |
| `/c/[companyId]/system-health` | Config / Utility | ✔ | — | — | — | Live Checks / DB Migrations / Guard Count / Backup Status | — | `company.manage` | `/system/health` | `enterprise-p6.spec.ts` |
| `/c/[companyId]/tally-xml` | Config / Utility | ✔ | ✔ | ✔ | — | Load Sample / Dry-Run Validate / Import / Export XML | XML | `reports.view`, `items.manage`, `customers.manage` | `/tally-xml/import`, `/tally-xml/export` | `p10-12-enterprise.spec.ts` |
| `/c/[companyId]/users` | Config / Utility | ✔ | — | ✔ | — | Add-Remove Users / Grant Roles / Revoke Devices / Reset 2FA / CRUD Custom Roles | — | `users.view`, `roles.manage`, `users.manage` | `/users`, `/roles`, `/permissions` | `budgets.spec.ts`, `hr-assets.spec.ts` (+2) |
| `/c/[companyId]/workflows` | Config / Utility | ✔ | — | ✔ | — | Create / Edit Multi-Level Approval Rules | — | `company.view`, `company.manage`, `users.view` | `/workflows`, `/roles` | `approval-chain.spec.ts` |

## 3. Flagged Screen, Navigation & QA Gaps

### 3.1 Honest Planned Capabilities (22 Unlinked Entries in `frontend/src/lib/modules.ts`)

| # | Module | Planned Capability | Code Note (`modules.ts`) |
|---:|---|---|---|
| 1 | `EXEC` (Overview) | Production, quality and maintenance KPIs on this dashboard | shown today on the shop-floor, quality and maintenance overviews |
| 2 | `FI/CO` (Finance & Controlling) | Cost allocation cycles | No route or placeholder screen built |
| 3 | `FI/CO` (Finance & Controlling) | Profitability analysis (CO-PA) | No route or placeholder screen built |
| 4 | `IM` (Inventory) | Cycle counting of batch and serial items | count them with a stock adjustment |
| 5 | `WM` (Warehouse) | Inbound putaway tasks | needs stock kept per bin; stock is kept per warehouse today |
| 6 | `WM` (Warehouse) | Picking and packing | needs stock kept per bin |
| 7 | `WM` (Warehouse) | Handling units | No route or placeholder screen built |
| 8 | `WM` (Warehouse) | Warehouse performance dashboard | needs putaway and picking tasks |
| 9 | `PP` (Production Planning) | Capacity planning | No route or placeholder screen built |
| 10 | `PP` (Production Planning) | Production scheduling | No route or placeholder screen built |
| 11 | `MES` (Shop Floor (MES)) | Machine data integration | only from connected machines, never simulated |
| 12 | `QM` (Quality) | Sampling plans (AQL tables) | No route or placeholder screen built |
| 13 | `PM` (Plant Maintenance) | Counter-based (running hours) maintenance | needs machine counters; none are connected |
| 14 | `SCM` (Supply Chain) | Supplier collaboration portal | needs external supplier logins |
| 15 | `SCM` (Supply Chain) | Sales and operations planning | No route or placeholder screen built |
| 16 | `HR` (Human Resources) | Performance appraisals | No route or placeholder screen built |
| 17 | `PLM` (Engineering (PLM)) | Document and drawing management | No route or placeholder screen built |
| 18 | `PS` (Projects) | Resource capacity planning | No route or placeholder screen built |
| 19 | `TM` (Logistics) | Route planning and load optimisation | No route or placeholder screen built |
| 20 | `CRM` (Customer Service) | Field technician scheduling | No route or placeholder screen built |
| 21 | `AI` (AI & Automation) | Invoice and document extraction | needs an AI service the company approves; none is connected |
| 22 | `AI` (AI & Automation) | Free-form questions via a language model | only with an approved service and data controls |

### 3.2 Screens Lacking Playwright UI E2E Specs (18 Unique Menu Routes / 23 `page.tsx` Files)

All 18 routes below are real, API-backed screens verified by backend integration tests, but have no Playwright browser E2E navigation spec as of `bf2336f`:

| # | Module | Menu Route (`page.tsx` count) | Backend Test Evidence |
|---:|---|---|---|
| 1 | `FI/CO` | `/c/[companyId]/currencies` (1) | `Phase10TallySapTests.cs` |
| 2 | `TAX` | `/c/[companyId]/reports/gst-compliance` (1) | `TaxReportTests.cs`, `Phase10TallySapTests.cs` |
| 3 | `MM` | `/c/[companyId]/supplier-debit-notes`, `/new`, `/[id]` (3) | `P9AccountingTests.cs`, `QualityStockTests.cs` |
| 4 | `MM` | `/c/[companyId]/reports/supplier-scorecard` (1) | `EnterpriseP3Tests.cs` |
| 5 | `SD` | `/c/[companyId]/price-lists` (1) | `Phase10TallySapTests.cs` |
| 6 | `SD` | `/c/[companyId]/customer-notes`, `/new`, `/[id]` (3) | `SalesTests.cs`, `InventoryTests.cs`, `TaxReportTests.cs` |
| 7 | `SD` | `/c/[companyId]/pos` (1) | `Phase11PosCrmTests.cs` |
| 8 | `IM` | `/c/[companyId]/inventory/slow-moving` (1) | `InventoryTests.cs` |
| 9 | `IM` | `/c/[companyId]/inventory/batch-expiry` (1) | `InventoryTests.cs` |
| 10 | `WM` | `/c/[companyId]/warehouse-bins` (1) *(API-called in `pick-pack.spec.ts`, no UI visit)* | `Phase10TallySapTests.cs`, `PickPackTests.cs` |
| 11 | `PP` | `/c/[companyId]/job-work` (1) | `Phase12EnterpriseTests.cs`, `QualityStockTests.cs` |
| 12 | `QM` | `/c/[companyId]/ncrs`, `/[id]` (2) | `EnterpriseP4Tests.cs` |
| 13 | `SCM` | `/c/[companyId]/lead-times` (1) | `EnterpriseP5Tests.cs` |
| 14 | `RPT` | `/c/[companyId]/reports/cost-centres` (1) | `Phase10TallySapTests.cs`, `EnterpriseP3Tests.cs` |
| 15 | `RPT` | `/c/[companyId]/reports/interest-calculation` (1) | `Phase11PosCrmTests.cs` |
| 16 | `ADM` | `/c/[companyId]/workflows` (1) | `Phase10TallySapTests.cs` |
| 17 | `ADM` | `/c/[companyId]/import` (1) | `Phase10TallySapTests.cs` |
| 18 | `ADM` | `/c/[companyId]/audit` (1) | `SecurityTests.cs`, `SupplierBankTests.cs`, `AccessControlTests.cs` |

### 3.3 Global Shell, Header & Cross-Cutting UI Gaps

| Gap Area | Current Behavior (`bf2336f`) | Impact / Recommended Action |
|---|---|---|
| **Global Branch / Plant Selector** | Absent from top bar (`layout.tsx`); per-screen branch selectors only. | Add persistent global branch context once list APIs universally accept `branchId`. |
| **Global Financial Year Switcher** | Read-only `FY {code}` chip (`layout.tsx` L166–170) for today's FY; hidden on small viewports and without `company.view`. | Convert chip to interactive FY selector that defaults date filters across registers/reports. |
| **Web Unified Approvals Inbox** | Backend `/api/v1/companies/{id}/approvals` (`ApprovalsController`) is consumed by Flutter mobile only (`0` calls in `frontend/src/`). Web Dashboard lists counts for 20 legacy kinds only. | Add `/c/[companyId]/approvals` web inbox screen and extend `ApprovalInboxService` to include PR #13–#16 approval workflows (`payment-proposals`, `po-amendments`, `supplier-bank`, `purchase-contracts`, `sales-contracts`, `standard-costs`, `engineering-changes`, `service-contracts`, `timesheets`). |
| **Global Record Search** | `CommandPalette.tsx` (`Alt+G` / `Ctrl+K`) searches menus & 11 quick voucher links only. | Add debounced cross-entity search (document numbers, SKU, party GSTIN/name) respecting RBAC & branch scope. |
| **Help / SOP Documentation** | `?` button (`CommandPalette.tsx` L130) opens Tally keyboard-shortcuts modal only. | Add contextual Help/SOP drawer or module guide links per route. |
| **Language / Localization Switcher** | Hardcoded `lang="en-IN"` and `en-IN` / `₹` formatting (`format.ts`); `0` i18n framework references. | Externalize UI strings & currency formatting if multi-locale/multi-region expansion is approved. |
| **Audit Log Entity Filter** | `audit/page.tsx` L26 dropdown lists only 10 Phase-1 entity types (`Journal`..`Department`). | Populate dropdown dynamically from backend or cover all Phase 2–12 + P2 entities. |
| **Module-Switch API Enforcement (`MOD-1`)** | `ModuleSwitches.cs` omits post-PR #15/#16 optional segments (`standard-costs`, `material-reservations`, `reports/production-yield`, `reports/batch-genealogy`, `reports/rejection-rate`, `reports/standard-cost-variance`). | Add route-segment / controller-level module-switch guards so disabled `PP`/`QM` returns `403 module.disabled` consistently. |
| **Anonymous `/auth/refresh` 401 (`SEC-4`)** | `AuthProvider` (`auth.tsx` L36–38) calls `refreshSession()` on mount even on public `/` and `/login`. | Skip silent refresh on unauthenticated public landing or check lightweight session indicator cookie. |
