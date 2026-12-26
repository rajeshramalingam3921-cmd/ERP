# VORNLO ERP — Master Menu Hierarchy & Baseline Module Mapping

| Document Field | Verified Value |
|---|---|
| **Baseline Commit** | `dev/erp-master-build` at `bf2336f` (post PR #13 `G1–G6` & PR #14–#16 `P2.1–P2.18`) |
| **Menu Source of Truth** | `frontend/src/lib/modules.ts` (20 modules, 157 entries: 135 linked [131 unique `href`s] + 22 planned) |
| **Route Source of Truth** | `frontend/src/app/**/page.tsx` (209 total pages: 6 root + 1 company redirect + 202 company screens) |
| **Shell & Palette** | `frontend/src/app/c/[companyId]/layout.tsx`, `frontend/src/components/CommandPalette.tsx` |

> **Shared Route Note:** Three screens intentionally appear under multiple functional modules in `frontend/src/lib/modules.ts`:
> - `supply-chain` appears in `IM` (*Safety stock & reorder points*, switch `SCM`), `SCM` (*Demand planning*), and `AI` (*Demand forecasting*, switch `SCM`).
> - `boms` appears in `PP` (*Bills of materials*) and `PLM` (*BOM versions*, switch `PP`).
> - `timesheets` appears in `HR` (*Timesheets*) and `PS` (*Project timesheets*).

---

## 1. Root, Public & Global Shell Routes (Non-Module)

| Area | Main Menu | Submenu / View | Screen | Route | Actions | Source File |
|---|---|---|---|---|---|---|
| Public | Landing | Marketing Home | VORNLO Manufacturing ERP Landing | `/` | View product overview, Request Demo (`NEXT_PUBLIC_DEMO_API_URL` or `mailto:` fallback), Navigate to Sign In | `frontend/src/app/page.tsx` (`VornloLanding.tsx`) |
| Auth | Sign In | Login & 2FA | Sign In / TOTP Challenge / Forced Enrolment | `/login` | Sign in (`POST /auth/login`), Verify TOTP / recovery code, Enrol 2FA QR + recovery codes | `frontend/src/app/login/page.tsx` |
| Auth | Recovery | Forgot Password | Request Password Reset | `/forgot-password` | Request reset email (`POST /auth/password-reset/request`) | `frontend/src/app/forgot-password/page.tsx` |
| Auth | Recovery | Reset Password | Confirm Password Reset | `/reset-password` | Set new password via token (`POST /auth/password-reset/confirm`) | `frontend/src/app/reset-password/page.tsx` |
| Shell | Workspace | Company Switcher | Select / Create Company | `/companies` | Select company workspace, Create new company (System Admin: `POST /companies`), Sign out | `frontend/src/app/companies/page.tsx` |
| Shell | Profile | User Account | Account, Devices, 2FA & Password | `/account` | View & revoke device sessions, Sign out other devices, Enable/disable TOTP 2FA, Change password | `frontend/src/app/account/page.tsx` |
| Shell | Tenant Index | Redirect | Company Root Redirect | `/c/[companyId]` | Server-side redirect to `/c/[companyId]/dashboard` | `frontend/src/app/c/[companyId]/page.tsx` |

**Command Palette (`Alt+G` / `Ctrl+K`) Quick Voucher Hotkeys** (`frontend/src/components/CommandPalette.tsx`):
- `F4` → `/c/[companyId]/contra-vouchers/new` (`payments.create`)
- `F5` → `/c/[companyId]/supplier-payments/new` (`payments.create`)
- `F6` → `/c/[companyId]/customer-receipts/new` (`receipts.create`)
- `F7` → `/c/[companyId]/journals/new` (`journal.create`)
- `F8` → `/c/[companyId]/sales-invoices/new` (`sales.invoice`)
- `F9` → `/c/[companyId]/supplier-invoices/new` (`purchase.invoice`)
- Quick links (no F-key): New Sales Order, New Purchase Order, New Quotation, Open Retail POS Counter, New Production Order, plus `?` Shortcuts Reference Modal.

---

## 2. Complete Actual Menu Hierarchy — All 20 Existing Modules

All routes below are prefixed by `/c/[companyId]/` and source files by `frontend/src/app/c/[companyId]/`.

### 2.1 `EXEC` — Overview (3 linked, 1 planned)

| Module | Main Menu | Submenu / View | Screen | Route | Actions | Source File |
|---|---|---|---|---|---|---|
| `EXEC` | Dashboard | Executive MIS | Executive Dashboard | `/c/[companyId]/dashboard` | Filter by date range & branch, View finance/sales/purchase/inventory/tax/budget/branch KPIs, Drill to ledgers/reports, View pending approval queue counts | `dashboard/page.tsx` |
| `EXEC` | All modules | Module Launcher | ERP Module Catalogue | `/c/[companyId]/modules` | Search modules & screens, Toggle planned visibility, Launch permission-filtered modules | `modules/page.tsx` |
| `EXEC` | Notifications | Alerts & Inbox | Notifications & Email Settings | `/c/[companyId]/notifications` | Switch Unread/All tabs, Open linked record, Mark read, Mark all read, Toggle email notifications, Inspect SMTP outbox counts | `notifications/page.tsx` |
| `EXEC` | *Planned* | *(Unlinked)* | Production, quality and maintenance KPIs on this dashboard | *(Planned — no route)* | Shown today on `shop-floor`, `quality`, and `maintenance` overviews | `frontend/src/lib/modules.ts` L30 |

### 2.2 `FI/CO` — Finance & Controlling (16 linked, 2 planned)

| Module | Main Menu | Submenu / View | Screen | Route | Actions | Source File |
|---|---|---|---|---|---|---|
| `FI/CO` | Journals | Register | Journal Vouchers List | `/c/[companyId]/journals` | Filter by status/type/date/branch, Paginate, Open detail, Navigate to New | `journals/page.tsx` |
| `FI/CO` | Journals | Create | New Journal Voucher | `/c/[companyId]/journals/new` | Create manual/opening draft journal, Optional auto-reverse date (`P2.9`), Cost centre & Internal order tagging, Party tagging | `journals/new/page.tsx` |
| `FI/CO` | Journals | Detail | Journal Voucher Detail | `/c/[companyId]/journals/[id]` | Edit draft, Submit, Approve (maker-checker), Reject, Post, Reverse, Cancel, Print, Manage attachments | `journals/[id]/page.tsx` |
| `FI/CO` | Accruals | Auto-Reversals | Pending Auto-Reversing Accruals (`P2.9`) | `/c/[companyId]/accruals` | Filter as-of date, View Due vs Scheduled accruals, Run due reversals (`POST /journals/auto-reversals/run`), Link to journal | `accruals/page.tsx` |
| `FI/CO` | Maintenance cost to ledger | Settlement Queue | Completed Maintenance Work Orders (`P2.18`) | `/c/[companyId]/maintenance-costs` | Filter date/branch/open-only, Raise draft cost journal (`POST /maintenance/work-orders/{id}/cost-journal`) for outside cost & internal labour | `maintenance-costs/page.tsx` |
| `FI/CO` | Account reconciliation | Open-Item Clearing | Balance-Sheet GL Clearing (`P2.14`) | `/c/[companyId]/account-clearing` | Select balance-sheet ledger & as-of date, View open items & ageing, Export CSV/XLSX/PDF, Apply suggestions, Clear zero-net items (`GLC`), Undo clearing with reason | `account-clearing/page.tsx` |
| `FI/CO` | Chart of accounts | Master Tree | Chart of Accounts | `/c/[companyId]/accounts` | Search/filter CoA hierarchy, Create/Edit account group or ledger, Set functional subtype & cash-flow category, Activate/deactivate | `accounts/page.tsx` |
| `FI/CO` | Budgets | Register | Budgets List | `/c/[companyId]/budgets` | Filter FY/branch, Create new budget or revision, Open detail | `budgets/page.tsx` |
| `FI/CO` | Budgets | Detail | Budget Lines & Approval | `/c/[companyId]/budgets/[id]` | Edit monthly ledger lines, Delete draft, Submit, Approve (maker-checker), Reject, Create revision | `budgets/[id]/page.tsx` |
| `FI/CO` | Profit centres | Master | Profit Centres | `/c/[companyId]/profit-centres` | Create/Edit profit centre, Set responsible person, Activate/deactivate | `profit-centres/page.tsx` |
| `FI/CO` | Internal orders | Register | Internal Orders List | `/c/[companyId]/internal-orders` | Filter by status, Create internal order with type/cost-centre/budget/dates, Open detail | `internal-orders/page.tsx` |
| `FI/CO` | Internal orders | Detail | Internal Order Detail & Postings | `/c/[companyId]/internal-orders/[id]` | Edit, Release, Technically complete, Reopen, Close, View actual cost/revenue/budget utilisation & journal postings | `internal-orders/[id]/page.tsx` |
| `FI/CO` | Year-end closing | Close Utility | Financial Year-End Closing | `/c/[companyId]/year-end` | Preview branch P&L transfer to retained earnings, Post closing entry, Approve/Reject/Reverse closing journal, Close FY | `year-end/page.tsx` |
| `FI/CO` | Bank reconciliation | Overview | Bank Accounts Summary | `/c/[companyId]/bank` | View book balance, statement balance, unmatched counts per bank ledger, Open account workspace | `bank/page.tsx` |
| `FI/CO` | Bank reconciliation | Workspace | Bank Account Reconciliation | `/c/[companyId]/bank/[accountId]` | Import CSV statement, Review suggested/manual matches, Unmatch, View reconciliation statement report | `bank/[accountId]/page.tsx` |
| `FI/CO` | Contra vouchers | Register | Contra Vouchers List | `/c/[companyId]/contra-vouchers` | Filter status/date, Open detail, Navigate to New | `contra-vouchers/page.tsx` |
| `FI/CO` | Contra vouchers | Create | New Contra Voucher (`F4`) | `/c/[companyId]/contra-vouchers/new` | Create cash/bank transfer voucher | `contra-vouchers/new/page.tsx` |
| `FI/CO` | Contra vouchers | Detail | Contra Voucher Detail | `/c/[companyId]/contra-vouchers/[id]` | Edit draft, Submit, Approve, Reject, Cancel, Manage attachments | `contra-vouchers/[id]/page.tsx` |
| `FI/CO` | Multi-currency & Forex | Workspace | Foreign Currencies, Rates & Realized FX | `/c/[companyId]/currencies` | Add foreign currency, Maintain dated exchange rates, Post realized forex gain/loss journal | `currencies/page.tsx` |
| `FI/CO` | Assets | Register & Setup | Fixed Asset Register, Categories & Approvals | `/c/[companyId]/assets` | Switch Register/Categories/Approvals tabs, Create/Edit assets & categories (book + tax block rates), Approve/Reject pending asset transactions | `assets/page.tsx` |
| `FI/CO` | Assets | Detail | Fixed Asset Detail & Lifecycle | `/c/[companyId]/assets/[id]` | Request Capitalisation, Branch Transfer, Impairment, Disposal/Sale, Prospective Revision; Approve/Reject/Withdraw; View book entries, schedule & attachments | `assets/[id]/page.tsx` |
| `FI/CO` | Asset verification | Register | Physical Verification Sheets (`P2.10`) | `/c/[companyId]/asset-verifications` | Start count sheet per branch/location, Filter/list sheets, Open detail | `asset-verifications/page.tsx` |
| `FI/CO` | Asset verification | Detail | Asset Verification Count Sheet | `/c/[companyId]/asset-verifications/[id]` | Record Found (Good/Damaged/Idle/Obsolete + location) / Not found + remarks, Review summary, Complete (freeze), Cancel with reason | `asset-verifications/[id]/page.tsx` |
| `FI/CO` | Depreciation | Runs | Monthly Depreciation Runs | `/c/[companyId]/depreciation` | Prepare monthly depreciation run, Preview lines, Delete draft, Post (maker-checker), Reverse latest run | `depreciation/page.tsx` |
| `FI/CO` | Asset reports | Reports | Asset Register, Movement & Tax Block Reports | `/c/[companyId]/reports/assets` | Run As-at Asset Register, Period Depreciation/Movement Schedule, and Tax Block Depreciation; Export CSV/XLSX/PDF | `reports/assets/page.tsx` |
| `FI/CO` | *Planned* | *(Unlinked)* | Cost allocation cycles | *(Planned — no route)* | Not built | `frontend/src/lib/modules.ts` L53 |
| `FI/CO` | *Planned* | *(Unlinked)* | Profitability analysis (CO-PA) | *(Planned — no route)* | Not built | `frontend/src/lib/modules.ts` L54 |

### 2.3 `TAX` — Tax & Compliance (4 linked, 0 planned)

| Module | Main Menu | Submenu / View | Screen | Route | Actions | Source File |
|---|---|---|---|---|---|---|
| `TAX` | Tax setup | Configuration | GST Settings, Rate Slabs & TDS Sections | `/c/[companyId]/tax` | Configure GST enforcement/HSN digits/B2CL threshold/LUT/TDS rounding, Manage effective-dated GST slabs & TDS sections/rate periods | `tax/page.tsx` |
| `TAX` | TDS challans | Register | TDS Challans & Pending Summary | `/c/[companyId]/tds-challans` | Inspect pending-to-deposit TDS by month/section, List challans, Navigate to New/Detail | `tds-challans/page.tsx` |
| `TAX` | TDS challans | Create | New TDS Challan | `/c/[companyId]/tds-challans/new` | Record BSR code, challan serial, month, bank account & per-section deposit amounts | `tds-challans/new/page.tsx` |
| `TAX` | TDS challans | Detail | TDS Challan Detail | `/c/[companyId]/tds-challans/[id]` | Edit draft, Submit, Approve (maker-checker), Reject, Cancel (reverse), Print, Manage attachments | `tds-challans/[id]/page.tsx` |
| `TAX` | GST & TDS reports | Registers | Six-Tab GST & TDS Registers | `/c/[companyId]/reports/tax` | View Outward (GSTR-1 tables), HSN Summary, Inward, GST Reconciliation (vs 6 GL ledgers), TDS Payable, TDS Receivable; Export CSV/XLSX/PDF; Print | `reports/tax/page.tsx` |
| `TAX` | GST returns & 2B | Compliance | GSTR-1 JSON, GSTR-3B & GSTR-2B Reconciliation | `/c/[companyId]/reports/gst-compliance` | View GSTR-3B Table 3.1/4/RCM/TCS, Download GSTR-1 & GSTR-3B JSON, Export CSV/XLSX/PDF, Paste/run GSTR-2B CSV ITC matching | `reports/gst-compliance/page.tsx` |

### 2.4 `MM` — Procurement (14 linked, 0 planned)

| Module | Main Menu | Submenu / View | Screen | Route | Actions | Source File |
|---|---|---|---|---|---|---|
| `MM` | Suppliers | Master | Suppliers & Bank Accounts (`G3`) | `/c/[companyId]/suppliers` | Search/filter, Create/Edit supplier (GSTIN/PAN/treatment/TDS/payable ledger), Activate/deactivate, Open Supplier Bank modal (masked view, request change, maker-checker Approve/Reject) | `suppliers/page.tsx` (`SupplierBankModal.tsx`) |
| `MM` | Requisitions | Register | Purchase Requisitions List | `/c/[companyId]/purchase-requisitions` | Filter status/branch, Open detail, Navigate to New | `purchase-requisitions/page.tsx` |
| `MM` | Requisitions | Create | New Purchase Requisition | `/c/[companyId]/purchase-requisitions/new` | Create draft PR with line items/quantities | `purchase-requisitions/new/page.tsx` |
| `MM` | Requisitions | Detail | Purchase Requisition Detail | `/c/[companyId]/purchase-requisitions/[id]` | Edit draft, Submit, Approve (maker-checker), Reject, Close, Cancel, Create PO/RFQ, Manage attachments | `purchase-requisitions/[id]/page.tsx` |
| `MM` | Requests for quotation | Register | RFQs List (`P2.15`) | `/c/[companyId]/rfqs` | Filter status, Create RFQ from approved PR with supplier checklist & technical/price weights, Open detail | `rfqs/page.tsx` |
| `MM` | Requests for quotation | Detail | RFQ Evaluation & Award (`P2.15`) | `/c/[companyId]/rfqs/[id]` | Edit draft, Issue (`RFQ`), Print supplier-specific RFQ copy, Enter technical scores / declined flags, Review weighted ranking, Award with reason (raises draft PO), Cancel | `rfqs/[id]/page.tsx` |
| `MM` | Supplier quotations | Register | Supplier Quotations List | `/c/[companyId]/supplier-quotations` | Filter by requisition/supplier/status, Open detail or comparison | `supplier-quotations/page.tsx` |
| `MM` | Supplier quotations | Create | New Supplier Quotation | `/c/[companyId]/supplier-quotations/new` | Record supplier quote against PR with rates/GST/delivery days | `supplier-quotations/new/page.tsx` |
| `MM` | Supplier quotations | Detail | Supplier Quotation Detail | `/c/[companyId]/supplier-quotations/[id]` | Edit draft, Select/convert to PO, Cancel, Manage attachments | `supplier-quotations/[id]/page.tsx` |
| `MM` | Supplier quotations | Compare | Quotation Comparison Matrix | `/c/[companyId]/supplier-quotations/compare/[requisitionId]` | Side-by-side comparison of supplier quotes for a requisition, Select winning quote | `supplier-quotations/compare/[requisitionId]/page.tsx` |
| `MM` | Purchase contracts | Register | Purchase Contracts List | `/c/[companyId]/purchase-contracts` | Filter status/supplier, Open detail, Navigate to New | `purchase-contracts/page.tsx` |
| `MM` | Purchase contracts | Create | New Purchase Contract | `/c/[companyId]/purchase-contracts/new` | Create framework/rate contract with validity & agreed line terms | `purchase-contracts/new/page.tsx` |
| `MM` | Purchase contracts | Detail | Purchase Contract Detail | `/c/[companyId]/purchase-contracts/[id]` | Edit draft, Submit, Approve (maker-checker), Reject, Close, Cancel, Create PO release against contract | `purchase-contracts/[id]/page.tsx` |
| `MM` | Purchase orders | Register | Purchase Orders List | `/c/[companyId]/purchase-orders` | Filter status/supplier/branch, Open detail, Navigate to New | `purchase-orders/page.tsx` |
| `MM` | Purchase orders | Create | New Purchase Order | `/c/[companyId]/purchase-orders/new` | Create PO standalone, from PR, or from Purchase Contract with GST calculation | `purchase-orders/new/page.tsx` |
| `MM` | Purchase orders | Detail | Purchase Order Detail & Amendments (`P2.4`) | `/c/[companyId]/purchase-orders/[id]` | Edit draft, Submit, Approve (maker-checker + limit), Reject, Short-close, Cancel, Receive goods (GRN), Request/Approve/Reject/Withdraw versioned PO Amendments, Download PDF, Print, Manage attachments | `purchase-orders/[id]/page.tsx` (`PoAmendments.tsx`) |
| `MM` | Goods receipts | Register | Goods Receipts (GRN) List | `/c/[companyId]/goods-receipts` | Filter status/supplier/branch, Open detail, Navigate to New | `goods-receipts/page.tsx` |
| `MM` | Goods receipts | Create | New Goods Receipt (GRN) | `/c/[companyId]/goods-receipts/new` | Receive partial/full PO quantities into warehouse (batch/expiry/serial; auto-routes to quality stock if inspection required), Save & Post | `goods-receipts/new/page.tsx` |
| `MM` | Goods receipts | Detail | Goods Receipt Detail | `/c/[companyId]/goods-receipts/[id]` | Post draft, Cancel posted GRN (reverses stock & GRNI journal if uninvoiced/unconsumed), Print, Link to inspection lot & invoice | `goods-receipts/[id]/page.tsx` |
| `MM` | Supplier invoices | Register | Supplier Invoices List | `/c/[companyId]/supplier-invoices` | Filter status/match-state/supplier, Open detail, Navigate to New | `supplier-invoices/page.tsx` |
| `MM` | Supplier invoices | Create | New Supplier Invoice (`F9`) | `/c/[companyId]/supplier-invoices/new` | 3-way match against posted GRNs + direct expense lines, Duplicate-bill check, TDS auto-compute/waiver, Save draft or Save & post | `supplier-invoices/new/page.tsx` |
| `MM` | Supplier invoices | Detail | Supplier Invoice Detail | `/c/[companyId]/supplier-invoices/[id]` | Approve/Reject match exceptions (maker-checker), Post, Cancel (reverse), Navigate to Pay, Manage attachments | `supplier-invoices/[id]/page.tsx` |
| `MM` | Supplier payments | Register | Supplier Payments List | `/c/[companyId]/supplier-payments` | Filter status/supplier, Open detail, Navigate to New | `supplier-payments/page.tsx` |
| `MM` | Supplier payments | Create | New Supplier Payment (`F5`) | `/c/[companyId]/supplier-payments/new` | Record bank/cheque/UPI/cash payment allocated to open invoices or unallocated advance | `supplier-payments/new/page.tsx` |
| `MM` | Supplier payments | Detail | Supplier Payment & Advance Adjustments (`G4`) | `/c/[companyId]/supplier-payments/[id]` | Submit, Approve, Reject, Cancel (reverse), Adjust unallocated advance against later bills, Reverse adjustment with reason, Print/PDF, Manage attachments | `supplier-payments/[id]/page.tsx` (`AdvanceAdjustments.tsx`) |
| `MM` | Payment proposals | Register | Payment Proposals List (`P2.2`) | `/c/[companyId]/payment-proposals` | Filter status/branch, Open detail, Navigate to New | `payment-proposals/page.tsx` |
| `MM` | Payment proposals | Create | New Payment Proposal from Due Bills | `/c/[companyId]/payment-proposals/new` | Query due bills by cut-off/branch/supplier, Select bills & partial/full amounts, Create proposal | `payment-proposals/new/page.tsx` |
| `MM` | Payment proposals | Detail | Payment Proposal Approval & Execution | `/c/[companyId]/payment-proposals/[id]` | Submit, Approve (maker-checker + total limit), Reject, Execute batch (creates one posted payment per supplier atomically), Cancel, Link to created payments | `payment-proposals/[id]/page.tsx` |
| `MM` | Supplier reconciliation | Register | Vendor Reconciliations List (`P2.12`) | `/c/[companyId]/vendor-reconciliations` | Paste CSV/TSV supplier statement + closing balance, List reconciliations, Open detail | `vendor-reconciliations/page.tsx` |
| `MM` | Supplier reconciliation | Detail | Vendor Statement Reconciliation Workspace | `/c/[companyId]/vendor-reconciliations/[id]` | Auto-match by bill number & amount/date, Pin/clear manual matches, Inspect explained vs unexplained variance, Complete (freeze), Cancel | `vendor-reconciliations/[id]/page.tsx` |
| `MM` | Debit notes & returns | Register | Supplier Debit Notes List | `/c/[companyId]/supplier-debit-notes` | Filter status/supplier, Open detail, Navigate to New | `supplier-debit-notes/page.tsx` |
| `MM` | Debit notes & returns | Create | New Supplier Debit Note / Purchase Return | `/c/[companyId]/supplier-debit-notes/new` | Create price adjustment or stock return (takes from blocked stock first per `G2`) | `supplier-debit-notes/new/page.tsx` |
| `MM` | Debit notes & returns | Detail | Supplier Debit Note Detail | `/c/[companyId]/supplier-debit-notes/[id]` | Edit draft, Submit, Approve, Reject, Cancel (reverse), Manage attachments | `supplier-debit-notes/[id]/page.tsx` |
| `MM` | Landed cost | Register | Landed Cost Vouchers List | `/c/[companyId]/landed-costs` | Filter status, Open detail, Navigate to New | `landed-costs/page.tsx` |
| `MM` | Landed cost | Create | New Landed Cost Allocation | `/c/[companyId]/landed-costs/new` | Allocate freight/customs/duty costs across posted GRN lines by value or quantity | `landed-costs/new/page.tsx` |
| `MM` | Landed cost | Detail | Landed Cost Voucher Detail | `/c/[companyId]/landed-costs/[id]` | Edit draft, Post (revalues remaining stock & posts journal), Cancel (reverse), Manage attachments | `landed-costs/[id]/page.tsx` |
| `MM` | Supplier evaluation | Scorecard | Supplier Evaluation Scorecard | `/c/[companyId]/reports/supplier-scorecard` | Filter date range, View composite Grade (A–D: 50% OTD + 30% quality/returns + 20% match issues), Export CSV/XLSX/PDF, Print | `reports/supplier-scorecard/page.tsx` |

### 2.5 `SD` — Sales & Distribution (13 linked, 0 planned)

| Module | Main Menu | Submenu / View | Screen | Route | Actions | Source File |
|---|---|---|---|---|---|---|
| `SD` | Customers | Master | Customers & Salespersons | `/c/[companyId]/customers` | Search/filter, Create/Edit customer (GSTIN/PAN/place-of-supply/credit limit/receivable ledger/salesperson), Inspect live credit exposure, Manage salespersons | `customers/page.tsx` |
| `SD` | Price lists | Master | Sales & Purchase Price Lists | `/c/[companyId]/price-lists` | Create/Edit price lists, Effective dates, Customer/item/quantity pricing tiers & discounts | `price-lists/page.tsx` |
| `SD` | Quotations | Register | Sales Quotations List | `/c/[companyId]/quotations` | Filter status/customer, Open detail, Navigate to New | `quotations/page.tsx` |
| `SD` | Quotations | Create | New Sales Quotation | `/c/[companyId]/quotations/new` | Create quotation with line discounts, tax-inclusive toggle, GST & validity | `quotations/new/page.tsx` |
| `SD` | Quotations | Detail | Sales Quotation Detail | `/c/[companyId]/quotations/[id]` | Edit draft, Mark Sent, Convert to Sales Order, Mark Lost (reason), Cancel, Download PDF, Print | `quotations/[id]/page.tsx` |
| `SD` | Sales contracts | Register | Sales Contracts List | `/c/[companyId]/sales-contracts` | Filter status/customer, Open detail, Navigate to New | `sales-contracts/page.tsx` |
| `SD` | Sales contracts | Create | New Sales Contract | `/c/[companyId]/sales-contracts/new` | Create customer rate/quantity contract with validity | `sales-contracts/new/page.tsx` |
| `SD` | Sales contracts | Detail | Sales Contract Detail | `/c/[companyId]/sales-contracts/[id]` | Edit draft, Submit, Approve (maker-checker), Reject, Close, Cancel, Create Sales Order from contract | `sales-contracts/[id]/page.tsx` |
| `SD` | Sales orders | Register | Sales Orders List | `/c/[companyId]/sales-orders` | Filter status/customer/branch, Open detail, Navigate to New | `sales-orders/page.tsx` |
| `SD` | Sales orders | Create | New Sales Order | `/c/[companyId]/sales-orders/new` | Create SO standalone, from Quotation, or from Sales Contract | `sales-orders/new/page.tsx` |
| `SD` | Sales orders | Detail | Sales Order Detail | `/c/[companyId]/sales-orders/[id]` | Edit draft, Submit (credit-limit check), Approve/Reject (credit override + maker-checker), Short-close, Cancel, Create Delivery/Invoice, View hard reservations, Download PDF, Print, Attachments | `sales-orders/[id]/page.tsx` |
| `SD` | Deliveries | Register | Delivery Challans List | `/c/[companyId]/deliveries` | Filter status/customer/branch, Open detail, Navigate to New | `deliveries/page.tsx` |
| `SD` | Deliveries | Create | New Delivery Challan | `/c/[companyId]/deliveries/new` | Create delivery from approved SO (partial/full, warehouse, batch/FEFO, serial, transporter/LR) | `deliveries/new/page.tsx` |
| `SD` | Deliveries | Detail | Delivery Challan, Picking & Packing (`P2.5`) | `/c/[companyId]/deliveries/[id]` | Edit draft (unless pick/pack locked), Create/Confirm/Cancel Pick List, Add/Delete Packages (weights/marks), Print packing list & challan, Dispatch (issues stock + posts COGS), Confirm Delivery/POD, Cancel, Download PDF | `deliveries/[id]/page.tsx` (`DeliveryPacking.tsx`) |
| `SD` | Pick lists | Store Queue | Open & Picked Pick Lists Queue (`P2.5`) | `/c/[companyId]/pick-lists` | Filter open/picked/cancelled pick lists, Record picked quantities & bin used, Confirm picking, Link to delivery | `pick-lists/page.tsx` |
| `SD` | Sales invoices | Register | Sales Invoices List | `/c/[companyId]/sales-invoices` | Filter status/customer/branch, Open detail, Navigate to New | `sales-invoices/page.tsx` |
| `SD` | Sales invoices | Create | New Tax Invoice (`F8`) | `/c/[companyId]/sales-invoices/new` | Invoice from dispatched deliveries, approved SO, or direct income lines; tax-inclusive support; credit check | `sales-invoices/new/page.tsx` |
| `SD` | Sales invoices | Detail | Sales Tax Invoice & e-Invoice Detail | `/c/[companyId]/sales-invoices/[id]` | Edit draft, Approve/Reject credit hold, Post (`SI/` assigned + AR/GST journal), Cancel (reverse), Generate/Cancel IRN & e-Way Bill (provider-backed, readiness check + attempt log), Download PDF, Print GST Tax Invoice, Attachments | `sales-invoices/[id]/page.tsx` (`EInvoicePanel.tsx`, `TaxDocument.tsx`) |
| `SD` | Receipts | Register | Customer Receipts List | `/c/[companyId]/customer-receipts` | Filter status/customer, Open detail, Navigate to New | `customer-receipts/page.tsx` |
| `SD` | Receipts | Create | New Customer Receipt (`F6`) | `/c/[companyId]/customer-receipts/new` | Record bank/cheque/UPI/cash receipt, Allocate to invoices (or keep advance), Record customer-deducted TDS, Save & post | `customer-receipts/new/page.tsx` |
| `SD` | Receipts | Detail | Customer Receipt Detail | `/c/[companyId]/customer-receipts/[id]` | Post draft, Cancel (reverse), Download PDF, Print, Manage attachments | `customer-receipts/[id]/page.tsx` |
| `SD` | Collections and dunning | Workspace | Overdue Dunning Candidates & Runs (`P2.3`) | `/c/[companyId]/collections` | Filter as-of/branch/min-overdue/interval, Review eligible & held customers, Execute dunning run (levels 1–3), Browse recent reminders | `collections/page.tsx` |
| `SD` | Collections and dunning | Customer Log | Customer Collection Follow-Up Log | `/c/[companyId]/collections/customers/[id]` | Inspect overdue invoices, reminder history, broken promises; Log call/email/visit/promise-to-pay/dispute note | `collections/customers/[id]/page.tsx` |
| `SD` | Collections and dunning | Reminder Letter | Dunning Notice Detail & Print | `/c/[companyId]/collections/notices/[id]` | View snapshot vs current outstanding, Print level-worded letter, Cancel notice (approver + reason) | `collections/notices/[id]/page.tsx` |
| `SD` | Credit & debit notes | Register | Customer Credit & Debit Notes List | `/c/[companyId]/customer-notes` | Filter type/status/customer, Open detail, Navigate to New | `customer-notes/page.tsx` |
| `SD` | Credit & debit notes | Create | New Customer Credit / Debit Note | `/c/[companyId]/customer-notes/new` | Create against posted invoice (sales return restores stock & COGS; price/discount adjustment) | `customer-notes/new/page.tsx` |
| `SD` | Credit & debit notes | Detail | Customer Note Detail | `/c/[companyId]/customer-notes/[id]` | Edit draft, Submit, Approve (mandatory maker-checker on credit notes), Reject, Cancel (reverse), Download PDF, Print, Attachments | `customer-notes/[id]/page.tsx` |
| `SD` | Refunds | Register | Customer Refunds List | `/c/[companyId]/customer-refunds` | Filter status/customer, Open detail, Navigate to New | `customer-refunds/page.tsx` |
| `SD` | Refunds | Create | New Customer Refund | `/c/[companyId]/customer-refunds/new` | Refund customer advance or overpaid balance | `customer-refunds/new/page.tsx` |
| `SD` | Refunds | Detail | Customer Refund Detail | `/c/[companyId]/customer-refunds/[id]` | Edit draft, Submit, Approve, Reject, Cancel (reverse), Manage attachments | `customer-refunds/[id]/page.tsx` |
| `SD` | Retail POS | Counter | Retail Point-of-Sale Counter | `/c/[companyId]/pos` | Barcode/SKU scan & search, Cart pricing/discount/GST, Single-click checkout (stock issue + COGS + GST invoice + instant receipt), Print thermal/PDF receipt | `pos/page.tsx` |

### 2.6 `IM` — Inventory (11 linked, 1 planned)

| Module | Main Menu | Submenu / View | Screen | Route | Actions | Source File |
|---|---|---|---|---|---|---|
| `IM` | Items & warehouses | Masters | Items, Categories, Units, UoM Conversions & Warehouses | `/c/[companyId]/items` | Search/filter, Create/Edit stock/service items (batch/serial/inspection flags, reorder, GL ledgers), Manage categories, units, conversions & warehouses | `items/page.tsx` |
| `IM` | Stock adjustments | Register | Stock Adjustments List | `/c/[companyId]/stock-adjustments` | Filter kind/status/warehouse/work-order, Open detail, Navigate to New | `stock-adjustments/page.tsx` |
| `IM` | Stock adjustments | Create | New Stock Adjustment | `/c/[companyId]/stock-adjustments/new` | Create Opening/Receipt/Issue/Count adjustment; Supports blocked-stock write-off (`G2`) & Maintenance WO spares link (`G5`) | `stock-adjustments/new/page.tsx` |
| `IM` | Stock adjustments | Detail | Stock Adjustment Detail | `/c/[companyId]/stock-adjustments/[id]` | Edit draft, Submit, Approve (maker-checker + limit), Reject, Reverse posted adjustment, Cancel, Manage attachments | `stock-adjustments/[id]/page.tsx` |
| `IM` | Cycle counting | Plans & Sheets | ABC Cycle Count Plans, Due List & Count Sheets | `/c/[companyId]/cycle-counts` | Configure A/B/C count intervals per warehouse, View ABC due list, Create blind/visible count sheet | `cycle-counts/page.tsx` |
| `IM` | Cycle counting | Detail | Cycle Count Sheet Detail | `/c/[companyId]/cycle-counts/[id]` | Record counted quantities per line, Submit (auto-generates Count stock adjustment), Cancel | `cycle-counts/[id]/page.tsx` |
| `IM` | Stock transfers | Register | Stock Transfers List | `/c/[companyId]/stock-transfers` | Filter status/warehouse, Open detail, Navigate to New | `stock-transfers/page.tsx` |
| `IM` | Stock transfers | Create | New Stock Transfer | `/c/[companyId]/stock-transfers/new` | Create 1-step or 2-step (in-transit) inter-warehouse/inter-branch transfer | `stock-transfers/new/page.tsx` |
| `IM` | Stock transfers | Detail | Stock Transfer Detail | `/c/[companyId]/stock-transfers/[id]` | Edit draft, Post/Dispatch, Receive in-transit stock, Reverse/Cancel | `stock-transfers/[id]/page.tsx` |
| `IM` | Stock valuation | Valuation Report | Stock Summary & GL Reconciliation | `/c/[companyId]/inventory/stock-summary` | Filter as-of date/warehouse/category, Compare stock valuation vs inventory GL ledgers, Export CSV/XLSX/PDF, Print | `inventory/stock-summary/page.tsx` |
| `IM` | Movement ledger | Audit Trail | Item Stock Movement Ledger | `/c/[companyId]/inventory/movements` | Filter item/warehouse/date, View running quantity & value balance with stock type (`Free`/`Quality`/`Blocked`) & source document links, Export CSV/XLSX/PDF, Print | `inventory/movements/page.tsx` |
| `IM` | Availability | Stock Status | Warehouse Stock Availability & Reorder | `/c/[companyId]/inventory/availability` | View On Hand, In Quality (`G2`), Blocked (`G2`), Reserved (SO + PP + PM), Available, On Order & Reorder flags; Export CSV/XLSX/PDF; Print | `inventory/availability/page.tsx` |
| `IM` | Slow-moving stock | Aging Report | Slow-Moving & Non-Moving Stock | `/c/[companyId]/inventory/slow-moving` | Filter lookback window/warehouse, Identify dead/slow stock, Export CSV/XLSX/PDF, Print | `inventory/slow-moving/page.tsx` |
| `IM` | Batch expiry | Expiry Report | Batch Expiry & FEFO Watchlist | `/c/[companyId]/inventory/batch-expiry` | Filter expiry horizon/warehouse, View expired & expiring lots, Export CSV/XLSX/PDF, Print | `inventory/batch-expiry/page.tsx` |
| `IM` | Serial numbers | Traceability | Serial Number Register & History | `/c/[companyId]/inventory/serials` | Search/filter serials by item/status/warehouse, Inspect movement & service history | `inventory/serials/page.tsx` |
| `IM` | Safety stock & reorder points | Planning *(Shared w/ SCM, AI; switch `SCM`)* | Demand Forecast, Safety Stock & Reorder Application | `/c/[companyId]/supply-chain` | Configure lead time & safety stock policy, Review demand forecast, Apply computed reorder point to Item master | `supply-chain/page.tsx` |
| `IM` | *Planned* | *(Unlinked)* | Cycle counting of batch and serial items | *(Planned — no route)* | Workaround: use Stock Adjustment count | `frontend/src/lib/modules.ts` L121 |

### 2.7 `WM` — Warehouse (2 linked, 4 planned)

| Module | Main Menu | Submenu / View | Screen | Route | Actions | Source File |
|---|---|---|---|---|---|---|
| `WM` | Warehouse bins | Master | Warehouse Bins & Default Item Mapping | `/c/[companyId]/warehouse-bins` | Filter by warehouse, Create storage bins (zone/aisle/rack), Assign default bin per item (used by Pick Lists `P2.5`) | `warehouse-bins/page.tsx` |
| `WM` | Goods in transit | Inquiry | In-Transit Transfers Register | `/c/[companyId]/inventory/in-transit` | View dispatched 2-step stock transfers awaiting receipt, Drill to transfer detail, Print | `inventory/in-transit/page.tsx` |
| `WM` | *Planned* | *(Unlinked)* | Inbound putaway tasks | *(Planned — no route)* | Blocked by warehouse-level stock engine (needs per-bin stock) | `frontend/src/lib/modules.ts` L130 |
| `WM` | *Planned* | *(Unlinked)* | Picking and packing *(bin-level)* | *(Planned — no route)* | Note: Delivery-level Pick Lists & Packing exist in `SD` (`P2.5`); bin-level stock picking remains planned | `frontend/src/lib/modules.ts` L131 |
| `WM` | *Planned* | *(Unlinked)* | Handling units | *(Planned — no route)* | Not built | `frontend/src/lib/modules.ts` L131 |
| `WM` | *Planned* | *(Unlinked)* | Warehouse performance dashboard | *(Planned — no route)* | Needs putaway & picking task telemetry | `frontend/src/lib/modules.ts` L132 |

### 2.8 `PP` — Production Planning (8 linked, 2 planned)

| Module | Main Menu | Submenu / View | Screen | Route | Actions | Source File |
|---|---|---|---|---|---|---|
| `PP` | Bills of materials | Master *(Shared w/ PLM)* | Multi-Level BOMs & Routings | `/c/[companyId]/boms` | Create/Edit BOMs (circularity-checked `P2.6`), Manage routing operations per BOM, Set standard overhead, Toggle change control, Open revisions | `boms/page.tsx` |
| `PP` | Bills of materials | History | BOM Version History | `/c/[companyId]/boms/[id]/versions` | Inspect immutable revision snapshots & component diffs, Toggle PLM change control | `boms/[id]/versions/page.tsx` |
| `PP` | MRP planning | Engine | Multi-Level MRP Explosion (`P2.6`) | `/c/[companyId]/mrp` | Run low-level-coded multi-level MRP (up to 25 levels, open SO + dependent demand + released-order unissued components + reorder vs free/quality stock + open POs), Export CSV/XLSX | `mrp/page.tsx` |
| `PP` | Production orders | Register | Production Orders List | `/c/[companyId]/production-orders` | Filter status/branch (incl. On-Hold badge `G6`), Open detail, Navigate to New | `production-orders/page.tsx` |
| `PP` | Production orders | Create | New Production Order | `/c/[companyId]/production-orders/new` | Create order from BOM, planned quantity, branch, source/target warehouses & planned date | `production-orders/new/page.tsx` |
| `PP` | Production orders | Detail | Production Order Execution, Hold, Reservations & Variance | `/c/[companyId]/production-orders/[id]` | Release, Reserve/Release hard material reservations (`P2.16`), Put on hold / Resume / Reschedule (`G6`), Issue components (Dr WIP / Cr Inv), Record shop-floor confirmations, Complete (or single-step Backflush `P2.6` → FG or quality stock `G2`), View standard vs actual variance, Cancel (reverses), Attachments | `production-orders/[id]/page.tsx` (`ShopFloor.tsx`, `MaterialReservations.tsx`) |
| `PP` | Job work & ITC-04 | Subcontracting | Job Work Challans & GST ITC-04 | `/c/[companyId]/job-work` | Create & dispatch material to job worker, Receive finished goods (routes to quality stock if required `G2`), Export ITC-04 register | `job-work/page.tsx` |
| `PP` | Work centres | Master | Work Centres & Capacity | `/c/[companyId]/work-centres` | Create/Edit work centre (branch, hourly cost rate, daily capacity hours, active flag) | `work-centres/page.tsx` |
| `PP` | Standard costs | Costing | Standard Cost Roll-Up & Release (`P2.13`) | `/c/[companyId]/standard-costs` | Filter item/status, Run BOM+routing+overhead roll-up (up to 25 levels), Enter manual standard for bought-in items, Inspect cost-basis breakdown, Release (maker-checker `inventory.approve`), Cancel draft | `standard-costs/page.tsx` |
| `PP` | Production yield & WIP | Report | Production Yield & WIP Valuation (`P2.17`) | `/c/[companyId]/reports/production-yield` | Filter date/branch/groupBy (Item/Order), View yield %, plan attainment %, cost/good unit, open WIP orders & WIP ledger reconciliation; Export CSV/XLSX/PDF; Print | `reports/production-yield/page.tsx` |
| `PP` | Batch genealogy | Traceability | Forward & Backward Batch Genealogy (`P2.17`) | `/c/[companyId]/reports/batch-genealogy` | Select batch-tracked item, batch no & direction (Backward/Forward, up to 12 levels/300 batches), Follow production/supplier/customer chain, Export CSV/XLSX/PDF | `reports/batch-genealogy/page.tsx` |
| `PP` | *Planned* | *(Unlinked)* | Capacity planning | *(Planned — no route)* | Not built | `frontend/src/lib/modules.ts` L147 |
| `PP` | *Planned* | *(Unlinked)* | Production scheduling | *(Planned — no route)* | Not built | `frontend/src/lib/modules.ts` L147 |

### 2.9 `MES` — Shop Floor (MES) (1 linked, 1 planned)

| Module | Main Menu | Submenu / View | Screen | Route | Actions | Source File |
|---|---|---|---|---|---|---|
| `MES` | Shop-floor dashboard | Execution Hub | OEE, Utilisation, Downtime & Confirmations | `/c/[companyId]/shop-floor` | Filter date range, Inspect per-work-centre utilisation/availability/performance/quality/OEE & downtime reasons from operator confirmations, Drill to production orders | `shop-floor/page.tsx` |
| `MES` | *Planned* | *(Unlinked)* | Machine data integration | *(Planned — no route)* | Only from connected machines, never simulated | `frontend/src/lib/modules.ts` L151 |

### 2.10 `QM` — Quality (6 linked, 1 planned)

| Module | Main Menu | Submenu / View | Screen | Route | Actions | Source File |
|---|---|---|---|---|---|---|
| `QM` | Quality overview | Dashboard | Quality KPIs & Supplier Reject Summary | `/c/[companyId]/quality` | View acceptance %, open NCRs, overdue CAPAs, gauges due for calibration, reject % by supplier | `quality/page.tsx` |
| `QM` | Inspection lots | Register | Inspection Lots List (`IQC`/`IPQC`/`FQC`) | `/c/[companyId]/inspection-lots` | Filter status/origin, Create manual lot (Incoming GRN, In-process/Final Production, Other), Open detail | `inspection-lots/page.tsx` |
| `QM` | Inspection lots | Detail | Inspection Results, Usage Decision & Blocked Release (`G2`) | `/c/[companyId]/inspection-lots/[id]` | Record characteristic measurements vs limits, Record Usage Decision (accepted → free stock; rejected → blocked stock; deviation note on failed check), Release blocked stock back to free stock (`quality.manage` + reason), Raise NCR | `inspection-lots/[id]/page.tsx` |
| `QM` | Inspection plans | Master | Item Inspection Plans & Characteristics | `/c/[companyId]/inspection-plans` | Create/Edit per-item inspection plans with numeric tolerance limits or pass/fail checks | `inspection-plans/page.tsx` |
| `QM` | Non-conformances & CAPA | Register | NCRs List | `/c/[companyId]/ncrs` | Filter status/severity, Raise standalone or lot-linked NCR, Open detail | `ncrs/page.tsx` |
| `QM` | Non-conformances & CAPA | Detail | NCR Root Cause & CAPA Tracking | `/c/[companyId]/ncrs/[id]` | Record root cause & disposition, Add/Complete corrective & preventive actions, Close NCR (requires root cause, disposition & closed CAPAs), Cancel | `ncrs/[id]/page.tsx` |
| `QM` | Gauges & calibration | Register | Instruments & Calibration History | `/c/[companyId]/gauges` | Create/Edit gauge with calibration interval, Record pass/fail calibration certificates (immutable; failure flags out-of-calibration) | `gauges/page.tsx` |
| `QM` | Rejection rate | Report | Quality Rejection Rate Report (`P2.17`) | `/c/[companyId]/reports/rejection-rate` | Filter date/branch/groupBy (Supplier/Item/Origin), View rejected lots, qty, rejection % & NCR counts; Export CSV/XLSX/PDF; Print | `reports/rejection-rate/page.tsx` |
| `QM` | *Planned* | *(Unlinked)* | Sampling plans (AQL tables) | *(Planned — no route)* | Not built | `frontend/src/lib/modules.ts` L161 |

### 2.11 `PM` — Plant Maintenance (4 linked, 1 planned)

| Module | Main Menu | Submenu / View | Screen | Route | Actions | Source File |
|---|---|---|---|---|---|---|
| `PM` | Maintenance overview | Dashboard | Reliability KPIs (MTTR, MTBF, Downtime & Costs) | `/c/[companyId]/maintenance` | Filter date range, Inspect breakdowns, downtime, MTTR, MTBF, preventive compliance, labour, outside parts & issued spares cost per equipment | `maintenance/page.tsx` |
| `PM` | Equipment | Master | Equipment & Functional Locations | `/c/[companyId]/equipment` | Create/Edit equipment linked to branch, work centre & fixed asset | `equipment/page.tsx` |
| `PM` | Maintenance plans | Preventive | Interval Preventive Maintenance Plans | `/c/[companyId]/maintenance-plans` | Create/Edit interval-day PM plans, Generate due preventive work orders (`POST /maintenance/plans/generate`) | `maintenance-plans/page.tsx` |
| `PM` | Maintenance work orders | Register | Maintenance Work Orders List (`MWO`) | `/c/[companyId]/maintenance-orders` | Filter status/type, Raise breakdown/corrective work order, Open detail | `maintenance-orders/page.tsx` |
| `PM` | Maintenance work orders | Detail | Maintenance WO Execution, Spares, Reservations & GL Cost | `/c/[companyId]/maintenance-orders/[id]` | Start work, Reserve/Release hard spares (`P2.16`), Issue/Return spares via Stock Adjustment (`G5`), Complete (downtime/labour/outside parts), Raise draft GL cost journal (`P2.18`), Cancel | `maintenance-orders/[id]/page.tsx` (`MaterialReservations.tsx`, `MaintenanceCost.tsx`) |
| `PM` | *Planned* | *(Unlinked)* | Counter-based (running hours) maintenance | *(Planned — no route)* | Needs connected machine counters | `frontend/src/lib/modules.ts` L169 |

### 2.12 `SCM` — Supply Chain (2 linked, 2 planned)

| Module | Main Menu | Submenu / View | Screen | Route | Actions | Source File |
|---|---|---|---|---|---|---|
| `SCM` | Demand planning | Forecasting *(Shared w/ IM, AI)* | Demand History, Forecast, Safety Stock & Reorder | `/c/[companyId]/supply-chain` | Select 3-month MA or linear trend forecast, Configure item lead time & safety stock policy, View months of cover, Apply calculated reorder level | `supply-chain/page.tsx` |
| `SCM` | Lead-time monitoring | Analytics | Supplier Lead-Time & On-Time Report | `/c/[companyId]/lead-times` | Filter period, Inspect actual avg/min/max PO-to-GRN lead days, on-time %, items slower than planned | `lead-times/page.tsx` |
| `SCM` | *Planned* | *(Unlinked)* | Supplier collaboration portal | *(Planned — no route)* | Needs external supplier login portal | `frontend/src/lib/modules.ts` L175 |
| `SCM` | *Planned* | *(Unlinked)* | Sales and operations planning | *(Planned — no route)* | Not built | `frontend/src/lib/modules.ts` L175 |

### 2.13 `HR` — Human Resources (9 linked, 1 planned)

| Module | Main Menu | Submenu / View | Screen | Route | Actions | Source File |
|---|---|---|---|---|---|---|
| `HR` | Employees | Directory | Employees & Designations | `/c/[companyId]/employees` | Search/filter, Create/Edit employee & designations, Open detail | `employees/page.tsx` |
| `HR` | Employees | Detail | Employee Profile, Personal PII, Salary & History | `/c/[companyId]/employees/[id]` | Edit core & `hr.personal`-gated PII/PAN/UAN/ESI/bank fields, Record Exit/Reinstate, Manage leave balances, Maintain dated salary structures & costing rates, Preview monthly pay, View/download payslips & employment history | `employees/[id]/page.tsx` |
| `HR` | Leave & attendance | Workspace | Leave Applications, Monthly Attendance & Holidays | `/c/[companyId]/attendance` | Mark daily attendance, Submit/Approve/Reject/Cancel leave applications, Lock/Unlock monthly attendance for payroll, Configure holidays, week-offs & leave types | `attendance/page.tsx` |
| `HR` | Payroll | Workspace | Payroll Runs, Components, Advances & Reimbursements | `/c/[companyId]/payroll` | Prepare monthly payroll run, Maintain pay components (fixed/%/dated state slabs), Manage employee advances & reimbursements, Configure payroll GL settings, View component summary | `payroll/page.tsx` |
| `HR` | Payroll | Detail | Payroll Run Approval, Posting & Distribution | `/c/[companyId]/payroll/[id]` | Recalculate draft, Submit, Approve (maker-checker → branch GL journals), Record salary payments, Cancel (reverse), Export bank salary-transfer CSV, Email/print payslips | `payroll/[id]/page.tsx` (`payrollDistribution.tsx`) |
| `HR` | PF / ESI returns | Statutory | PF ECR & ESI Return Exports (`P2.11`) | `/c/[companyId]/statutory-returns` | Map company pay components to EPF/EPS/EDLI/ESI rules, Preview approved run with missing UAN/IP exceptions, Download EPFO ECR `.txt` & ESIC `.csv` (`hr.personal` + `payroll.view`) | `statutory-returns/page.tsx` |
| `HR` | Provisions | Register | Gratuity, Bonus & Leave Encashment Provisions | `/c/[companyId]/provisions` | Configure provision rules, Prepare period provision run, Export, Open detail | `provisions/page.tsx` |
| `HR` | Provisions | Detail | Provision Run Detail | `/c/[companyId]/provisions/[id]` | Delete draft, Post GL journal (maker-checker), Reverse, Export | `provisions/[id]/page.tsx` |
| `HR` | Full & final | Register | Full & Final Settlements List | `/c/[companyId]/final-settlements` | Filter status, Calculate settlement for exited employee, Open detail | `final-settlements/page.tsx` |
| `HR` | Full & final | Detail | Full & Final Settlement Detail | `/c/[companyId]/final-settlements/[id]` | Submit, Approve (maker-checker), Reject, Pay, Cancel, Export statement | `final-settlements/[id]/page.tsx` |
| `HR` | Shifts & roster | Scheduling | Shifts & Employee Roster | `/c/[companyId]/shifts` | Create/Edit shifts (incl. overnight & unpaid breaks), Assign non-overlapping employee roster periods | `shifts/page.tsx` |
| `HR` | Timesheets | Time Tracking *(Shared w/ PS)* | Weekly Employee Timesheets | `/c/[companyId]/timesheets` | Create/Edit Mon–Sun timesheet hours (project/WBS or general, max 24h/day, no overlap with leave), Submit, Approve/Reject (2nd person) | `timesheets/page.tsx` |
| `HR` | Training | Compliance | Training Courses & Certifications | `/c/[companyId]/training` | Create/Edit training courses with validity, Record employee completions, Void records, Track Valid/Expiring/Expired/Failed status | `training/page.tsx` |
| `HR` | *Planned* | *(Unlinked)* | Performance appraisals | *(Planned — no route)* | Not built | `frontend/src/lib/modules.ts` L189 |

### 2.14 `PLM` — Engineering (PLM) (2 linked, 1 planned)

| Module | Main Menu | Submenu / View | Screen | Route | Actions | Source File |
|---|---|---|---|---|---|---|
| `PLM` | Engineering changes | Register | Engineering Change Orders (ECO/ECN) List | `/c/[companyId]/engineering-changes` | Filter status, Draft ECO against current BOM revision, Open detail | `engineering-changes/page.tsx` |
| `PLM` | Engineering changes | Detail | ECO Component Diff, Approval & Implementation | `/c/[companyId]/engineering-changes/[id]` | Inspect Added/Removed/Changed diff, Submit, Approve/Reject (maker-checker `plm.approve`), Implement (snapshots old BOM & bumps revision; circularity-checked `P2.6`), Cancel | `engineering-changes/[id]/page.tsx` |
| `PLM` | BOM versions | Master *(Shared w/ PP; switch `PP`)* | BOM List & Version History | `/c/[companyId]/boms`, `/c/[companyId]/boms/[id]/versions` | Inspect revisions, Enable/disable BOM change control | `boms/page.tsx`, `boms/[id]/versions/page.tsx` |
| `PLM` | *Planned* | *(Unlinked)* | Document and drawing management | *(Planned — no route)* | Not built | `frontend/src/lib/modules.ts` L194 |

### 2.15 `PS` — Projects (2 linked, 1 planned)

| Module | Main Menu | Submenu / View | Screen | Route | Actions | Source File |
|---|---|---|---|---|---|---|
| `PS` | Projects & costing | Workspace | Projects, Milestones & Profitability P&L | `/c/[companyId]/projects` | Create/Edit projects, Add billing milestones, Inspect project profitability P&L, Export, Drill to WBS | `projects/page.tsx` |
| `PS` | Projects & costing | WBS | Work Breakdown Structure & Labour Roll-Up | `/c/[companyId]/projects/[id]/wbs` | Maintain up to 6-level WBS tree with budget hours/cost, View approved/pending timesheet hours & payroll-rate labour cost roll-up | `projects/[id]/wbs/page.tsx` |
| `PS` | Project timesheets | Time Tracking *(Shared w/ HR)* | Weekly Timesheets | `/c/[companyId]/timesheets` | Book weekly hours to Project + WBS element, Submit/Approve/Reject | `timesheets/page.tsx` |
| `PS` | *Planned* | *(Unlinked)* | Resource capacity planning | *(Planned — no route)* | Not built | `frontend/src/lib/modules.ts` L199 |

### 2.16 `TM` — Logistics (3 linked, 1 planned)

| Module | Main Menu | Submenu / View | Screen | Route | Actions | Source File |
|---|---|---|---|---|---|---|
| `TM` | Shipments & POD | Register | Transport Shipments List | `/c/[companyId]/shipments` | Filter status, Plan shipment combining dispatched deliveries of one branch, Open detail | `shipments/page.tsx` |
| `TM` | Shipments & POD | Detail | Shipment Dispatch & Proof of Delivery | `/c/[companyId]/shipments/[id]` | Dispatch (`InTransit` with vehicle/LR), Record Proof of Delivery (confirms all carried deliveries), Cancel (frees deliveries) | `shipments/[id]/page.tsx` |
| `TM` | Carriers | Master | Transporters & Couriers | `/c/[companyId]/carriers` | Create/Edit carriers (mode, GSTIN, active flag) | `carriers/page.tsx` |
| `TM` | Carrier performance | Analytics | Carrier Performance Report | `/c/[companyId]/transport-report` | View shipments count, on-time %, average transit days & freight per delivery | `transport-report/page.tsx` |
| `TM` | *Planned* | *(Unlinked)* | Route planning and load optimisation | *(Planned — no route)* | Not built | `frontend/src/lib/modules.ts` L205 |

### 2.17 `CRM` — Customer Service (3 linked, 1 planned)

| Module | Main Menu | Submenu / View | Screen | Route | Actions | Source File |
|---|---|---|---|---|---|---|
| `CRM` | CRM leads | Pipeline | Leads, Activities & Customer Conversion | `/c/[companyId]/crm` | Create/Edit leads (stage/value/probability), Log activities, Close Won/Lost, Convert lead to Customer master | `crm/page.tsx` |
| `CRM` | Service & AMC | Tickets | Customer Service Tickets | `/c/[companyId]/service-tickets` | Create/Edit/Resolve tickets, Auto-match covering active Service Contract by customer/item/serial (consumes visit allowance) | `service-tickets/page.tsx` |
| `CRM` | Service contracts | Register | Warranty & AMC Contracts List | `/c/[companyId]/service-contracts` | Filter status/expiry, Draft contract (visits, response SLA, covered items/serials), Open detail | `service-contracts/page.tsx` |
| `CRM` | Service contracts | Detail | Service Contract Detail | `/c/[companyId]/service-contracts/[id]` | Activate (maker-checker `sales.approve`, checks non-overlapping serial cover), Renew (drafts next period), Cancel | `service-contracts/[id]/page.tsx` |
| `CRM` | *Planned* | *(Unlinked)* | Field technician scheduling | *(Planned — no route)* | Not built | `frontend/src/lib/modules.ts` L213 |

### 2.18 `AI` — AI & Automation (2 linked, 2 planned)

| Module | Main Menu | Submenu / View | Screen | Route | Actions | Source File |
|---|---|---|---|---|---|---|
| `AI` | Business assistant | Rule-Based Q&A | In-App Business Assistant | `/c/[companyId]/assistant` | Ask permission- and branch-scoped questions across 10+ topics (approvals, AR/AP, stock, cash, profit, sales, contracts, shipments, maintenance), Draft idempotent Purchase Requisition for low-stock items (human submits/approves) | `assistant/page.tsx` |
| `AI` | Demand forecasting | Planning *(Shared w/ IM, SCM; switch `SCM`)* | Demand Forecasting | `/c/[companyId]/supply-chain` | 3-month MA / linear trend demand forecast | `supply-chain/page.tsx` |
| `AI` | *Planned* | *(Unlinked)* | Invoice and document extraction | *(Planned — no route)* | Needs company-approved AI service; none connected | `frontend/src/lib/modules.ts` L218 |
| `AI` | *Planned* | *(Unlinked)* | Free-form questions via a language model | *(Planned — no route)* | Only with approved service and data controls | `frontend/src/lib/modules.ts` L219 |

### 2.19 `RPT` — Reports (22 linked, 0 planned)

| Module | Main Menu | Submenu / View | Screen | Route | Actions | Source File |
|---|---|---|---|---|---|---|
| `RPT` | Trial balance | Financial | Trial Balance | `/c/[companyId]/reports/trial-balance` | Filter date/branch, Verify balanced debit/credit totals, Export CSV/XLSX/PDF, Print | `reports/trial-balance/page.tsx` |
| `RPT` | General ledger | Financial | Account Ledger & Drill-Down | `/c/[companyId]/reports/ledger` | Select account/date/branch, View opening/running/closing balance, Drill to source journal, Export CSV/XLSX/PDF, Print | `reports/ledger/page.tsx` |
| `RPT` | Cash and bank book | Financial | Day-Wise Cash & Bank Book (`P2.1`) | `/c/[companyId]/reports/cash-book` | Select Cash/Bank ledger & period (≤366d), View day-wise opening/receipts/payments/closing, Negative-cash day warning, Export CSV/XLSX/PDF, Print | `reports/cash-book/page.tsx` |
| `RPT` | Sales margin | Profitability | Gross Sales Margin Report (`P2.7`) | `/c/[companyId]/reports/sales-margin` | Group by Item/Customer/Invoice, Compare revenue vs pro-rata dispatch COGS net of returns/credit notes, Separate uncosted service revenue, Export CSV/XLSX/PDF, Print | `reports/sales-margin/page.tsx` |
| `RPT` | Standard cost variance | Costing | Purchase Price & Production Variance (`P2.13`) | `/c/[companyId]/reports/standard-cost-variance` | Filter date/branch, Compare GRN actual vs standard (PPV) and FG actual vs standard (production variance), Export CSV/XLSX/PDF, Print | `reports/standard-cost-variance/page.tsx` |
| `RPT` | Financial ratios | Analytics | Liquidity, Leverage, Profitability & Efficiency Ratios (`P2.8`) | `/c/[companyId]/reports/financial-ratios` | Filter period/branch, View formula, numerator, denominator & ratio (null/n/a on zero denominator), Export CSV/XLSX/PDF, Print | `reports/financial-ratios/page.tsx` |
| `RPT` | Profit & loss | Financial | Profit & Loss Statement | `/c/[companyId]/reports/profit-and-loss` | Filter period/branch, Drill to ledger, Export CSV/XLSX/PDF, Print | `reports/profit-and-loss/page.tsx` |
| `RPT` | Balance sheet | Financial | Balance Sheet | `/c/[companyId]/reports/balance-sheet` | Filter as-of date/branch, Verify Assets = Liabilities + Equity + Unclosed Profit, Export CSV/XLSX/PDF, Print | `reports/balance-sheet/page.tsx` |
| `RPT` | Cash flow | Financial | Indirect Cash Flow Statement | `/c/[companyId]/reports/cash-flow` | Filter period/branch, Operating/Investing/Financing breakdown & cash reconciliation, Export CSV/XLSX/PDF, Print | `reports/cash-flow/page.tsx` |
| `RPT` | Cost centre P&L | Controlling | Cost Centre P&L | `/c/[companyId]/reports/cost-centres` | Filter period/branch, Export CSV/XLSX/PDF | `reports/cost-centres/page.tsx` |
| `RPT` | Profit centre P&L | Controlling | Profit Centre Segment P&L | `/c/[companyId]/reports/profit-centres` | Filter period/branch, Reconcile segment + unassigned totals to P&L, Export CSV/XLSX/PDF | `reports/profit-centres/page.tsx` |
| `RPT` | Group consolidation | Group FI | Multi-Company Group Consolidation | `/c/[companyId]/reports/consolidation` | Select companies & period, Run intercompany-adjusted consolidated P&L & Balance Sheet | `reports/consolidation/page.tsx` |
| `RPT` | Budget vs actual | Controlling | Budget vs Actual Variance | `/c/[companyId]/reports/budget-vs-actual` | Select FY & branch, Compare approved budget vs posted actuals by ledger/month, Export CSV/XLSX/PDF, Print | `reports/budget-vs-actual/page.tsx` |
| `RPT` | Payables aging | AP | Payables Aging & Control Reconciliation | `/c/[companyId]/reports/supplier-aging` | Filter as-of date, Bucket 0–30/31–60/61–90/90+, Reconcile to AP control account, Export CSV/XLSX/PDF, Print | `reports/supplier-aging/page.tsx` |
| `RPT` | Supplier ledger | AP | Supplier Sub-Ledger Statement | `/c/[companyId]/reports/supplier-ledger` | Select supplier & dates, View running balance & drill to documents, Export CSV/XLSX/PDF, Print | `reports/supplier-ledger/page.tsx` |
| `RPT` | Received not invoiced | AP | GRNI Clearing Reconciliation | `/c/[companyId]/reports/grni` | Filter as-of date, Compare open GRNs against GL 2160 GRNI Clearing ledger, Export CSV/XLSX/PDF, Print | `reports/grni/page.tsx` |
| `RPT` | PO variance | Procurement | PO vs GRN vs Invoice Variance | `/c/[companyId]/reports/po-variance` | Filter date/supplier, Inspect quantity & price variances across P2P chain, Export CSV/XLSX/PDF, Print | `reports/po-variance/page.tsx` |
| `RPT` | Receivables aging | AR | Receivables Aging & Credit Limit Check | `/c/[companyId]/reports/customer-aging` | Filter as-of date, Bucket aging + credit-limit flags + AR control reconciliation, Export CSV/XLSX/PDF, Print | `reports/customer-aging/page.tsx` |
| `RPT` | Customer ledger | AR | Customer Sub-Ledger Statement | `/c/[companyId]/reports/customer-ledger` | Select customer & dates, View running balance & drill to documents, Export CSV/XLSX/PDF, Print | `reports/customer-ledger/page.tsx` |
| `RPT` | Sales register | Sales | Sales Register | `/c/[companyId]/reports/sales-register` | Filter dates, Group by Customer/Salesperson/Branch (credit notes negative), Export CSV/XLSX/PDF, Print | `reports/sales-register/page.tsx` |
| `RPT` | Pending orders | Sales | Pending Sales Orders | `/c/[companyId]/reports/pending-orders` | View undelivered & delivered-not-invoiced SO quantities & values, Export CSV/XLSX/PDF, Print | `reports/pending-orders/page.tsx` |
| `RPT` | Overdue interest | AR | Overdue Receivables Interest Calculation | `/c/[companyId]/reports/interest-calculation` | Filter as-of date & interest %, Calculate per-invoice overdue interest, Export CSV/XLSX/PDF | `reports/interest-calculation/page.tsx` |

### 2.20 `ADM` — Administration (8 linked, 0 planned)

| Module | Main Menu | Submenu / View | Screen | Route | Actions | Source File |
|---|---|---|---|---|---|---|
| `ADM` | Company setup | Configuration | Company, Branches, Departments, Cost Centres, FY/Periods & Security | `/c/[companyId]/settings` | Edit company profile/GSTIN/approval switches/price tolerance/valuation method/hard reservations; CRUD branches, departments, cost centres (with profit-centre mapping); Create FY, Close/Reopen periods, Close FY; Set company 2FA policy | `settings/page.tsx` (`security.tsx`) |
| `ADM` | Approval workflows | Release Strategies | Multi-Level Approval Workflows | `/c/[companyId]/workflows` | Create/Edit sequential role-based approval rules per document type (`Journal`, `PurchaseOrder`, `SupplierInvoice`, `SalesOrder`, `ProductionOrder`) & amount band | `workflows/page.tsx` |
| `ADM` | Bulk CSV import | Data Migration | Master Bulk CSV Import | `/c/[companyId]/import` | Download CSV templates (Items, Customers, Suppliers, Accounts), Upload/paste CSV, Dry-run validation, Atomic import | `import/page.tsx` |
| `ADM` | Tally import & export | Interop | Tally import & export | `/c/[companyId]/tally-xml` | Take over a Tally backup (check, compare balances, import), undo that import, load sample/upload Tally XML, Dry-run validate, Import masters atomically, Export Tally XML | `tally-xml/page.tsx` |
| `ADM` | Users & roles | RBAC | Company Users, Role Grants, Sessions & Custom Roles | `/c/[companyId]/users` | Add/Remove users, Assign branch-scoped roles, View/Revoke member sessions, Reset member 2FA; Create/Edit custom roles with 65 permissions & approval limits | `users/page.tsx` (`sessions.tsx`, `security.tsx`) |
| `ADM` | Audit log | Governance | Append-Only Audit Trail | `/c/[companyId]/audit` | Filter by record type (10 Phase-1 types in dropdown + URL query for any type/entityId), Paginate immutable audit log | `audit/page.tsx` |
| `ADM` | Module switches | Feature Toggles | Optional Module Switches | `/c/[companyId]/module-switches` | Toggle 8 optional modules (`PP`, `QM`, `PM`, `PLM`, `SCM`, `PS`, `TM`, `CRM`) per company (API-enforced `403 module.disabled`, audited) | `module-switches/page.tsx` |
| `ADM` | System health | Diagnostics | Server, Database, Migrations, Guards & Backup Health | `/c/[companyId]/system-health` | Inspect live health checks, PostgreSQL connection, integrity-guard count, backup/drill status; System Admins also see PG version, DB size & applied/pending migrations | `system-health/page.tsx` |

---

## 3. Proposed Mapping: 20 Existing Modules → 12 Core + 6 Optional Master ERP Baseline

The current sidebar groups screens into 20 SAP-inspired functional areas (`frontend/src/lib/modules.ts`). The table and diagram below map every existing module cleanly onto the **Master ERP Baseline (12 Core Modules + 6 Optional Modules)** without breaking any existing URL route or permission contract.

```mermaid
flowchart LR
  subgraph Existing["20 Existing VORNLO Modules (modules.ts)"]
    EXEC["EXEC (3)"]
    FICO["FI/CO (16)"]
    TAX["TAX (4)"]
    MM["MM (14)"]
    SD["SD (13)"]
    IM["IM (11)"]
    WM["WM (2)"]
    PP["PP (8)"]
    MES["MES (1)"]
    QM["QM (6)"]
    PM["PM (4)"]
    SCM["SCM (2)"]
    HR["HR (9)"]
    RPT["RPT (22)"]
    ADM["ADM (8)"]
    AI["AI (2)"]
    CRM["CRM (3)"]
    PS["PS (2)"]
    PLM["PLM (2)"]
    TM["TM (3)"]
  end

  subgraph Core["12 Core Baseline Modules"]
    M01["01 Executive Dashboard"]
    M02["02 Finance & Accounting"]
    M03["03 Procurement (MM)"]
    M04["04 Inventory & Warehouse"]
    M05["05 Sales & Distribution"]
    M06["06 Production Planning"]
    M07["07 Manufacturing Execution"]
    M08["08 Quality Management"]
    M09["09 Plant Maintenance"]
    M10["10 Human Resources"]
    M11["11 Reports & Analytics"]
    M12["12 Administration"]
  end

  subgraph Opt["6 Optional Baseline Modules"]
    O1["Opt-01 CRM (Built)"]
    O2["Opt-02 Projects (Built)"]
    O3["Opt-03 PLM (Built)"]
    O4["Opt-04 EHS (Absent)"]
    O5["Opt-05 DMS (Attachments Only)"]
    O6["Opt-06 Transport (Built)"]
  end

  EXEC --> M01
  AI --> M01
  FICO --> M02
  TAX --> M02
  MM --> M03
  SCM --> M03
  IM --> M04
  WM --> M04
  SD --> M05
  PP --> M06
  SCM --> M06
  MES --> M07
  PP --> M07
  QM --> M08
  PM --> M09
  HR --> M10
  RPT --> M11
  AI --> M11
  ADM --> M12
  CRM --> O1
  PS --> O2
  PLM --> O3
  TM --> O6
```

### 3.1 Mapping Table — 12 Core Modules

| Baseline Module | Mapped Existing Module(s) | Existing Linked Screens Included | Key Remaining Baseline Gaps (Post PR #16) |
|---|---|---|---|
| **Module 01: Executive Dashboard** | `EXEC` (+ `AI` Assistant) | `dashboard`, `modules`, `notifications`, `assistant` *(plus cross-links to `shop-floor`, `quality`, `maintenance`)* | Surface Production/Quality/Maintenance KPIs on main `dashboard`; Web unified Approvals Inbox (`/approvals` is Mobile-only today); configurable KPI builder. |
| **Module 02: Finance & Accounting** | `FI/CO` + `TAX` + financial `RPT` | All 16 `FI/CO` items (`journals`, `accruals`, `maintenance-costs`, `account-clearing`, `accounts`, `budgets`, `profit-centres`, `internal-orders`, `year-end`, `bank`, `contra-vouchers`, `currencies`, `assets`, `asset-verifications`, `depreciation`, `reports/assets`), all 4 `TAX` items, financial `RPT` (`trial-balance`, `ledger`, `cash-book`, `financial-ratios`, `profit-and-loss`, `balance-sheet`, `cash-flow`, `cost-centres`, `profit-centres`, `consolidation`, `budget-vs-actual`, `standard-cost-variance`) | Cost allocation cycles, CO-PA, sub-ledger-only period close, bank NEFT/RTGS payment files, live GST/bank provider adapters. |
| **Module 03: Materials Management / Procurement** | `MM` + `SCM` (Lead Times) + AP/MM `RPT` | All 14 `MM` items (`suppliers` + Bank modal, `purchase-requisitions`, `rfqs`, `supplier-quotations`, `purchase-contracts`, `purchase-orders` + Amendments, `goods-receipts`, `supplier-invoices`, `supplier-payments` + Advance Adjustments, `payment-proposals`, `vendor-reconciliations`, `supplier-debit-notes`, `landed-costs`, `reports/supplier-scorecard`), `lead-times`, AP/MM `RPT` (`supplier-aging`, `supplier-ledger`, `grni`, `po-variance`) | **Service Procurement & Service Entry Sheets (SES)**, emailing RFQs/PO amendments, supplier collaboration portal. |
| **Module 04: Inventory & Warehouse** | `IM` + `WM` | All 11 `IM` items (`items`, `stock-adjustments`, `cycle-counts`, `stock-transfers`, `inventory/stock-summary`, `movements`, `availability`, `slow-moving`, `batch-expiry`, `serials`, `supply-chain`) + 2 `WM` items (`warehouse-bins`, `inventory/in-transit`) | **True bin-level stock balances** (`stock_balances` is per warehouse), inbound putaway tasks, handling units, warehouse KPI dashboard, cycle count of batch/serial items, batch-aware quality hold. |
| **Module 05: Sales & Distribution** | `SD` + SD `RPT` | All 13 `SD` items (`customers`, `price-lists`, `quotations`, `sales-contracts`, `sales-orders`, `deliveries` + Pick/Pack, `pick-lists`, `sales-invoices` + e-Invoice, `customer-receipts`, `collections`, `customer-notes`, `customer-refunds`, `pos`) + SD `RPT` (`sales-margin`, `customer-aging`, `customer-ledger`, `sales-register`, `pending-orders`, `interest-calculation`) | Delivery scheduling board, enquiry → quotation conversion from CRM, automated dunning email/interest/credit-block, wave picking. |
| **Module 06: Production Planning** | `PP` + `SCM` (Demand Planning) | `boms` (+ versions), `mrp`, `production-orders`, `job-work`, `work-centres`, `standard-costs`, `supply-chain` | **Finite capacity planning & production scheduling board**, time-phased/lot-sized MRP auto-PR/PO conversion, S&OP. |
| **Module 07: Manufacturing Execution (MES)** | `MES` + `PP` execution/reports | `shop-floor`, `production-orders/[id]` (confirmations, hold/resume, backflush, variance), `reports/production-yield`, `reports/batch-genealogy` | Connected machine/IoT data ingestion (never simulated), separate rework orders, serial-level genealogy, shift-wise yield report. |
| **Module 08: Quality Management** | `QM` | All 6 `QM` items (`quality`, `inspection-lots` + quality/blocked stock release, `inspection-plans`, `ncrs`, `gauges`, `reports/rejection-rate`) | AQL sampling tables, supplier complaint workflow linked to NCR, PPM trend charts. |
| **Module 09: Plant Maintenance** | `PM` (+ `FI/CO` Maintenance Cost to GL) | All 4 `PM` items (`maintenance`, `equipment`, `maintenance-plans`, `maintenance-orders` + spares issue + reservations) + `maintenance-costs` | Counter-based (running-hours) maintenance plans. |
| **Module 10: Human Resources** | `HR` | All 9 `HR` items (`employees`, `attendance`, `payroll`, `statutory-returns`, `provisions`, `final-settlements`, `shifts`, `timesheets`, `training`) | Recruitment/ATS, Employee Self-Service (ESS), Performance appraisals, Form 24Q/16 & PT returns, salary IT regime computation, biometric/overtime integration. |
| **Module 11: Reports & Analytics** | `RPT` + module reports + `AI` | All 22 `RPT` items + 7 module-nested reports (`assets`, `tax`, `gst-compliance`, `supplier-scorecard`, `production-yield`, `batch-genealogy`, `rejection-rate`) + `transport-report` + `assistant` | Ad-hoc custom Report Builder, configurable executive KPI dashboards, approved LLM/OCR services. |
| **Module 12: Administration** | `ADM` | All 8 `ADM` items (`settings`, `workflows`, `import`, `tally-xml`, `users`, `audit`, `module-switches`, `system-health`) | **Static SoD conflict matrix**, custom document-numbering prefix UI, API key management, editable notification templates, background jobs/error log viewer, host backup status mount (`SEC-5`), multi-language i18n, `ModuleSwitches.cs` coverage for PR #15/#16 routes. |

### 3.2 Mapping Table — 6 Optional Modules

| Optional Baseline Module | Existing Module Code | API Module Switch (`ModuleSwitches.cs`) | Current Implementation State |
|---|---|---|---|
| **Optional 01: CRM & Customer Service** | `CRM` | `CRM` (`crm`, `service-contracts`) | **Built & switchable** (`crm`, `service-tickets`, `service-contracts`); Field technician scheduling planned. |
| **Optional 02: Project Management** | `PS` | `PS` (`projects`) | **Built & switchable** (`projects`, `projects/[id]/wbs`, shared `timesheets`); Resource capacity planning planned. |
| **Optional 03: Product Lifecycle (PLM)** | `PLM` | `PLM` (`engineering-changes`) | **Built & switchable** (`engineering-changes`, shared `boms` & `boms/[id]/versions`); Document & drawing management planned. |
| **Optional 04: Environment, Health & Safety (EHS)** | *(None)* | *(None)* | **Absent** — awaiting business approval before schema/UI investment. |
| **Optional 05: Document Management (DMS)** | *(Cross-cutting)* | *(None)* | **Attachments only** (`AttachmentsController` + `Attachments.tsx` on 18 document screens); folder taxonomy, versioned drawings, retention & OCR awaiting business approval. |
| **Optional 06: Logistics / Transport (TM)** | `TM` | `TM` (`transport`) | **Built & switchable** (`shipments`, `carriers`, `transport-report`); Route planning & load optimisation planned. |
