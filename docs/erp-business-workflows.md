# VORNLO ERP — Business Workflows & Document Lifecycle Specification

**Repository Baseline:** `dev/erp-master-build` at commit `bf2336f` (post PR #13 `G1–G6` and PR #14–#16 `P2.1–P2.18`)  
**Verified Codebase Surface:** ASP.NET Core 8 / EF Core 8 / PostgreSQL 16 — `36` controller files (`98` controller classes, `768` HTTP actions), `215` database tables across `64` EF Core migrations, and `127` active PostgreSQL triggers across `105` tables.  
**Verification Principle:** Every enum value, API route, GL account code, database trigger, idempotency rule, and gap documented below is verified directly against source files on disk. Unwired or unimplemented capabilities are explicitly labelled.

---

## 1. Universal Document Status Model & Control Framework

VORNLO enforces a uniform transactional lifecycle across financial, procurement, sales, inventory, manufacturing, quality, maintenance, and payroll documents. Documents never hard-delete once numbered or posted; corrections happen via **rejection back to Draft**, **cancellation with automated GL/stock reversal**, or **controlled amendment**.

### 1.1 Document Status Enum Catalog (Verified from `Rajex.Domain`)

| Domain | Entity / Table | Exact C# Enum | Exact Status Values | Allowed Transitions | Numbering Prefix & Timing | Approval Policy / Gate |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **FI / GL** | `Journal` (`journals`) | `JournalStatus` | `Draft`, `PendingApproval`, `Posted`, `Reversed`, `Cancelled` | `Draft → PendingApproval → Posted → Reversed`; `Draft → Posted` (if approval off); `PendingApproval → Draft` (Reject); `Draft/PendingApproval → Cancelled` | `JV` on **Post** (gap-free per branch/FY) | `Company.RequireJournalApproval` (default `true`); maker-checker + `ApprovalLimit` |
| **FI / GL** | `GlClearing` (`gl_clearings`) | `GlClearingStatus` | `Active`, `Reversed` | `Active → Reversed` | `GLC` on **Create** | `journal.post` (all-branch access); DB trigger auto-reopens cleared lines on reverse |
| **FI / GL** | `YearEndClosing` (`year_end_closings`) | `YearEndClosingStatus` | `PendingApproval`, `Posted`, `Rejected`, `Reversed` | `PendingApproval → Posted → Reversed`; `PendingApproval → Rejected` | Closing journals `JV` per branch | `Company.RequireJournalApproval`; maker-checker (`CreatedBy != Actor`) |
| **FI / Period** | `AccountingPeriod` / `FinancialYear` | `PeriodStatus`, `FinancialYearStatus` | `Open`, `Closed` | Period: `Open ↔ Closed` (while FY open); FY: `Open → Closed` (irreversible via API) | N/A | `period.close` (+ `fy.manage` for FY close); blocks if `PendingApproval` journals exist |
| **FI / Bank** | `ContraVoucher` (`contra_vouchers`) | `ContraStatus` | `Draft`, `PendingApproval`, `Posted`, `Cancelled` | `Draft → PendingApproval → Posted`; `PendingApproval → Draft`; `Draft/Pending/Posted → Cancelled` (reverses GL) | `CV` on **Create** | `Company.RequirePaymentApproval` (default `true`); maker-checker + `ApprovalLimit` |
| **FI / CO** | `InternalOrder` (`internal_orders`) | `InternalOrderStatus` | `Created`, `Released`, `TechnicallyComplete`, `Closed` | `Created → Released → TechnicallyComplete → Closed`; `TechnicallyComplete → Released` (Reopen) | User code | `accounts.manage`; postings only allowed while `Released` |
| **FI / Plan** | `Budget` (`budgets`) | `BudgetStatus` | `Draft`, `PendingApproval`, `Approved`, `Superseded` | `Draft → PendingApproval → Approved → Superseded`; `PendingApproval → Draft`; `Draft → Deleted` | Revision int (`>= 1`) | Maker-checker (`EnsureNotMaker`); revising approved budget creates new draft revision |
| **FI / Assets** | `FixedAsset` (`fixed_assets`) | `AssetStatus` | `Draft`, `Capitalised`, `Disposed` | `Draft → Capitalised → Disposed` (driven by posted `AssetTransaction`) | User code | Via `AssetTransaction` approval |
| **FI / Assets** | `AssetTransaction` (`asset_transactions`) | `AssetTransactionStatus` | `Pending`, `Posted`, `Rejected`, `Cancelled` | `Pending → Posted / Rejected / Cancelled` | N/A | Always requires `assets.approve` + maker-checker |
| **FI / Assets** | `DepreciationRun` (`depreciation_runs`) | `DepreciationRunStatus` | `Draft`, `Posted`, `Reversed` | `Draft → Posted → Reversed`; `Draft → Deleted` | `JV` per branch on Post | Maker-checker on `Post`; only latest posted run can be reversed |
| **FI / Assets** | `AssetVerification` (`asset_verifications`) | `AssetVerificationStatus` | `Open`, `Completed`, `Cancelled` | `Open → Completed / Cancelled` | `AV` on **Create** | Single open verification per branch (partial unique index) |
| **Tax / TDS** | `TdsChallan` (`tds_challans`) | `TdsChallanStatus` | `Draft`, `PendingApproval`, `Posted`, `Cancelled` | `Draft → PendingApproval → Posted`; `PendingApproval → Draft`; `*/Posted → Cancelled` | `TDS` on **Create** | `Company.RequirePaymentApproval`; maker-checker + `ApprovalLimit` |
| **MM / P2P** | `PurchaseRequisition` (`purchase_requisitions`) | `RequisitionStatus` | `Draft`, `PendingApproval`, `Approved`, `Rejected`, `Closed`, `Cancelled` | `Draft → PendingApproval → Approved → Closed`; `PendingApproval → Draft`; `Draft/Pending/Approved → Cancelled` | `PR` on **Create** | `Company.RequirePurchaseApproval` (default `true`); maker-checker |
| **MM / P2P** | `Rfq` (`rfqs`) | `RfqStatus` | `Draft`, `Issued`, `Awarded`, `Cancelled` | `Draft → Issued → Awarded`; `Draft/Issued → Cancelled` | `RFQ` on **Issue** | Requires `>= 2` invited suppliers; non-Rank-1 award requires written reason |
| **MM / P2P** | `SupplierQuotation` (`supplier_quotations`) | `SupplierQuotationStatus` | `Received`, `Selected`, `NotSelected`, `Cancelled` | `Received → Selected` (marks peer quotes `NotSelected`, creates Draft PO); `Received → Cancelled` | `SQ` on **Create** | One `Selected` quote per requisition (partial unique index) |
| **MM / P2P** | `PurchaseContract` (`purchase_contracts`) | `PurchaseContractStatus` | `Draft`, `PendingApproval`, `Active`, `Closed`, `Cancelled` | `Draft → PendingApproval → Active → Closed`; `PendingApproval → Draft`; `Draft/Pending/Active → Cancelled` | `PC` on **Create** | `Company.RequirePurchaseApproval`; maker-checker + `ApprovalLimit` |
| **MM / P2P** | `PurchaseOrder` (`purchase_orders`) | `PurchaseOrderStatus` | `Draft`, `PendingApproval`, `Approved`, `Closed`, `Cancelled` | `Draft → PendingApproval → Approved → Closed`; `PendingApproval → Draft`; `Draft/Pending/Approved → Cancelled` | `PO` on **Create** | `Company.RequirePurchaseApproval`; maker-checker + `ApprovalLimit` |
| **MM / P2P** | `PurchaseOrderAmendment` (`purchase_order_amendments`) | `PurchaseOrderAmendmentStatus` | `PendingApproval`, `Applied`, `Rejected`, `Withdrawn` | `PendingApproval → Applied / Rejected / Withdrawn` | Sequential `amendment_no` per PO | Always maker-checker + `ApprovalLimit`; one pending per PO; mutates PO via `txid_current()` |
| **MM / P2P** | `GoodsReceipt` (`goods_receipts`) | `ReceiptStatus` | `Draft`, `Posted`, `Cancelled` | `Draft → Posted → Cancelled` (reverses GRNI journal & stock); `Draft → Cancelled` | `GRN` on **Create** | Direct post by `purchase.receive`; cancel posted needs `purchase.approve` + reason |
| **MM / AP** | `SupplierInvoice` (`supplier_invoices`) | `SupplierInvoiceStatus` | `Draft`, `PendingApproval`, `Posted`, `Cancelled` | `Draft → Posted` (if clean match); `Draft → PendingApproval` (if `MatchStatus.Exception`); `PendingApproval → Posted / Draft`; `*/Posted → Cancelled` | `PI` on **Create** | 3-way match exception routes to `purchase.approve` + maker-checker + `ApprovalLimit` |
| **MM / AP** | `SupplierDebitNote` (`supplier_debit_notes`) | `DebitNoteStatus` | `Draft`, `PendingApproval`, `Posted`, `Cancelled` | `Draft → PendingApproval → Posted`; `PendingApproval → Draft`; `*/Posted → Cancelled` | `SDN` on **Create** | `Company.RequirePurchaseApproval`; maker-checker + `ApprovalLimit` |
| **MM / AP** | `SupplierBankAccount` (`supplier_bank_accounts`) | `SupplierBankStatus` | `Pending`, `Active`, `Rejected`, `Superseded` | `Pending → Active` (supersedes prior active); `Pending → Rejected` | N/A | Maker (`suppliers.bank`) ≠ Checker (`payments.approve`); DB check `decided_by <> requested_by` |
| **MM / AP** | `PaymentProposal` (`payment_proposals`) | `PaymentProposalStatus` | `Draft`, `PendingApproval`, `Approved`, `Executed`, `Cancelled` | `Draft → PendingApproval → Approved → Executed`; `PendingApproval → Draft`; `Draft/Pending/Approved → Cancelled` | `PP` on **Create** | `Company.RequirePaymentApproval`; maker-checker + `ApprovalLimit`; atomic execution |
| **MM / AP** | `SupplierPayment` (`supplier_payments`) | `PaymentStatus` | `Draft`, `PendingApproval`, `Posted`, `Cancelled` | `Draft → PendingApproval → Posted`; `PendingApproval → Draft`; `*/Posted → Cancelled` | `PV` on **Create** | `Company.RequirePaymentApproval`; maker-checker + `ApprovalLimit` |
| **MM / AP** | `SupplierAdvanceAdjustment` (`supplier_advance_adjustments`) | `AdvanceAdjustmentStatus` | `Active`, `Reversed` | `Active → Reversed` | N/A | Reverse requires `payments.approve` + reason |
| **MM / AP** | `VendorReconciliation` (`vendor_reconciliations`) | `VendorReconciliationStatus` | `Open`, `Completed`, `Cancelled` | `Open → Completed / Cancelled` | `VR` on **Create** | Immutable once `Completed` or `Cancelled` |
| **SD / O2C** | `SalesQuotation` (`sales_quotations`) | `QuotationStatus` | `Draft`, `Sent`, `Accepted`, `Lost`, `Cancelled` | `Draft → Sent → Accepted / Lost`; `Draft/Sent → Cancelled` | `QT` on **Create** | No approval gate; converts to Sales Order |
| **SD / O2C** | `SalesContract` (`sales_contracts`) | `SalesContractStatus` | `Draft`, `PendingApproval`, `Active`, `Closed`, `Cancelled` | `Draft → PendingApproval → Active → Closed`; `PendingApproval → Draft`; `*/Active → Cancelled` | `SC` on **Create** | `Company.RequireSalesOrderApproval`; maker-checker + `ApprovalLimit` |
| **SD / O2C** | `SalesOrder` (`sales_orders`) | `SalesOrderStatus` | `Draft`, `PendingApproval`, `Approved`, `Closed`, `Cancelled` | `Draft → PendingApproval → Approved → Closed`; `PendingApproval → Draft`; `*/Approved → Cancelled` | `SO` on **Create** | `Company.RequireSalesOrderApproval` (default `false`) **OR** credit-limit breach; maker-checker + `ApprovalLimit` |
| **SD / WM** | `PickList` (`pick_lists`) | `PickListStatus` | `Open`, `Picked`, `Cancelled` | `Open → Picked → Cancelled` (while delivery Draft); `Open → Cancelled` | `PK` on **Create** | Freezes draft delivery until confirmed in full or cancelled |
| **SD / O2C** | `Delivery` (`deliveries`) | `DeliveryStatus` | `Draft`, `Dispatched`, `Delivered`, `Cancelled` | `Draft → Dispatched → Delivered`; `Draft/Dispatched/Delivered → Cancelled` (if uninvoiced & not on shipment) | `DC` on **Create** | Dispatch issues stock + COGS GL; cancel dispatched needs `sales.approve` + reason |
| **SD / AR** | `SalesInvoice` (`sales_invoices`) | `SalesInvoiceStatus` | `Draft`, `PendingApproval`, `Posted`, `Cancelled` | `Draft → Posted` (under credit limit); `Draft → PendingApproval` (credit breach); `PendingApproval → Posted / Draft`; `*/Posted → Cancelled` | `SI` on **Post** (gap-free GST compliance) | Credit-limit override needs `sales.approve` + maker-checker + `ApprovalLimit` |
| **SD / AR** | `CustomerNote` (`customer_notes`) | `NoteStatus` | `Draft`, `PendingApproval`, `Posted`, `Cancelled` | Credit Note: `Draft → PendingApproval → Posted`; Debit Note: `Draft → Posted`; `*/Posted → Cancelled` | `CN` / `DN` on **Post** | Credit Notes **always** require maker-checker + `sales.approve`; Debit Notes post directly |
| **SD / AR** | `CustomerReceipt` (`customer_receipts`) | `CustomerReceiptStatus` | `Draft`, `Posted`, `Cancelled` | `Draft → Posted → Cancelled` | `RC` on **Create** | Direct post by `sales.receive`; cancel posted needs `sales.approve` + reason |
| **SD / AR** | `CustomerRefund` (`customer_refunds`) | `RefundStatus` | `Draft`, `PendingApproval`, `Posted`, `Cancelled` | `Draft → PendingApproval → Posted`; `PendingApproval → Draft`; `*/Posted → Cancelled` | `CR` on **Create** | `Company.RequirePaymentApproval`; maker-checker + `ApprovalLimit` |
| **SD / AR** | `DunningNotice` (`dunning_notices`) | `DunningNoticeStatus` | `Issued`, `Cancelled` | `Issued → Cancelled` | `RM` on **Run** | Levels `1 → 2 → 3`; cancel needs `sales.approve` + reason |
| **IM / WM** | `StockAdjustment` (`stock_adjustments`) | `StockAdjustmentStatus` | `Draft`, `PendingApproval`, `Posted`, `Cancelled` | `Draft → PendingApproval → Posted`; `PendingApproval → Draft`; `*/Posted → Cancelled` | `SA` on **Create** | `Company.RequireStockAdjustmentApproval` (default `true`); maker-checker + `ApprovalLimit` |
| **IM / WM** | `StockTransfer` (`stock_transfers`) | `StockTransferStatus` | `Draft`, `Posted`, `Cancelled`, `InTransit`, `Received` | OneStep: `Draft → Posted → Cancelled`; TwoStep: `Draft → InTransit → Received` (or `InTransit → Cancelled` if unreceived) | `ST` on **Create** | Shortage write-off in TwoStep requires `inventory.approve` + maker-checker |
| **IM / WM** | `LandedCostVoucher` (`landed_cost_vouchers`) | `LandedCostStatus` | `Draft`, `Posted`, `Cancelled` | `Draft → Posted → Cancelled` | `LC` on **Create** | Post requires `inventory.approve` + maker-checker |
| **IM / WM** | `CycleCount` (`cycle_counts`) | `CycleCountStatus` | `Open`, `Submitted`, `Cancelled` | `Open → Submitted` (spawns `Count` StockAdjustment); `Open → Cancelled` | `CC` on **Create** | Variance adjustment follows `StockAdjustment` approval rules |
| **IM / PP** | `MaterialReservation` (`material_reservations`) | `MaterialReservationStatus` | `Open`, `Closed` | `Open → Closed` | N/A | Requires `Company.HardStockReservations = true` |
| **PP / MES** | `ProductionOrder` (`production_orders`) | `ProductionOrderStatus` | `Draft`, `Released`, `InProgress`, `Completed`, `Cancelled` | `Draft → Released → InProgress → Completed`; `Released → Completed` (Backflush); `Any → Cancelled` (with reversal if started/completed) | `MO` on **Release** | `OnHold` toggle (`Hold`/`Resume`) on `Released`/`InProgress`; cancel started/completed needs `inventory.approve` |
| **PP / Cost** | `StandardCost` (`standard_costs`) | `StandardCostStatus` | `Draft`, `Released`, `Cancelled` | `Draft → Released / Cancelled` | N/A | Release needs `inventory.approve` + maker-checker (`CreatedBy != Actor`) |
| **PP / Subc.** | `JobWorkOrder` (`job_work_orders`) | `JobWorkStatus` | `Draft`, `Dispatched`, `PartiallyReceived`, `Completed`, `Cancelled` | `Draft → Dispatched → PartiallyReceived → Completed`; `Draft → Cancelled` | `JW` on **Create** | Dispatches raw stock to `1149 Stock with Job Worker` |
| **QM** | `InspectionLot` (`inspection_lots`) | `InspectionStatus` | `Open`, `Accepted`, `PartiallyAccepted`, `Rejected`, `Cancelled` | `Open → Accepted / PartiallyAccepted / Rejected / Cancelled` | `QL` on **Create** | Automatic lots created by GRN/Production; decision moves `Quality` stock bucket |
| **QM** | `NonConformance` / `CapaAction` | `NcrStatus`, `CapaStatus` | NCR: `Open`, `Closed`, `Cancelled`; CAPA: `Open`, `Done` | NCR: `Open → Closed / Cancelled` (all CAPAs must be `Done` to close) | `NCR` on **Create** | `quality.manage` |
| **PM** | `MaintenanceWorkOrder` (`maintenance_work_orders`) | `MaintenanceStatus` | `Open`, `InProgress`, `Completed`, `Cancelled` | `Open → InProgress → Completed`; `Open/InProgress → Cancelled` | `MWO` on **Create** | Cost journal raised post-completion as Draft Manual Journal |
| **HR / Pay** | `PayrollRun` (`payroll_runs`) | `PayrollRunStatus` | `Draft`, `PendingApproval`, `Approved`, `Cancelled` | `Draft → PendingApproval → Approved`; `PendingApproval → Draft`; `Draft/Pending/Approved → Cancelled` | `PAY-YYYY-MM` | Always maker-checker (`payroll.manage` ≠ `payroll.approve`); company-wide scope |
| **HR / Pay** | `SalaryPayment` (`salary_payments`) | `SalaryPaymentStatus` | `Posted`, `Cancelled` | `Posted → Cancelled` (reverses branch payment journals) | N/A | Post by `payroll.manage`; cancel by `payroll.approve` |
| **HR / Pay** | `ProvisionRun` (`provision_runs`) | `ProvisionRunStatus` | `Draft`, `Posted`, `Reversed` | `Draft → Posted → Reversed`; `Draft → Deleted` | `JV` per branch | Maker-checker on `Post` |
| **HR / Pay** | `FinalSettlement` (`final_settlements`) | `SettlementStatus` | `Draft`, `PendingApproval`, `Approved`, `Paid`, `Cancelled` | `Draft → PendingApproval → Approved → Paid`; `PendingApproval → Draft`; `*/Approved → Cancelled` | `JV` on Approve & Pay | Maker-checker (`payroll.manage` ≠ `payroll.approve`) |
| **HR / WF** | `Timesheet` (`timesheets`) | `TimesheetStatus` | `Draft`, `Submitted`, `Approved`, `Rejected` | `Draft → Submitted → Approved / Rejected`; `Rejected → Submitted` | Weekly per employee | `hr.approve` |
| **PLM** | `EngineeringChange` (`engineering_changes`) | `EngineeringChangeStatus` | `Draft`, `Submitted`, `Approved`, `Rejected`, `Implemented`, `Cancelled` | `Draft → Submitted → Approved → Implemented`; `Submitted → Rejected`; `Draft/Submitted/Approved → Cancelled` | `ECO` on **Create** | Maker-checker (`SubmittedBy != Actor`, `plm.approve`); optimistic `BaseRevision` check |
| **TM** | `Shipment` (`shipments`) | `ShipmentStatus` | `Planned`, `InTransit`, `Delivered`, `Cancelled` | `Planned → InTransit → Delivered`; `Planned/InTransit → Cancelled` | `SHP` on **Create** | Links to active `Delivery` rows (`shipment_deliveries` partial unique index) |
| **CRM** | `ServiceContract` (`service_contracts`) | `ServiceContractStatus` | `Draft`, `Active`, `Cancelled` | `Draft → Active → Cancelled`; `Active → Renew` (new contract) | `AMC` / `WRN` | `sales.create` |

---

### 1.2 Maker-Checker, Approval Limits & Multi-Level Workflow Gap

1. **Runtime Maker-Checker Enforcement (`EnsureNotMaker`):** Enforced in `25` services across Journals, Budgets, Contra Vouchers, TDS Challans, Stock Adjustments, Stock Transfer Shortages, Landed Cost, PR, PO, PO Amendments, Purchase Contracts, Supplier Invoices (match exceptions), Supplier Debit Notes, Supplier Bank Accounts (also enforced by PostgreSQL `CHECK (decided_by IS NULL OR decided_by <> requested_by)`), Payment Proposals, Supplier Payments, Sales Orders, Sales Contracts, Sales Invoices (credit overrides), Customer Credit Notes, Customer Refunds, Standard Cost Release, Asset Transactions, Depreciation Runs, Payroll Runs, Employee Advances, Provision Runs, Final Settlements, Engineering Changes (ECO), and Year-End Closings. Any attempt by `CreatedBy` or `SubmittedBy` to approve or reject throws `403 Forbidden` / `BusinessRuleException`.
2. **Per-User Monetary Approval Limits:** Stored on `user_company_roles` (`approval_limit`, `has_unlimited_approval`) and enforced via `PurchasingSupport.EnsureWithinLimit` / `SalesSupport.EnsureWithinLimit` / `JournalService.ApproveAsync`.
3. **Unified Approvals Inbox (`ApprovalInboxService`):** Surfaces `15` pending document kinds (`journals`, `purchase-requisitions`, `purchase-orders`, `supplier-invoices`, `supplier-payments`, `tds-challans`, `sales-orders`, `sales-invoices`, `customer-notes`, `stock-adjustments`, `leave`, `advances`, `reimbursements`, `asset-transactions`, `payroll`) through `GET/POST /api/v1/companies/{companyId}/approvals/*`, plus web-only pending counts for `budgets`, `depreciation`, `supplier-debit-notes`, `contra-vouchers`, `customer-refunds`, and `year-end`.
4. **Honest Gap — Multi-Step Release Strategy (`WorkflowService`) Wiring:** `WorkflowService` (`approval_workflows`, `approval_workflow_steps`, `document_approval_records`) is implemented with an append-only PostgreSQL trigger (`trg_document_approval_records_immutable`) and supports `Journal`, `PurchaseOrder`, `SupplierInvoice`, `SalesOrder`, and `ProductionOrder` via `/api/v1/companies/{companyId}/workflows/*`. **However**, `WorkflowService` is not injected into `JournalService`, `PurchaseOrderService`, `SupplierInvoiceService`, `SalesOrderService`, or `ManufacturingService`; actual posting/approval gates currently rely on single-step maker-checker + `UserCompanyRole.ApprovalLimit`, not multi-step workflow completion.

---

### 1.3 PostgreSQL Trigger Immutability Guards & Reversal Mechanics

VORNLO backs application-layer state machines with **`127` active PostgreSQL triggers across `105` tables** so that even direct SQL or defective application code cannot corrupt posted ledgers:

- **Ledger Immutability (`trg_journals_guard`, `trg_journal_lines_guard`, `trg_journals_auto_reverse_guard`):**
  - Journals must be inserted as `Draft`; only `Draft` journals can be deleted.
  - Transitioning to `Posted` validates in PostgreSQL: at least 2 lines, `sum(debit) = sum(credit) = total_debit = total_credit`, and the `journal_date` falls in an `Open` `accounting_periods` row of an `Open` `financial_years` row.
  - Once `Posted`, the ONLY permitted update is `status = 'Reversed'` with a non-null `reversed_by_id` while every header field remains identical. `Reversed` and `Cancelled` journals are permanently immutable.
  - `journal_lines` can only be inserted/updated/deleted while parent `journals.status = 'Draft'` and `line.company_id = journal.company_id`.
  - `auto_reverse_on` cannot change once a journal leaves `Draft`.
- **Append-Only Subledgers & Audit Trail (`rajex_audit_logs_append_only`, `rajex_guard_append_only`, `rajex_guard_collection_append_only`, `rajex_guard_approval_records`):**
  - `audit_logs` blocks `UPDATE`, `DELETE`, and `TRUNCATE` (`trg_audit_logs_append_only`, `trg_audit_logs_no_truncate`).
  - `stock_movements`, `stock_layer_consumptions`, `stock_movement_serials`, `stock_transfer_receipts`, `stock_transfer_receipt_lines`, `landed_cost_allocations`, `employment_events`, `leave_ledger`, `asset_book_entries`, `document_approval_records`, `dunning_notice_lines`, and `collection_notes` are strictly append-only.
- **Transaction-Scoped PO Amendment Guard (`rajex_po_amending` + `trg_purchase_orders_guard` + `trg_purchase_order_lines_guard`):**
  - Approved POs and their lines are immutable at the DB trigger level **except** inside the single PostgreSQL transaction that sets `purchase_order_amendments.status = 'Applied'` and `applied_txid = txid_current()`. `rajex_po_amending(po_id)` checks `a.applied_txid = txid_current()` to permit `amendment_no = OLD.amendment_no + 1`, line quantity/rate updates, and new line inserts only during that atomic transaction.
- **Pick-Pack Freeze Guard (`trg_pick_lists_guard`, `trg_pick_list_lines_guard`, `trg_delivery_packages_guard`, `trg_delivery_package_lines_guard`):**
  - Pick lists are never deleted; lines cannot change once status leaves `Open`; packages and package lines can only be inserted/updated/deleted while the parent `deliveries.status = 'Draft'`.
- **System-Journal Reversal Rule:** `JournalService.ReverseAsync` refuses manual reversal of any journal whose `SourceType != "ManualJournal"` (`journal.system_source`). Posted operational documents (`GRN`, `SupplierInvoice`, `SupplierPayment`, `Delivery`, `SalesInvoice`, `CustomerReceipt`, `StockAdjustment`, `ProductionOrder`, `PayrollRun`, `SalaryPayment`, etc.) must be cancelled via their own `/cancel` endpoint, which atomically reverses the system journal (`ReverseSystemJournalAsync`), reverses stock movements (`StockEngine.ReverseAsync`), restores upstream counters (`ReceivedQuantity`, `InvoicedQuantity`, `DeliveredQuantity`, reservations), and validates downstream blockers (e.g., cannot cancel a GRN that has been invoiced or included in a Landed Cost Voucher; cannot cancel a Sales Invoice with an active IRN/e-Way Bill or allocated receipts).
- **Idempotency & Concurrency:** `46` transactional tables store `idempotency_key` (sent via HTTP `Idempotency-Key` header) backed by unique `(company_id, idempotency_key)` indexes with `DbUpdateException` race-winner replay. `50` tables use PostgreSQL `xmin` optimistic concurrency (`Version`), and `39` services acquire deterministic `SELECT 1 ... FOR UPDATE` row locks (plus `FOR SHARE` on `accounting_periods` during journal posting vs `FOR UPDATE` on period close).

---

## 2. End-to-End Business Workflows

### Workflow A: Procure-to-Pay (P2P)

```mermaid
flowchart LR
    PR["1. Purchase Requisition (Draft -> Approved)"] --> RFQ["2. RFQ / Supplier Quotations (Weighted Eval & Award)"]
    PR --> PC["Optional: Purchase Contract (Active)"]
    RFQ --> PO["3. Purchase Order (Approved)"]
    PC --> PO
    PO -.-> POA["PO Amendment (txid_current Guard)"]
    POA -.-> PO
    PO --> GRN["4. Goods Receipt GRN (Dr Inv/Exp, Cr 2160 GRNI)"]
    GRN --> QM["If InspectionRequired: Auto Quality Lot (StockUse.Quality)"]
    GRN -.-> LCV["Optional: Landed Cost Voucher (Dr Inv/COGS, Cr 1146)"]
    GRN --> PI["5. Supplier Invoice (3-Way Match, Dr 2160 GRNI +/- 5210 PPV + GST, Cr 2110 AP + 2130 TDS)"]
    PI -.-> SDN["Optional: Supplier Debit Note (Return/Adjustment)"]
    PI --> PP["6. Payment Proposal (Batch Approval)"]
    PP --> PV["7. Supplier Payment (Dr 2110 AP, Cr 1121 Bank)"]
    PV -.-> ADV["Optional: Supplier Advance Adjustment"]
    PV --> VR["8. Vendor Statement Reconciliation & TDS Challan"]
```

| Step | Action | Exact API Endpoints | GL & Stock / Subledger Side Effects |
| :--- | :--- | :--- | :--- |
| **A1** | **Purchase Requisition** | `POST /api/v1/companies/{companyId}/purchase-requisitions` (`Idempotency-Key`)<br>`POST .../purchase-requisitions/{id}/submit` · `/approve` · `/reject` · `/cancel` | Non-posting. Tracks `ordered_quantity` per PR line. |
| **A2** | **RFQ & Quotation Evaluation (P2.14)** | `POST /api/v1/companies/{companyId}/rfqs` (`Idempotency-Key`)<br>`POST .../rfqs/{id}/issue` · `PUT .../rfqs/{id}/evaluation` · `GET .../rfqs/{id}/evaluation` · `POST .../rfqs/{id}/award`<br>`POST /api/v1/companies/{companyId}/supplier-quotations` · `/select` | Non-posting. Weighted score = `TechnicalScore × TechnicalWeight + (LowestTaxable / QuoteTaxable × 100) × (100 - TechnicalWeight)`. Awarding calls `SupplierQuotationService.SelectAsync`, creating a Draft PO. Non-Rank-1 award mandates a written reason. |
| **A3** | **Purchase Contract & PO** | `POST /api/v1/companies/{companyId}/purchase-contracts` · `/submit` · `/approve`<br>`POST /api/v1/companies/{companyId}/purchase-orders` (`Idempotency-Key`) · `/submit` · `/approve` · `/reject` · `/cancel` | Non-posting commitment. Tracks `received_quantity` and `invoiced_quantity` on `purchase_order_lines` (`CHECK invoiced <= received <= quantity`). |
| **A3b** | **PO Amendment (P2.3)** | `POST /api/v1/companies/{companyId}/purchase-orders/{id}/amendments` (`Idempotency-Key`)<br>`POST .../amendments/{amendmentId}/approve` · `/reject` · `/withdraw` | Non-posting. Maker-checker + `ApprovalLimit`. On approve, sets `applied_txid = txid_current()`, increments `purchase_orders.amendment_no`, updates PO lines (qty never `< received`; rate locked once received), and writes immutable `purchase_order_amendment_lines`. |
| **A4** | **Goods Receipt (GRN)** | `POST /api/v1/companies/{companyId}/goods-receipts` (`Idempotency-Key`)<br>`POST .../goods-receipts/{id}/post` · `/cancel` | **GL (`Source="GoodsReceipt"`):** `Dr` PO line account (`1140 Inventory` for stock items / expense account for non-stock) / `Cr 2160 GRNI Clearing` (with `PartyType.Supplier`) at PO rate.<br>**Stock:** `StockEngine.ReceiveAsync` into `warehouse_id` (FIFO layer + batch + serials). If `Item.InspectionRequired`, stock lands in `StockUse.Quality` and `QualityService.CreateAutomaticLotAsync` opens an `Incoming` `InspectionLot` (`QL`) in the same transaction. |
| **A4b** | **Landed Cost Voucher** | `POST /api/v1/companies/{companyId}/landed-costs` (`Idempotency-Key`) · `/post` · `/cancel` | Apportions freight/duty/insurance across GRN stock lines (by Value or Quantity). **Stock:** `StockEngine.RevalueAsync` adds value to on-hand stock/FIFO layer. **GL (`Source="LandedCost"`):** `Dr 1140 Inventory` (on-hand share) + `Dr 5100 COGS` (already-issued share) / `Cr 1146 Landed Cost Clearing` (or chosen charge account). |
| **A5** | **Supplier Invoice (3-Way Match)** | `POST /api/v1/companies/{companyId}/supplier-invoices` (`Idempotency-Key`)<br>`POST .../supplier-invoices/{id}/post` · `/approve` · `/reject` · `/cancel` | Hard 3-way checks: GRN posted, same supplier/branch, `invoiced_qty <= received_qty`. Soft checks (price outside `Company.PurchasePriceTolerancePercent`, GST rate or inter/intra-state mismatch) set `MatchStatus.Exception` and route to `PendingApproval` (maker-checker).<br>**GL (`Source="SupplierInvoice"`):** `Dr 2160 GRNI Clearing` (exact cleared accrual, zero rounding residue), `Dr/Cr 5210 Purchase Price Variance`, `Dr` direct expense lines, `Dr 1161/1162/1163 Input CGST/SGST/IGST` (plus `Cr 2121/2122/2123 Output GST` if `IsReverseCharge`), `Cr 2110 Trade Payables` (supplier party, net of TDS & RCM), `Cr 2130 TDS Payable` (if TDS applies). |
| **A5b** | **Supplier Debit Note** | `POST /api/v1/companies/{companyId}/supplier-debit-notes` (`Idempotency-Key`) · `/submit` · `/approve` · `/cancel` | Reduces posted bill payable, reverses GST & TDS proportionally, and for `PurchaseReturn` issues returned stock via `StockEngine.ReturnOutAsync` (supports `FromBlocked = true` for QC-rejected goods). |
| **A6** | **Supplier Bank Maker-Checker (G3)** | `POST /api/v1/companies/{companyId}/suppliers/{id}/bank-accounts`<br>`POST .../bank-accounts/{bankId}/approve` · `/reject` | Non-posting control. Request (`suppliers.bank`) → Approve (`payments.approve`, `decided_by <> requested_by`) supersedes previous active account. Masked to last 4 digits for users without `suppliers.bank`. |
| **A7** | **Payment Proposal (P2.1) & Supplier Payment** | `GET /api/v1/companies/{companyId}/payment-proposals/due-bills`<br>`POST .../payment-proposals` (`Idempotency-Key`) · `/submit` · `/approve` · `/execute` · `/cancel`<br>`POST /api/v1/companies/{companyId}/supplier-payments` (`Idempotency-Key`) · `/submit` · `/approve` · `/cancel` | Proposal locks bills (one live proposal per bill), gets single batch maker-checker approval, and `/execute` atomically creates and posts one `SupplierPayment` per supplier in one DB transaction.<br>**GL (`Source="SupplierPayment"`):** `Dr 2110 Trade Payables` (supplier party) / `Cr 1121 Bank` (or `1110 Cash`). Unallocated excess remains as supplier advance. |
| **A7b** | **Supplier Advance Adjustment (G4)** | `GET /api/v1/companies/{companyId}/supplier-payments/advances`<br>`POST .../supplier-payments/{id}/adjustments` (`Idempotency-Key`) · `/reverse` | Subledger allocation only (no GL journal — both advance payment and bill already sit in `2110 Trade Payables`). Locks `supplier_payments` then `supplier_invoices` (same lock order as payment posting to prevent deadlocks). |
| **A8** | **Vendor Recon (P2.9) & TDS Challan** | `POST /api/v1/companies/{companyId}/vendor-reconciliations` (`Idempotency-Key`) · `/lines/{lineId}/match` · `/complete`<br>`POST /api/v1/companies/{companyId}/tds-challans` (`Idempotency-Key`) · `/submit` · `/approve` | Vendor Recon matches external supplier statement lines to posted AP `journal_lines` (no GL posting). TDS Challan posts `Dr 2130 TDS Payable` / `Cr 1121 Bank`. |

- **Idempotency & Failure/Reversal Handling:** All transactional creations accept `Idempotency-Key`. Cancelling a posted `SupplierPayment` reverses its journal and reopens allocated invoices (blocked if active `SupplierAdvanceAdjustment` exists). Cancelling a posted `SupplierInvoice` requires zero active payments/advances/debit notes, reverses its journal, and restores `GoodsReceiptLine.InvoicedQuantity` & `PurchaseOrderLine.InvoicedQuantity`. Cancelling a posted `GoodsReceipt` requires zero invoiced qty, no live Landed Cost Voucher, and open/un-decided automatic quality lots, reversing both GRNI journal and `StockEngine` movements.
- **Honest Gap Callouts (P2P):**
  1. **No Service Entry Sheets (SES):** Service PO lines can be received through GRN (posting `Dr Expense / Cr GRNI` without stock) or billed directly on `SupplierInvoice`, but there is no dedicated Service Entry Sheet workflow with milestone/measurement-sheet acceptance.
  2. **No Live Bank Payment Execution:** `PaymentProposal.ExecuteAsync` posts ERP ledger payments (`SupplierPayment`), and `ChequePdfService` prints CTS-2010 cheques, but `IBankingProvider` is `UnconfiguredBankingProvider` — no host-to-host NEFT/RTGS/UPI bank transmission exists.
  3. **Duplicate-Bill Prevention Scope:** Enforced per `(company_id, supplier_id, normalized_number)` where `status <> 'Cancelled'`, preventing duplicate vendor invoice entry.

---

### Workflow B: Order-to-Cash (O2C)

```mermaid
flowchart LR
    CRM["Optional: CRM Lead (Convert)"] --> QT["1. Sales Quotation (Draft -> Sent -> Accepted)"]
    QT --> SO["2. Sales Order (Approved + Optional Hard Reservation)"]
    SC["Optional: Sales Contract (Active)"] --> SO
    SO --> PK["3. Pick List & Packages (Open -> Picked -> Packed)"]
    PK --> DC["4. Delivery Challan (Dispatch: Stock Issue + Dr 5100 COGS, Cr 1140 Inv)"]
    DC -.-> SHP["Optional: TM Shipment (InTransit -> Delivered)"]
    DC --> SI["5. Sales Invoice (Dr 1130 AR, Cr 4100 Sales + Output GST + 2135 TCS)"]
    SI -.-> EINV["E-Invoice / e-Way Bill Readiness (IGstPortalProvider Unconfigured)"]
    SI -.-> CN["Optional: Customer Credit/Debit Note"]
    SI --> RC["6. Customer Receipt (Dr 1121 Bank, Cr 1130 AR + Optional 1170 TDS Rec)"]
    RC -.-> RF["Optional: Customer Refund"]
    SI --> DUN["7. Dunning Run & Collection Notes (Levels 1-3)"]
```

| Step | Action | Exact API Endpoints | GL & Stock / Subledger Side Effects |
| :--- | :--- | :--- | :--- |
| **B1** | **CRM Lead & Sales Quotation / Contract** | `POST /api/v1/companies/{companyId}/crm/leads/{id}/convert`<br>`POST /api/v1/companies/{companyId}/quotations` (`Idempotency-Key`) · `/send` · `/lost` · `/cancel`<br>`POST /api/v1/companies/{companyId}/sales-contracts` (`Idempotency-Key`) · `/submit` · `/approve` | Non-posting. Price lists resolved via `GET .../price-lists/resolve` (quantity tiers, validity dates). |
| **B2** | **Sales Order & Hard Reservation** | `POST /api/v1/companies/{companyId}/sales-orders` (`Idempotency-Key`) · `/submit` · `/approve` · `/reject` · `/cancel`<br>`POST .../sales-orders/{id}/reserve-stock` | Locks `customers` row to verify credit limit (open AR + open SOs). Breach OR `Company.RequireSalesOrderApproval` routes to `PendingApproval` (maker-checker + `ApprovalLimit`). If `Company.HardStockReservations = true`, approval/reserve sets `sales_order_lines.reserved_quantity` under branch-wide `StockEngine.LockAsync`. |
| **B3** | **Pick List & Packing (P2.4)** | `POST /api/v1/companies/{companyId}/deliveries` (`Idempotency-Key`)<br>`POST .../deliveries/{id}/pick-list` (`Idempotency-Key`) · `POST .../pick-lists/{id}/confirm` · `/cancel`<br>`POST .../deliveries/{id}/packages` · `DELETE .../packages/{packageId}` · `GET .../deliveries/{id}/packing` | Non-posting warehouse execution. Once a live Pick List or any Package exists, draft `Delivery` cannot be edited (`PickingService.EnsureEditableAsync`). Dispatch is blocked if Pick List is still `Open` or if packing is started but incomplete. Pick List lines reference `items.default_bin_id` (or operator-selected `bin_id`) as picking hints. |
| **B4** | **Delivery Dispatch & POD / Shipment** | `POST /api/v1/companies/{companyId}/deliveries/{id}/dispatch` · `/confirm` · `/cancel`<br>`POST /api/v1/companies/{companyId}/transport/shipments` (`Idempotency-Key`) · `/dispatch` · `/deliver` | **Stock:** `StockEngine.IssueAsync` (Weighted Avg or FIFO, FEFO batches, `AllowExpired: false`, serials, respecting `StockReservationService.CheckDispatchAsync` when hard reservations are on).<br>**GL (`Source="Delivery"`):** `Dr 5100 Cost of Goods Sold` / `Cr 1140 Inventory`. Advances `SalesOrderLine.DeliveredQuantity`. `/confirm` records Proof of Delivery (`DeliveredOn`, `ReceivedBy`). |
| **B5** | **Sales Invoice (or Atomic POS Checkout)** | `POST /api/v1/companies/{companyId}/sales-invoices` (`Idempotency-Key`) · `/post` · `/approve` · `/reject` · `/cancel`<br>*(Retail POS shortcut)* `POST /api/v1/companies/{companyId}/pos/checkout` (`Idempotency-Key`) | Re-checks customer credit limit under row lock; breach holds in `PendingApproval` for maker-checker override. Assigns gap-free `SI` number on Post.<br>**GL (`Source="SalesInvoice"`):** `Dr 1130 Trade Receivables` (customer party) / `Cr 4100 Sales Revenue` (or line income ledger) / `Cr 2121/2122/2123 Output CGST/SGST/IGST` / `Cr 2135 TCS Payable` (if TCS applies).<br>**POS Checkout** atomically executes Stock Issue + COGS journal + Sales Invoice + Customer Receipt in a single transaction! |
| **B5b** | **E-Invoice & E-Way Bill** | `GET /api/v1/companies/{companyId}/sales-invoices/{id}/einvoice/readiness` · `/einvoice` · `/einvoice/log`<br>`POST .../einvoice/generate` · `/einvoice/cancel` · `/eway-bill/generate` · `/eway-bill/cancel` | Validates seller/buyer GSTIN, supply type (`B2B`/`SEZWP`/`SEZWOP`/`EXPWP`/`EXPWOP`), place of supply, HSN >= 4 digits, locks `sales_invoices` row, logs every call to `gst_portal_requests`. Active IRN or EWB blocks invoice cancellation. |
| **B5c** | **Customer Credit & Debit Notes** | `POST /api/v1/companies/{companyId}/customer-notes` (`Idempotency-Key`) · `/submit` · `/approve` · `/reject` · `/cancel` | Credit Notes **always** require maker-checker approval (`sales.approve`); Debit Notes post immediately. **GL:** Credit Note `Dr Revenue + Dr Output GST / Cr 1130 AR`; for `SalesReturn`, restores stock at original dispatch cost via `StockEngine.ReceiveAsync` (`Dr 1140 Inventory / Cr 5100 COGS`). |
| **B6** | **Customer Receipt & Refund** | `POST /api/v1/companies/{companyId}/customer-receipts` (`Idempotency-Key`) · `/post` · `/cancel`<br>`POST /api/v1/companies/{companyId}/customer-refunds` (`Idempotency-Key`) · `/submit` · `/approve` · `/cancel` | **GL (`Source="CustomerReceipt"`):** `Dr 1121 Bank/Cash` + optional `Dr 1170 TDS Receivable` (if customer deducted TDS) / `Cr 1130 Trade Receivables` (customer party). Unallocated balance remains on customer advance, refundable via `CustomerRefund` (`Dr 1130 AR / Cr Bank`). |
| **B7** | **Dunning & Collections (P2.2)** | `GET /api/v1/companies/{companyId}/dunning/candidates`<br>`POST .../dunning/runs` (`Idempotency-Key`) · `POST .../dunning/notices/{id}/cancel`<br>`GET .../dunning/customers/{customerId}` · `POST .../dunning/customers/{customerId}/notes` | Non-posting. Issues level `1 → 2 → 3` reminders (restarts at 1 after 90 quiet days), skips customers with an unexpired `CollectionNote(Kind=Promise)` or within `intervalDays`. Uses compound idempotency key `{key}:{customerId:N}` per customer. |

- **Idempotency & Failure/Reversal Handling:** Cancelling a posted `SalesInvoice` requires inactive IRN/EWB and zero active receipts/notes, reverses its revenue journal, and restores `DeliveryLine.InvoicedQuantity` & `SalesOrderLine.InvoicedQuantity`. Cancelling a dispatched `Delivery` requires uninvoiced lines and no active `ShipmentDelivery`, reverses both `StockEngine` issue and COGS journal, and restores `SalesOrderLine.ReservedQuantity` if hard reservations are active.
- **Honest Gap Callouts (O2C):**
  1. **No Live NIC/GSP E-Invoice/E-Way Bill Provider Connected:** `IGstPortalProvider` defaults to `UnconfiguredGstPortalProvider` (`gst_portal.not_configured`); readiness checks and logging work, but IRN/EWB numbers are never generated without wiring a licensed GSP adapter.
  2. **No Automated Dunning Email Dispatch:** `DunningService` explicitly states notices are not emailed automatically; operators print or send manually.
  3. **No Bin-Level Stock Deduction During Picking:** `PickListLine.BinId` records where to pick from, but `StockEngine.IssueAsync` deducts from warehouse-level `stock_balances (item_id, warehouse_id)`.

---

### Workflow C: Plan-to-Produce (P2M)

```mermaid
flowchart LR
    ECO["1. PLM Engineering Change (Draft -> Approved -> Implemented)"] --> BOM["2. BOM & Routing Revision (bom_revisions Snapshot)"]
    BOM --> MRP["3. Multi-Level MRP (Up to 25 Levels, Read-Only Plan)"]
    BOM --> STD["Optional: Standard Cost Roll-Up & Release (Benchmark Only)"]
    MRP -.-> MO["4. Production Order (Draft -> Released)"]
    MO -.-> RES["Optional: Hard Material Reservation (P2.16)"]
    MO -.-> HOLD["Hold / Resume / Reschedule (G6)"]
    MO --> ISS["5a. Material Issue (Dr 1148 WIP, Cr 1140 RM Inv)"]
    ISS --> CONF["6. Shop Floor Confirmations (Good/Scrap/Rework, Setup/Run/Downtime)"]
    CONF --> COMP["7. Production Completion (Dr 1140 FG Inv, Cr 1148 WIP + Overhead)"]
    MO --> BF["5b+7. One-Step Backflush Completion (P2.5)"]
    COMP --> QM["If InspectionRequired: Auto Final Quality Lot (StockUse.Quality)"]
    COMP --> RPT["8. Batch Genealogy, Yield/WIP, Rejection & Variance Reports (P2.17)"]
```

| Step | Action | Exact API Endpoints | GL & Stock / Subledger Side Effects |
| :--- | :--- | :--- | :--- |
| **C1** | **PLM Engineering Change & BOM Versioning** | `PUT /api/v1/companies/{companyId}/engineering-changes/boms/{bomId}/change-control`<br>`POST .../engineering-changes` · `/submit` · `/approve` · `/implement`<br>`POST /api/v1/companies/{companyId}/manufacturing/boms` · `PUT .../boms/{id}/routing` | When `Bom.ChangeControlled = true`, direct BOM edits are blocked. Implementing an approved ECO locks `boms`, checks `bom.Revision == eco.BaseRevision` and multi-level circularity (`ManufacturingService.LeadsTo`), snapshots the old BOM into `bom_revisions`, increments `bom.Revision`, and updates `bom_lines`. Existing MOs retain their copied `production_order_components`. |
| **C2** | **Multi-Level MRP (P2.5)** | `GET /api/v1/companies/{companyId}/manufacturing/mrp` | Read-only planning calculation (no DB writes). Assigns low-level codes (capped at `MrpMaxLevels = 25`), computes `Gross = Open SalesOrders + Dependent Parent BOM Demand + Open Released MO Component Demand + ReorderLevel`, nets against `OnHand (excl. Blocked) + OnOrderPO + OnOrderMO`, explodes shortages with BOM scrap %, and suggests `Manufacture` or `Purchase`. |
| **C3** | **Standard Cost Roll-Up & Release (P2.11)** | `POST /api/v1/companies/{companyId}/standard-costs/roll-up` (or `POST .../standard-costs` manual)<br>`POST .../standard-costs/{id}/release` · `/cancel`<br>`GET /api/v1/companies/{companyId}/reports/standard-cost-variance` | Rolls up material (own released standard → recursive BOM roll-up → moving average → last receipt), routing operation conversion (`(Setup/LotSize + RunPerUnit) × WorkCentre.CostRatePerHour / 60`), and BOM standard overhead. Maker-checker release (`inventory.approve`, `CreatedBy != Actor`). **Benchmark only** — posts no GL journal; stock stays at FIFO/Weighted Avg. |
| **C4** | **Production Order, Hold (G6) & Reservation (P2.16)** | `POST /api/v1/companies/{companyId}/manufacturing/orders` (`Idempotency-Key`) · `/release` · `/hold` · `/resume` · `/reschedule`<br>`POST /api/v1/companies/{companyId}/manufacturing/orders/{id}/reserve` | Scales BOM components with scrap % (`output_qty` ratio). `/release` assigns gap-free `MO` number. `/hold` blocks material issue, completion, and shop-floor confirmations until `/resume`. `/reserve` allocates free branch stock into `material_reservations` when `HardStockReservations = true`. |
| **C5** | **Material Issue (or One-Step Backflush P2.5)** | `POST /api/v1/companies/{companyId}/manufacturing/orders/{id}/issue`<br>*(Or via `/complete` with `Backflush: true`)* | Checks `MaterialReservationService.CheckIssueAsync` under branch-wide stock lock if hard reservations are on. **Stock:** `StockEngine.IssueAsync` raw materials from `SourceWarehouseId` (`AllowExpired: false`). **GL (`Source="ProductionIssue"`):** `Dr 1148 Work in Progress (Manufacturing)` / `Cr 1140 Inventory`. Backflush scales issue by `(CompletedQty + ScrapQty) / PlannedQty` (disallowed for serial-tracked components). |
| **C6** | **Shop Floor Confirmations (MES)** | `POST /api/v1/companies/{companyId}/manufacturing/orders/{orderId}/confirmations` (`Idempotency-Key`) · `POST .../confirmations/{id}/cancel`<br>`GET .../orders/{orderId}/variance` · `GET .../manufacturing/shop-floor` | Records `GoodQuantity`, `ScrapQuantity`, `ReworkQuantity`, `SetupMinutes`, `RunMinutes`, `DowntimeMinutes` + `DowntimeReason` per routing operation / work centre. Computes retrospective Availability, Performance, Quality, OEE, Utilisation, and Order Conversion Variance (management metrics only; no GL posting). |
| **C7** | **Finished Goods Completion & Subcontracting** | `POST /api/v1/companies/{companyId}/manufacturing/orders/{id}/complete` · `/cancel`<br>*(Subcontracting)* `POST /api/v1/companies/{companyId}/job-work` · `/dispatch` · `/receive` · `GET .../itc04` | **Stock:** `StockEngine.ReceiveAsync` finished goods at `TotalProductionCost = ActualMaterialCost + OverheadCost` (into `StockUse.Quality` + auto `Final` `InspectionLot` if `InspectionRequired`).<br>**GL (`Source="ProductionReceipt"`):** `Dr 1140 FG Inventory` / `Cr 1148 WIP` (`ActualMaterialCost`) + `Cr OverheadAccountId` (`OverheadCost`). Closes open `material_reservations`.<br>**Job Work:** Dispatch posts `Dr 1149 Stock with Job Worker / Cr 1140 Inventory`; Receipt posts `Dr 1140 FG / Cr 1149 + Processing Charges`. |
| **C8** | **Manufacturing Reports (P2.17)** | `GET /api/v1/companies/{companyId}/reports/batch-genealogy`<br>`GET .../reports/production-yield` · `GET .../reports/rejection-rate` | Traces forward/backward component-to-finished batch genealogy directly from unreversed `stock_movements`, calculates yield & open WIP balances, and aggregates inspection rejection rates. |

- **Idempotency & Failure/Reversal Handling:** Order creation and shop-floor confirmations accept `Idempotency-Key`. Cancelling an `InProgress` or `Completed` MO requires `inventory.approve` + reason, cancels open automatic quality lots (blocked if QC decided/results entered/NCR raised), reverses FG receipt movements then RM issue movements via `StockEngine.ReverseAsync`, reverses both `CompletionJournalId` and `IssueJournalId`, and closes reservations.
- **Honest Gap Callouts (P2M):**
  1. **No Finite Capacity Scheduling / Production Calendar:** `work_centres` has `capacity_hours_per_day` for retrospective utilisation/OEE reporting only; there are no shift-capacity slots, Gantt scheduling engine, or bottleneck leveling.
  2. **Read-Only MRP:** `GET /manufacturing/mrp` produces recommendations but has no one-click action to generate Draft PRs or Draft Production Orders from shortage rows.
  3. **No GL Variance Posting for Standard Cost or Routing Conversion:** Standard Cost Variance and Shop Floor Conversion Variance are analytical reports; WIP clears strictly at actual material cost + entered overhead.
  4. **No Live Machine / PLC / IoT Data:** All confirmations and downtime events are manually entered (`ShopFloorService.DataSource`).

---

### Workflow D: Inventory-to-Accounting (IM/WM → GL)

```mermaid
flowchart TD
    DOCS["Stock-Moving Documents (GRN, Delivery, POS, MO Issue/Receipt, JobWork, Adjustments, Transfers, Returns, LandedCost)"] --> LOCK["StockEngine.LockAsync (Deterministic ItemId+WarehouseId FOR UPDATE)"]
    LOCK --> VAL{"Company.InventoryValuationMethod"}
    VAL -->|WeightedAverage| WA["Moving Average Cost (balance.value / balance.quantity)"]
    VAL -->|Fifo| FIFO["FIFO Cost Layers (stock_layers + stock_layer_consumptions)"]
    WA --> MOV["Append-Only stock_movements + stock_batches + serial_numbers"]
    FIFO --> MOV
    MOV --> GL["JournalService.PostSystemJournalAsync (Same DB Transaction)"]
    MAN["Manual Journal Entry"] -.->|"Blocked by EnsureNoInventoryLedgerAsync"| GUARD["Refused on 1140 Inventory & 1145 GoodsInTransit"]
```

| Sub-Flow | Exact API Endpoints | Stock Engine Action | Exact GL Posting |
| :--- | :--- | :--- | :--- |
| **Opening Stock** | `POST /api/v1/companies/{companyId}/stock-adjustments` (`Kind=Opening`, `Idempotency-Key`) · `/submit` · `/approve` | `ReceiveAsync` at entered `UnitCost` | `Dr 1140 Inventory` / `Cr 3300 Opening Balance Adjustment` |
| **Receipt / Issue Adjustment** | `POST /api/v1/companies/{companyId}/stock-adjustments` (`Kind=Receipt/Issue`) · `/submit` · `/approve` | `ReceiveAsync` or `IssueAsync` (supports `FromBlocked=true` for QC scrap; `MaintenanceWorkOrderId` for PM spares) | Receipt: `Dr 1140 Inv / Cr OffsetAccount`; Issue: `Dr OffsetAccount (or 5110 Inv Adj) / Cr 1140 Inv`. Offset cannot be Control/Tax/Inventory/RetainedEarnings. |
| **Cycle Count (ABC)** | `PUT .../cycle-counts/plans/{warehouseId}` · `GET .../cycle-counts/due`<br>`POST .../cycle-counts` (`Idempotency-Key`) · `PUT .../counts` · `POST .../submit` | Ranks warehouse items A (80%)/B (15%)/C (5%) by 12-month issue value. `/submit` spawns a `StockAdjustment(Kind=Count)` | Surplus: `Dr 1140 Inv / Cr 5110 Inventory Adjustments`; Shortage: `Dr 5110 Inventory Adjustments / Cr 1140 Inv`. |
| **One-Step Stock Transfer** | `POST /api/v1/companies/{companyId}/stock-transfers` (`Mode=OneStep`, `Idempotency-Key`) · `/post` · `/cancel` | `IssueAsync` from source warehouse → `ReceiveAsync` into destination warehouse at identical carrying cost | **No GL Journal** (same inventory ledger total unchanged). |
| **Two-Step Stock Transfer** | `POST .../stock-transfers` (`Mode=TwoStep`) · `/post` (Dispatch) · `/receive` (`Idempotency-Key`) · `/write-off-shortage`<br>`GET .../inventory/in-transit` | Dispatch: `IssueAsync(ToTransit=true)` (serials → `InTransit`).<br>Receive (partial/full): `ReceiveAsync(SerialsInTransit=true)`. | Dispatch: `Dr 1145 Goods in Transit / Cr 1140 Inventory` (source branch).<br>Receive: `Dr 1140 Inventory / Cr 1145 Goods in Transit` (dest branch).<br>Shortage write-off (maker-checker `inventory.approve`): `Dr 5110 Inv Adj / Cr 1145 Goods in Transit`. |
| **Landed Cost Revaluation** | `POST /api/v1/companies/{companyId}/landed-costs` (`Idempotency-Key`) · `/post` · `/cancel` | `RevalueAsync` (zero-qty value-only `StockMovement`; updates `stock_balances.value` and FIFO `stock_layers.remaining_value`) | `Dr 1140 Inventory` (on-hand ratio) + `Dr 5100 COGS` (issued ratio) / `Cr 1146 Landed Cost Clearing`. |

- **Anti-Drift Controls:** `JournalService.EnsureNoInventoryLedgerAsync` blocks manual journals from touching any account with `AccountSubtype.Inventory` or `AccountSubtype.GoodsInTransit`. `trg_companies_valuation` prevents changing `InventoryValuationMethod` once stock movements exist. `trg_items_stock` prevents changing an item's type/tracking/inventory account once stock has moved.
- **Reversal Guard:** `StockEngine.ReverseAsync` blocks reversal of an inward receipt if its FIFO layer has been partially consumed, batch qty dropped below receipt qty, serial left warehouse, or `StockUse.Quality` stock has already received a usage decision (`stock.reversal_blocked`). Landed-cost reversal (`ReverseRevaluationAsync`) is allowed only if zero subsequent stock movements occurred for that `(item_id, warehouse_id)`.
- **Honest Gap Callouts (IM/WM):**
  1. **No Bin-Level Stock Ledger:** `warehouse_bins` stores Zone/Aisle/Rack/Bin metadata and links only to `items.default_bin_id` and `pick_list_lines.bin_id`. `stock_balances` and `stock_movements` are strictly `(item_id, warehouse_id)` — bin-to-bin transfers and multi-bin stock quantities for one SKU do not exist yet.
  2. **Cycle Counting Excludes Batch/Serial Items:** `CycleCountService.DueAsync` explicitly skips `TrackBatch` and `TrackSerial` items (documented in code: count them via manual `StockAdjustment`).

---

### Workflow E: Quality-to-Release (QM → IM / PP / MM)

```mermaid
flowchart LR
    PLAN["1. Item Inspection Plan (Measured Limits / Pass-Fail)"] -.-> LOT
    GRN["GRN Post (InspectionRequired=true)"] -->|"StockUse.Quality + Auto QL"| LOT["2. Inspection Lot (Open, HeldQuantity)"]
    MO["Production Complete (InspectionRequired=true)"] -->|"StockUse.Quality + Auto QL"| LOT
    LOT --> RES["3. Record Characteristic Results (Auto Pass/Fail)"]
    RES --> DEC["4. Usage Decision (Accepted / PartiallyAccepted / Rejected)"]
    DEC -->|"Accepted Qty"| UNR["StockEngine.ChangeUse: Quality -> Unrestricted (Free for Issue/Sale)"]
    DEC -->|"Rejected Qty"| BLK["StockEngine.ChangeUse: Quality -> Blocked"]
    BLK --> DISP1["Release Blocked (Concession/Rework -> Unrestricted)"]
    BLK --> DISP2["Scrap (StockAdjustment Issue, FromBlocked=true -> GL Expense)"]
    BLK --> DISP3["Return to Supplier (SupplierDebitNote, FromBlocked=true -> AP + GST)"]
    DEC -.-> NCR["5. Non-Conformance Report (NCR) & CAPA Actions -> Close"]
```

| Step | Action | Exact API Endpoints | Stock & GL Side Effects |
| :--- | :--- | :--- | :--- |
| **E1** | **Inspection Plan & Gauge Calibration** | `PUT /api/v1/companies/{companyId}/quality/plans/{itemId}`<br>`POST .../quality/gauges` · `POST .../quality/gauges/{id}/calibrations` | Defines item-level `Measured` (lower/upper limits) or `PassFail` characteristics. Tracks gauge calibration intervals and `Active`/`OutOfCalibration`/`Retired` status. |
| **E2** | **Inspection Lot Creation (G2)** | Automatic on `GRN /post` (`Origin=Incoming`) & `MO /complete` (`Origin=Final`) when `Item.InspectionRequired = true`; Manual via `POST /api/v1/companies/{companyId}/quality/lots` (`Idempotency-Key`) | Automatic lots hold received quantity in `stock_balances.quality_quantity` (`StockUse.Quality`). **No separate GL entry** — stock is already valued in `1140 Inventory`, only restricted from unrestricted issue/dispatch. |
| **E3** | **Record Inspection Results** | `PUT /api/v1/companies/{companyId}/quality/lots/{id}/results` | Automatically evaluates `MeasuredValue` against `[LowerLimit, UpperLimit]` to `Pass`/`Fail`. Locked once Usage Decision is taken (`trg_inspection_characteristics_guard`). |
| **E4** | **Usage Decision (G2)** | `POST /api/v1/companies/{companyId}/quality/lots/{id}/decision` | Requires all characteristics non-pending and `Accepted + Rejected == Quantity`. Accepting any quantity when a check failed requires a written concession/deviation `Note`. Calls `StockEngine.ChangeUse`: Accepted → `Quality → Unrestricted`; Rejected → `Quality/Unrestricted → Blocked`. No GL entry (quantity & valuation unchanged). |
| **E5** | **Blocked Stock Disposition & NCR/CAPA** | `POST /api/v1/companies/{companyId}/quality/lots/{id}/release-blocked`<br>`POST .../stock-adjustments` (`Kind=Issue`, `FromBlocked=true`)<br>`POST .../supplier-debit-notes` (`Reason=PurchaseReturn`, `FromBlocked=true`)<br>`POST .../quality/ncrs` · `POST .../ncrs/{id}/actions` · `/complete` · `/close` | `release-blocked` moves `Blocked → Unrestricted` with mandatory audit reason. Scrap posts `Dr Scrap/Adjustment Expense / Cr 1140 Inventory`. Supplier return reverses AP/GST and removes blocked stock via `ReturnOutAsync(From: StockUse.Blocked)`. NCR cannot close until all `CAPA` actions are `Done` and disposition/root cause recorded. |

- **Reversal Guard:** A GRN or Production Order with an automatic Inspection Lot **cannot be cancelled** once any result is recorded, a usage decision is taken, or an NCR is linked (`QualityService.CancelAutomaticLotsAsync`).
- **Honest Gap Callouts (QM):**
  1. **Single-User Usage Decision:** No maker-checker separation between the inspector who enters results (`PUT /results`) and the approver who executes the usage decision (`POST /decision` — both require `quality.manage`).
  2. **Manual Disposition Follow-Up:** Setting `NcrDisposition = Scrap` or `ReturnToSupplier` on an NCR does not auto-create the corresponding `StockAdjustment` or `SupplierDebitNote`; the user triggers those documents manually with `FromBlocked = true`.

---

### Workflow F: Maintenance-to-Cost (PM → IM → FI/CO)

```mermaid
flowchart LR
    EQ["1. Equipment Master (Linked to FixedAsset & WorkCentre)"] --> PLAN["2. Preventive Plan (IntervalDays -> Generate Due WOs)"]
    PLAN --> WO["3. Maintenance Work Order (Open -> InProgress)"]
    EQ -->|"Breakdown / Corrective"| WO
    WO -.-> MRES["4. Reserve Spare Parts (P2.16 Hard Reservation)"]
    WO --> SPARES["5. Issue / Return Spares (G5 StockAdjustment with MaintenanceWorkOrderId -> Dr Maint Exp, Cr 1140 Inv)"]
    WO --> COMP["6. Complete Work Order (DowntimeMinutes, LabourHours, External PartsCost; Auto-Closes Reservations)"]
    COMP --> COST["7. Raise Maintenance Cost Journal (P2.18 -> Draft Manual Journal for Outside Cost + Internal Labour)"]
    COST --> APPR["8. Standard Journal Maker-Checker Approval & Post (Dr Expense + CostCentre, Cr Accrual/Absorption)"]
```

| Step | Action | Exact API Endpoints | Stock & GL Side Effects |
| :--- | :--- | :--- | :--- |
| **F1** | **Equipment & Preventive Plans** | `POST /api/v1/companies/{companyId}/maintenance/equipment`<br>`POST .../maintenance/plans` · `POST .../maintenance/plans/generate` | Equipment links optionally to `FixedAsset` and `WorkCentre`. `/plans/generate` uses `pg_advisory_xact_lock('maintenance-generate', companyId)` to generate due preventive WOs without duplicates. |
| **F2** | **Work Order Execution** | `POST /api/v1/companies/{companyId}/maintenance/work-orders` (`Idempotency-Key`) · `/start` · `/complete` · `/cancel` | `Open → InProgress → Completed`. Completion updates linked `MaintenancePlan.LastDoneDate`, closes open `MaterialReservation`s, and feeds MTTR/MTBF reliability metrics (`GET .../maintenance/report`). |
| **F3** | **Spare Parts Reservation (P2.16) & Issue (G5)** | `PUT /api/v1/companies/{companyId}/maintenance/work-orders/{id}/reservations`<br>`POST /api/v1/companies/{companyId}/stock-adjustments` (`Kind=Issue/Receipt`, `MaintenanceWorkOrderId={woId}`) | Reserves branch spare stock under `HardStockReservations`. Issuing spares via `StockAdjustment` checks `MaterialReservationService.CheckIssueAsync`, issues stock from warehouse, and **immediately posts GL** (`Dr Maintenance Expense / Cr 1140 Inventory`) upon adjustment posting/approval. |
| **F4** | **Maintenance Cost to GL (P2.18)** | `GET /api/v1/companies/{companyId}/maintenance/costs`<br>`POST /api/v1/companies/{companyId}/maintenance/work-orders/{id}/cost-journal` (`Idempotency-Key`) | For a `Completed` WO, computes `OutsideCost` (if `IncludeOutsideCost = true`, omitted if already billed via Supplier Invoice) and `Labour = LabourHours × LabourRate`. Calls `JournalService.CreateDraftAsync` to raise a **Draft Manual Journal** (`Dr ExpenseAccountId` with optional `CostCentreId`, `Cr OutsideCreditAccountId / LabourCreditAccountId` — control/bank/cash/expense credit accounts rejected). Links `wo.CostJournalId` (permitted on `Completed` WO by migration `P2MaintenanceCostJournal`'s jsonb-diff update to `rajex_guard_maintenance_work_order`). The draft then goes through normal `/journals/{id}/submit` → `/approve` maker-checker posting! |

- **Idempotency & Failure/Reversal Handling:** WO creation and cost-journal creation accept `Idempotency-Key`. If the maintenance cost journal is later `Cancelled` or `Reversed`, `MaintenanceCostService.RaiseJournalAsync` permits raising a replacement cost journal (and `openOnly=true` lists the WO again).
- **Honest Gap Callouts (PM):**
  1. **Manual Outside Cost & Labour Rate Entry:** `PartsCost` and `LabourHours` are manually keyed on WO completion; labour hours do not pull automatically from HR `Timesheets` or `EmployeeCostRates`.
  2. **No Condition-Based / IoT Triggers:** Preventive WOs generate strictly by calendar interval (`IntervalDays`), not machine runtime counters or sensor telemetry.

---

### Workflow G: Payroll-to-GL (HR → FI)

```mermaid
flowchart LR
    EMP["1. Employee Master, Salary Revisions & Pay Components"] --> ATT["2. Attendance Sheet, Leave & Monthly Attendance Lock"]
    EMP -.-> ADV["Employee Advances (Maker-Checker: Dr Advance, Cr Bank)"]
    EMP -.-> REIMB["Reimbursements (Approved -> Picked up by Run)"]
    ATT --> RUN["3. Payroll Run (Draft -> Recalculate -> Submit)"]
    ADV --> RUN
    REIMB --> RUN
    RUN --> APPR["4. Maker-Checker Approve (One Accrual JV per Branch: Dr Salaries/Contrib, Cr Deductions/Adv/2140 Payable)"]
    APPR --> PAY["5. Salary Payment (One JV per Branch: Dr 2140 Payable, Cr 1121 Bank)"]
    APPR --> DIST["6. Statutory Exports (PF ECR, ESI CSV) + Bank Transfer CSV + Payslip Emails"]
    EMP -.-> PROV["Provisions (Gratuity / Leave Encashment) & Final Settlement on Exit"]
```

| Step | Action | Exact API Endpoints | GL & Subledger Side Effects |
| :--- | :--- | :--- | :--- |
| **G1** | **HR Masters, Leave & Attendance Lock** | `POST /api/v1/companies/{companyId}/employees` · `POST .../employees/{id}/salary`<br>`POST .../leave-applications` · `/approve` · `POST .../attendance` · `POST .../attendance/months/{month}/lock` | Locks monthly `AttendanceSummary` (`PayableDays`, `LopDays`) before payroll generation. `leave_ledger` and `employment_events` are append-only via PostgreSQL triggers. |
| **G2** | **Employee Advances & Reimbursements** | `POST /api/v1/companies/{companyId}/employee-advances` (`Idempotency-Key`) · `/approve` · `/cancel`<br>`POST /api/v1/companies/{companyId}/reimbursements` · `/approve` | Advance approval (maker-checker `payroll.approve`): **GL (`Source="EmployeeAdvance"`):** `Dr EmployeeAdvanceAccount` (`PartyType.Employee`) / `Cr Bank/Cash`. Approved reimbursements wait for inclusion in the next payroll run. |
| **G3** | **Payroll Run Preparation & Approval** | `POST /api/v1/companies/{companyId}/payroll-runs` (`Idempotency-Key`) · `/recalculate` · `/submit` · `/approve` · `/reject` · `/cancel` | Company-wide scope (requires unrestricted branch access). Calculates each active employee's payslip from active `SalaryRevision`, locked attendance, approved reimbursements, and due advance recoveries; excludes employees already paid via `FinalSettlement`.<br>On maker-checker **Approve** (`payroll.approve`): posts **one system journal per branch** dated month-end (`Source="PayrollRun"`): `Dr` Earning + Reimbursement + EmployerContribution expense ledgers / `Cr` Deduction + EmployerContribution liability ledgers, `Cr` Employee Advance Recovery (`PartyType.Employee`), `Cr 2140 Salaries Payable` (`PartyType.Employee`). |
| **G4** | **Salary Payment** | `POST /api/v1/companies/{companyId}/payroll-runs/{id}/payments` (`Idempotency-Key`)<br>`POST /api/v1/companies/{companyId}/salary-payments/{id}/cancel` | Supports paying all or selected unpaid employees (`PaymentDate >= MonthEnd`). Posts **one system journal per branch** (`Source="SalaryPayment"`): `Dr 2140 Salaries Payable` (per employee `PartyType.Employee`) / `Cr 1121 Bank/Cash`. |
| **G5** | **Statutory Returns (P2.8) & Distribution** | `PUT .../statutory-return-settings` · `GET .../payroll-runs/{id}/pf-ecr` · `GET .../esi-return`<br>`GET .../payroll-runs/{id}/bank-transfer` · `POST .../payslip-emails` · `/retry-failed` | Generates EPFO ECR `#~#`-delimited text, ESIC contribution CSV, bank salary transfer CSV (gated by `hr.personal`), and queues per-payslip PDF emails into `email_messages` outbox (one per payslip via unique index). |
| **G6** | **Provisions & Full-and-Final Settlement** | `PUT .../provision-rules/{kind}` · `POST .../provision-runs` (`Idempotency-Key`) · `/post` · `/reverse`<br>`POST /api/v1/companies/{companyId}/final-settlements` (`Idempotency-Key`) · `/submit` · `/approve` · `/payment` | `ProvisionRun` posts delta (`required - previous`) for Gratuity / Leave Encashment per branch (`Dr Expense / Cr Provision Liability`). `FinalSettlement` on employee exit posts settlement accrual journal on maker-checker Approve (consuming provisions, recovering advances) and payment journal on `/payment`. |

- **Idempotency & Failure/Reversal Handling:** Advances, Payroll Runs, Salary Payments, Provision Runs, and Final Settlements (both creation and payment) all carry `idempotency_key` columns. Cancelling an approved `PayrollRun` is blocked if any `SalaryPayment` is still `Posted`; cancelling a `SalaryPayment` reverses its branch journals and unlinks `payslips.salary_payment_id`; cancelling an approved `PayrollRun` reverses its accrual journals and releases `reimbursements.payroll_run_id`.
- **Honest Gap Callouts (HR/Payroll):**
  1. **No Live Statutory Filing or Bank Payout Integration:** PF ECR, ESI return, and Bank Transfer CSV are downloadable files; no direct EPFO/ESIC/bank API submission exists.
  2. **Workforce Timesheets Decoupled from Payroll:** `WorkforceService` (`shifts`, `timesheets`, `employee_cost_rates`) tracks project/WBS time and labour cost rates independently and does not auto-populate `AttendanceSummary` or overtime earnings in `PayrollService`.
  3. **No Dedicated Income Tax (Sec 192) Investment Declaration Engine:** TDS on salary can only be modelled via configured `PayComponent` deductions / slabs.

---

### Workflow H: Financial Period Close (FI / CO)

```mermaid
flowchart TD
    ACC["1. Accruals & Auto-Reversals (P2.6 POST /journals/auto-reversals/run)"] --> FA["2. Fixed Asset Depreciation Run & Verification (P2.7)"]
    FA --> CLR["3. GL Open-Item Clearing (P2.13) & Bank / Vendor Reconciliations (P2.9)"]
    CLR --> FX["4. Realized Forex Gain/Loss (4310) & Tax Compliance (TDS Challan, GSTR-1/3B/2B)"]
    FX --> PCLOSE["5. Accounting Period Close (POST /periods/{id}/close: FOR UPDATE vs FOR SHARE)"]
    PCLOSE --> YEP["6. Year-End Closing Preview & Maker-Checker Request/Approve (Income & Expense -> 3200 Retained Earnings)"]
    YEP --> FYCLOSE["7. Financial Year Close (POST /financial-years/{id}/close: Irreversible)"]
    FYCLOSE --> STMT["8. Financial Statements (TB, P&L, BS, Cash Flow, Ratios, Multi-Company Consolidation)"]
```

| Step | Action | Exact API Endpoints | GL & Integrity Mechanics |
| :--- | :--- | :--- | :--- |
| **H1** | **Accruals & Automatic Reversals (P2.6)** | `POST /api/v1/companies/{companyId}/journals` (`AutoReverseOn` set)<br>`GET .../journals/auto-reversals` · `POST .../journals/auto-reversals/run` | Reverses every due posted manual accrual journal (each in its own transaction so one closed period does not abort others). Idempotent — already-reversed journals drop off the due list. `AutoReverseOn` locked by `trg_journals_auto_reverse_guard`. |
| **H2** | **Fixed Asset Depreciation & Physical Verification (P2.7)** | `POST /api/v1/companies/{companyId}/depreciation-runs` (`Idempotency-Key`) · `/recalculate` · `/post` · `/reverse`<br>`POST .../asset-verifications` (`Idempotency-Key`) · `PUT .../results` · `POST .../complete` | Computes SLM/WDV monthly depreciation per capitalised asset, posts one journal per branch dated month-end (`Dr 5600 Depreciation / Cr 1220 Accumulated Depreciation`), appends `asset_book_entries`. Verification logs `Found`/`NotFound` + asset condition without auto-writing off assets. |
| **H3** | **GL Clearing (P2.13), Bank & Vendor Reconciliations** | `GET .../gl-clearings/open-items` · `/suggestions` · `POST .../gl-clearings` (`Idempotency-Key`) · `/reverse`<br>`POST .../bank/statements/preview` · `POST .../bank/statements` · `POST .../bank/matches` · `GET .../reconciliation`<br>`POST .../vendor-reconciliations` (`Idempotency-Key`) · `/complete` | **GL Clearing** nets zero-sum posted `journal_lines` on balance-sheet clearing/suspense accounts (refuses AP/AR/Bank which have own reconciliations; serialises per account via `FOR UPDATE`; DB trigger `trg_gl_clearings_reversed` reopens lines on reversal). **Bank Recon** validates exact match sum via deferred PostgreSQL constraint triggers (`trg_bank_matches_check`). |
| **H4** | **Forex & Tax Close** | `POST /api/v1/companies/{companyId}/currencies/forex-gain-loss`<br>`GET .../reports/tax/gstr1-json` · `/gstr3b` · `POST .../gstr2b-reconcile`<br>`POST .../tds-challans` · `/submit` · `/approve` | Realized Forex posts `Dr/Cr` settlement ledger vs `4310 Foreign Exchange Gain / Loss`. GSTR-2B reconciliation compares uploaded JSON/CSV against posted `SupplierInvoices`. |
| **H5** | **Accounting Period Close / Reopen** | `POST /api/v1/companies/{companyId}/periods/{id}/close`<br>`POST /api/v1/companies/{companyId}/periods/{id}/reopen` | Acquires `SELECT 1 FROM accounting_periods WHERE id = ... FOR UPDATE`, serialising against concurrent `JournalService.PostInternalAsync` (`FOR SHARE`). Refuses close if any `PendingApproval` journals fall in the period. Once closed, `trg_journals_guard` rejects any posting into that period at the database layer. Reopenable while FY is `Open`. |
| **H6** | **Year-End Closing** | `GET /api/v1/companies/{companyId}/year-end/preview`<br>`POST .../year-end/closings` (`Idempotency-Key`) · `/approve` · `/reject` · `/reverse` | Serialised via `pg_advisory_xact_lock('year_end', yearId)`. Recomputes all unclosed `Income` and `Expense` balances per branch on approval (picking up late entries), posts one closing `System` journal per branch dated `fy.EndDate` clearing P&L ledgers into `3200 Retained Earnings`. Maker-checker required when `RequireJournalApproval = true`. Reversible while FY is still `Open`. |
| **H7** | **Financial Year Close & Financial Statements** | `POST /api/v1/companies/{companyId}/financial-years/{id}/close`<br>`GET .../reports/trial-balance` · `/profit-and-loss` · `/balance-sheet` · `/cash-flow` · `/financial-ratios`<br>`POST /api/v1/consolidation` | Requires **all periods closed** and **zero unclosed P&L profit/loss** (`YearEndService.HasUnclosedProfitAsync`). Irreversible via API. Statements aggregate directly from posted/reversed `journal_lines` (`Journal.LedgerStatuses`), guaranteeing trial-balance equality. |

- **Honest Gap Callouts (Period Close):**
  1. **No Automated Unrealized FX Revaluation Batch:** `MultiCurrencyService` posts realized forex gain/loss explicitly via `POST /currencies/forex-gain-loss`, but does not run an automated period-end mark-to-market revaluation of open foreign-currency AP/AR/bank balances.
  2. **No Module-Specific Posting Cutoff Locks:** Period close is global per `(company_id, period_id)` — there is no separate AP/AR/Inventory vs GL adjustment sub-period window (e.g., SAP OB52 account-type intervals).
  3. **No Persisted Close-Checklist Entity:** Close orchestration is procedural across endpoints rather than tracked in a formal period-close task checklist table.
