# VORNLO ERP — Approval & Workflow Governance Matrix

**Baseline:** Branch `dev/erp-master-build`, commit `bf2336f` (post PR #14/#15/#16)  
**Source of Truth:**
- `backend/src/Rajex.Infrastructure/Services/WorkflowService.cs`, `ApprovalInboxService.cs`, `PermissionService.cs`
- `backend/src/Rajex.Domain/Organization/Company.cs` (company-level approval policy switches)
- `backend/src/Rajex.Domain/Workflows/ApprovalWorkflow.cs` (multi-level release strategies)
- `backend/src/Rajex.Infrastructure/Services/Notifications/NotificationProcessor.cs`
- Domain services across Finance, Purchasing, Sales, Inventory, Manufacturing, Quality, Maintenance, PLM, CRM, Fixed Assets, and HR/Payroll
- PostgreSQL immutability triggers across 64 migrations (`audit_logs`, `document_approval_records`, and operational document tables)

---

## 1. Approval Architecture Overview

VORNLO operates **three complementary approval mechanisms**, each with distinct scope and enforcement guarantees:

| Layer | Mechanism | Enforcement Type | Scope & Source |
|---|---|---|---|
| **1. Built-In Document Maker-Checker & Role Limit** | Company boolean switches (`Company.Require*Approval`) + service-level `EnsureNotMaker` / self-approval checks + `Role.ApprovalLimit` (`PurchasingSupport.EnsureWithinLimit`) | **Hard Blocking (Transactional)** — refuses posting/activation in the DB transaction (`403 Forbidden` or `422 BusinessRuleException`) | Enforced on 30+ document & financial workflows across all core modules. |
| **2. Unified Approval Inbox (`ApprovalInboxService`)** | Single aggregation & decision proxy (`/api/v1/companies/{id}/approvals`) built for mobile and quick triage; delegates every read/approve/reject directly to the underlying document service | **Delegated Hard Blocking** — adds zero separate rules; inherits exact service permissions, branch scope, maker-checker, limits and approval chains | Covers **17 actionable kinds** + **6 web-only count kinds** (see §4). |
| **3. Approval chains (`WorkflowService`)** | Multi-step chains by document type and amount band (`ApprovalWorkflow` → `ApprovalWorkflowStep` → append-only `DocumentApprovalRecord` guarded by `trg_document_approval_records_immutable`) | **Hard blocking since 2026-12-25** — the document's own service asks the chain inside its transaction; the document takes effect only with the last step (see §4.2) | `Journal`, `PurchaseOrder` (its amendments included), `SupplierInvoice`, `SalesOrder`, `ProductionOrder`. |

---

## 2. Company-Level Approval Policy Toggles (`Company.cs`)

Stored on `companies` and editable via `PUT /api/v1/companies/{companyId}` (`company.manage`, audited via `company.updated` with `before` and `after` snapshots):

| Company Setting (`Company.cs`) | Default on New Company | Workflows Controlled When `true` | Behavior When `false` |
|---|---|---|---|
| `RequireJournalApproval` | **`true`** | Manual Journals (incl. Accruals & Maintenance Cost GL journals), Year-End Closings | `journal.post` allows direct Draft → Posted without second person; Year-End Closing posts immediately on request. |
| `RequirePurchaseApproval` | **`true`** | Purchase Requisitions, Purchase Contracts, Purchase Orders, PO Amendments, Supplier Debit Notes | Submit immediately approves/posts (self-approved); PO Amendments apply immediately. *(Note: Supplier Invoice 3-way match exceptions **always** require approval regardless of this flag.)* |
| `RequirePaymentApproval` | **`true`** | Supplier Payments, Payment Proposals, Contra Vouchers, TDS Challans, Customer Refunds | Submit immediately approves/posts without second person. *(Note: Supplier Bank Account changes **always** require second-person `payments.approve` regardless of this flag.)* |
| `RequireSalesOrderApproval` | **`false`** | Sales Orders (routine), Sales Contracts | Routine Sales Orders and Sales Contracts auto-approve on submit. *(Note: Sales Orders or Sales Invoices that breach customer credit limit, and all Customer Credit Notes, **always** require second-person `sales.approve` regardless of this flag.)* |
| `RequireStockAdjustmentApproval` | **`true`** | Stock Adjustments (Opening/Issue/Receipt/Count), Cycle Count Adjustments, Landed Cost Voucher maker-checker | Stock Adjustments post immediately on submit; Landed Cost maker-checker is bypassed (`inventory.approve` still required). |

> **Unconditional Approval Gates (Cannot Be Disabled by Company Toggles):**  
> Supplier Invoice 3-way match exceptions, Supplier Bank Account changes, Sales Order/Invoice credit-limit overrides, Customer Credit Notes, Two-Step Transfer Transit Shortage write-offs, Standard Cost releases, Budgets, PLM ECOs, CRM Service Contracts, Fixed Asset transactions & Depreciation runs, Payroll runs, Employee Advances, Reimbursements, Provisions, Full & Final Settlements, Leave applications, and Timesheets **always** enforce second-person approval.

---

## 3. Master Approval & Workflow Gate Matrix

### Legend
- **Maker-Checker Error:** `403` = `ForbiddenException` (`EnsureNotMaker` / explicit check); `422` = `BusinessRuleException` (`*.self_approval` / `*.self_release`).
- **Role Limit Enforced:** Whether `Role.ApprovalLimit` (`Actor.ApprovalLimit` / `HasUnlimitedApproval`) is checked on approval.
- **Inbox:** `Actionable` (approve/reject via `ApprovalInboxService`), `Web-Only` (count badge in `ApprovalInbox.WebOnly`), or `Not Wired`.
- **Notif:** Whether `NotificationProcessor` automatically notifies approvers and sends decisions back to makers.

### 3.1 Finance, GL, Controlling, Banking & Tax

| # | Workflow / Document | Maker Permission | Approver Permission | Toggle / Trigger Condition | Maker-Checker (Approve / Reject) | Role Limit | Branch Scope | Inbox | Notif | Audit Events & DB Guard |
|---|---|---|---|---|---|---|---|---|---|---|
| 1 | **Manual Journals** (`JournalService`) | `journal.create` | `journal.approve` (or `journal.post` if toggle off) | `RequireJournalApproval` (default `true`) | **Yes / Yes** (`403`, `CreatedBy` & `SubmittedBy`) | **Yes** (`TotalDebit`) | Branch | Actionable (`journals`) | **Yes** | `journal.submitted`, `journal.posted`, `journal.rejected`, `journal.reversed`; `trg_journals_guard`, `trg_journal_lines_guard` |
| 2 | **Accruals with Auto-Reversal** (`JournalService`) | `journal.create` (accrual) / `journal.reverse` (run) | `journal.approve` (accrual) / `journal.reverse` (reversals) | Accrual follows Manual Journal approval; auto-reversal batch is **deliberately human-triggered** (never background auto-posted) | Accrual: **Yes / Yes**; Reversal run: **No** (any `journal.reverse` holder) | Accrual: **Yes**; Reversal: No | Branch | Via `journals` | Via `journals` | `journal.auto_reversal_run`; `trg_journals_auto_reverse_guard` freezes `auto_reverse_on` post-draft |
| 3 | **Maintenance Cost to GL** (`MaintenanceCostService`) | `journal.create` (raises draft manual JV) | `journal.approve` (via `JournalService`) | Raises draft manual journal linked to completed WO; posting follows `RequireJournalApproval` | **Yes / Yes** (inherited from `JournalService`) | **Yes** (inherited) | Branch | Via `journals` | Via `journals` | `maintenance_cost.journal_raised` + journal audit; `trg_maintenance_work_orders_guard` permits only `cost_journal_id` link on completed WOs |
| 4 | **Year-End Closing** (`YearEndService`) | `fy.manage` | `journal.approve` | `RequireJournalApproval` (default `true`); reverse needs `fy.manage` + `journal.reverse` | **Yes / Yes** (`403`, `CreatedBy`) | No | **Company-wide** (`BranchScope == null`) | Web-Only (`year-end`) | **Yes** | `year_end.requested`, `year_end.posted`, `year_end.rejected`, `year_end.reversed` |
| 5 | **Period Close / Reopen & FY Close** (`FinancialYearService`) | `period.close` (FY close: `+ fy.manage`) | Same (single-step control, no second person) | Blocks period close if any `PendingApproval` journals exist in period; blocks FY close if any period open or P&L unclosed | **No** (single admin/controller action) | No | Company-wide | N/A | No | `period.closed`, `period.reopened`, `fy.closed` |
| 6 | **Budgets & Revisions** (`BudgetService`) | `budget.manage` | `budget.approve` | **Always** requires approval; supersedes prior approved budget atomically | **Yes / Yes** (`403`, `CreatedBy` & `SubmittedBy`) | No | Branch (or company-wide) | Web-Only (`budgets`) | **Yes** | `budget.submitted`, `budget.approved`, `budget.superseded`, `budget.returned`; `trg_budgets_guard`, `trg_budget_lines_guard` |
| 7 | **Contra Vouchers** (`ContraVoucherService`) | `payments.create` | `payments.approve` | `RequirePaymentApproval` (default `true`) | **Yes / Yes** (`403`, `CreatedBy` & `SubmittedBy`) | **Yes** (`Amount`) | Branch | Web-Only (`contra-vouchers`) | No | `contra_voucher.submitted`, `contra_voucher.posted`, `contra_voucher.rejected`; `trg_contra_vouchers_guard` |
| 8 | **TDS Challans (Deposits)** (`TdsService`) | `tds.deposit` | `payments.approve` | `RequirePaymentApproval` (default `true`) | **Yes / Yes** (`403`, `CreatedBy` & `SubmittedBy`) | **Yes** (`Amount`) | Branch | Actionable (`tds-challans`) | **Yes** | `tds_challan.submitted`, `tds_challan.posted`, `tds_challan.rejected` |
| 9 | **GL Open-Item Clearing** (`GlClearingService`) | `journal.post` | Same (no approval gate; net must = 0, no GL posting) | Undo/reverse requires `journal.post` + mandatory reason | **No** | No | **Company-wide** | N/A | No | Audited create/reverse; `trg_gl_clearings_guard`, `trg_gl_clearings_reversed`, `trg_gl_clearing_lines_guard` |

### 3.2 Procurement & Accounts Payable (MM / AP)

| # | Workflow / Document | Maker Permission | Approver Permission | Toggle / Trigger Condition | Maker-Checker (Approve / Reject) | Role Limit | Branch Scope | Inbox | Notif | Audit Events & DB Guard |
|---|---|---|---|---|---|---|---|---|---|---|
| 10 | **Purchase Requisitions (PR)** (`RequisitionService`) | `purchase.create` | `purchase.approve` | `RequirePurchaseApproval` (default `true`) | **Yes / Yes** (`403`, `CreatedBy` & `SubmittedBy`) | **No** *(not checked on PR)* | Branch | Actionable (`purchase-requisitions`) | **Yes** | `requisition.submitted`, `requisition.approved`, `requisition.rejected` |
| 11 | **Requests for Quotation (RFQ)** (`RfqService`) | `purchase.create` | None on RFQ itself; **awarding creates a Draft PO** subject to PO approval | Requires **Approved PR** + ≥2 active invited suppliers to issue; awarding non-Rank-1 bidder requires mandatory written `reason` (`rfq.award_reason`) | Indirect via PR approval + resulting PO approval | Indirect via PO | Branch (follows PR) | N/A | No | `rfq.created`, `rfq.issued`, `rfq.evaluated`, `rfq.awarded`, `rfq.cancelled`; `trg_rfqs_guard`, `trg_rfq_suppliers_guard` |
| 12 | **Purchase Contracts** (`PurchaseContractService`) | `purchase.create` | `purchase.approve` | `RequirePurchaseApproval` (default `true`) | **Yes / Yes** (`403`, `CreatedBy` & `SubmittedBy`) | **Yes** (`TotalValue`) | Branch | Not Wired | No | `purchase_contract.submitted`, `approved`, `rejected`; `trg_purchase_contracts_guard`, `trg_purchase_contract_lines_guard` |
| 13 | **Purchase Orders (PO)** (`PurchaseOrderService`) | `purchase.create` | `purchase.approve` | `RequirePurchaseApproval` (default `true`) | **Yes / Yes** (`403`, `CreatedBy` & `SubmittedBy`) | **Yes** (`TotalAmount`) | Branch | Actionable (`purchase-orders`) | **Yes** | `purchase_order.submitted`, `approved`, `rejected`; `trg_purchase_orders_guard`, `trg_purchase_order_lines_guard` |
| 14 | **PO Amendments** (`PurchaseOrderAmendmentService`) | `purchase.create` (request/withdraw) | `purchase.approve` | `RequirePurchaseApproval` (default `true`), or a chain that covers the larger of old and new value; approved PO only; max 1 pending amendment per PO; re-validates received/invoiced qty on approve | **Yes / Yes** (`403`, `CreatedBy`) | **Yes** (`Max(NewTotal, OldTotal)`) | Branch | Actionable (`po-amendments`) | **Yes** | `purchase_order.amendment_requested/approved/rejected/withdrawn`; `trg_po_amendments_guard`, `trg_po_amendment_lines_guard`, tx-guarded `rajex_po_amending` |
| 15 | **Supplier Invoices (3-Way Match Exceptions)** (`SupplierInvoiceService`) | `purchase.invoice` | `purchase.approve` | Clean / within-tolerance bills post directly; **3-way match exception ALWAYS routes to `PendingApproval`** | **Yes / Yes** (`403`, `CreatedBy` & `SubmittedBy`) | **Yes** (`TotalAmount`) | Branch | Actionable (`supplier-invoices`) | **Yes** | `supplier_invoice.match_exception`, `approved`, `rejected`; `trg_supplier_invoices_guard`, `trg_supplier_invoices_amount`, `trg_supplier_invoice_lines_guard` |
| 16 | **Supplier Debit Notes** (`SupplierDebitNoteService`) | `purchase.invoice` | `purchase.approve` | `RequirePurchaseApproval` (default `true`) | **Yes / Yes** (`403`, `CreatedBy` & `SubmittedBy`) | **Yes** (`TotalAmount`) | Branch | Web-Only (`supplier-debit-notes`) | No | `supplier_debit_note.submitted`, `approved`, `rejected`; `trg_supplier_debit_notes_guard` |
| 17 | **Supplier Bank Account Changes** (`SupplierBankService`) | `suppliers.bank` | `payments.approve` | **Always** requires second-person approval (cannot be toggled off); max 1 Pending & 1 Active per supplier | **Yes / Yes** (`403`, `RequestedBy`) + **DB check** `decided_by <> requested_by` | No | Company-wide | Web-Only (`supplier-banks`) | No | `supplier_bank.requested`, `approved`, `rejected` (masked numbers only); `trg_supplier_bank_accounts_guard` |
| 18 | **Supplier Payments** (`SupplierPaymentService`) | `payments.create` | `payments.approve` | `RequirePaymentApproval` (default `true`) | **Yes / Yes** (`403`, `CreatedBy` & `SubmittedBy`) | **Yes** (`Amount`) | Branch | Actionable (`supplier-payments`) | **Yes** | `supplier_payment.submitted`, `posted`, `rejected`; `trg_supplier_payments_guard`, `trg_supplier_payments_amount`, `trg_payment_allocations_guard` |
| 19 | **Payment Proposals (Payment Runs)** (`PaymentProposalService`) | `payments.create` (create, submit, execute) | `payments.approve` (approve, reject, cancel approved) | `RequirePaymentApproval` (default `true`); execution creates 1 posted payment per supplier atomically, copying proposal's `ApprovedBy` | **Yes / Yes** (`403`, `CreatedBy` & `SubmittedBy`) | **Yes** (total proposal sum) | Branch | Web-Only (`payment-proposals`) | No | Audited submit/approve/reject/execute/cancel; `trg_payment_proposals_guard`, `trg_payment_proposal_lines_guard` |
| 20 | **Supplier Advances (Adjust & Reverse)** (`SupplierAdvanceService`) | `payments.create` (adjust advance to posted bill) | `payments.approve` (reverse adjustment with mandatory reason) | Original payment already approved via #18; adjustment is sub-ledger matching only (no GL entry) | **No** on adjust or reverse *(reversal needs `payments.approve` + reason)* | Via original payment | Branch | N/A | No | `supplier_advance.adjusted`, `supplier_advance.reversed`; `trg_supplier_advance_adjustments_guard` |

### 3.3 Sales, Distribution & CRM (SD / AR / CRM)

| # | Workflow / Document | Maker Permission | Approver Permission | Toggle / Trigger Condition | Maker-Checker (Approve / Reject) | Role Limit | Branch Scope | Inbox | Notif | Audit Events & DB Guard |
|---|---|---|---|---|---|---|---|---|---|---|
| 21 | **Sales Orders & Credit-Limit Overrides** (`SalesOrderService`) | `sales.create` | `sales.approve` | Routes to `PendingApproval` if `RequireSalesOrderApproval == true` **OR** `CreditHoldNote != null` (credit breach **always** forces approval under customer row lock) | **Yes / Yes** (`403`, `CreatedBy` & `SubmittedBy`) | **Yes** (`TotalAmount`) | Branch | Actionable (`sales-orders`) | **Yes** | `sales_order.submitted`, `approved` (logs `creditOverride`), `rejected`; `trg_sales_orders_guard`, `trg_sales_order_lines_guard` |
| 22 | **Sales Contracts** (`SalesContractService`) | `sales.create` | `sales.approve` | `RequireSalesOrderApproval` (default `false`) | **Yes / Yes** (`403`, `CreatedBy` & `SubmittedBy`) | **Yes** (`TotalAmount`) | Branch | Not Wired | No | `sales_contract.submitted`, `approved`, `rejected`; `trg_sales_contracts_guard`, `trg_sales_contract_lines_guard` |
| 23 | **Sales Invoices (Credit Hold Override)** (`SalesInvoiceService`) | `sales.invoice` | `sales.approve` | Clean invoices post immediately; **credit-limit breach ALWAYS holds for `PendingApproval`** under customer lock | **Yes / Yes** (`403`, `CreatedBy` & `SubmittedBy`) | **Yes** (`TotalAmount`) | Branch | Actionable (`sales-invoices`) | **Yes** | `sales_invoice.credit_hold`, `approved` (logs `creditOverride`), `rejected`; `trg_sales_invoices_guard`, `trg_sales_invoices_amount` |
| 24 | **Customer Credit Notes** (`CustomerNoteService`) | `sales.invoice` | `sales.approve` | **Credit Notes ALWAYS** require approval; Debit Notes post immediately | **Yes / Yes** (`403`, `CreatedBy` & `SubmittedBy`) | **Yes** (`TotalAmount`) | Branch | Actionable (`customer-notes`) | **Yes** | `customer_note.submitted`, `approved`, `rejected`; `trg_customer_notes_guard`, `trg_customer_notes_amount` |
| 25 | **Customer Refunds** (`CustomerRefundService`) | `payments.create` | `payments.approve` | `RequirePaymentApproval` (default `true`) | **Yes / Yes** (`403`, `CreatedBy` & `SubmittedBy`) | **Yes** (`Amount`) | Branch | Web-Only (`customer-refunds`) | No | `customer_refund.submitted`, `posted`, `rejected`; `trg_customer_refunds_guard` |
| 26 | **CRM Service Contracts** (`ServiceContractService`) | `sales.create` (draft) | `sales.approve` (activate/cancel) | **Always** requires second-person activation | **Yes / N/A** (`422 service_contract.self_approval`, `CreatedBy`) | No | Branch | Not Wired | No | `service_contract.activated`, `cancelled`; `trg_service_contracts_guard`, `trg_service_contract_items_guard` |

### 3.4 Inventory, Warehouse, Manufacturing, Quality & PLM (IM / WM / PP / QM / PLM)

| # | Workflow / Document | Maker Permission | Approver Permission | Toggle / Trigger Condition | Maker-Checker (Approve / Reject) | Role Limit | Branch Scope | Inbox | Notif | Audit Events & DB Guard |
|---|---|---|---|---|---|---|---|---|---|---|
| 27 | **Stock Adjustments (Opening, Issue, Receipt, Count)** (`StockAdjustmentService`) | `inventory.adjust` | `inventory.approve` | `RequireStockAdjustmentApproval` (default `true`) | **Yes / Yes** (`403`, `CreatedBy` & `SubmittedBy`) | **Yes** *(see `RBAC-DEF-1`!)* | Branch | Actionable (`stock-adjustments`) | **Yes** | `stock_adjustment.submitted`, `posted`, `rejected`; `trg_stock_adjustments_guard`, `trg_stock_adjustment_lines_guard` |
| 28 | **Cycle Counts** (`CycleCountService`) | `inventory.adjust` | `inventory.approve` (via generated Count Stock Adjustment) | Submitting sheet auto-creates & submits a `Count` stock adjustment (`cycle-count:{id}`) inheriting #27's approval rules | **Yes / Yes** (via `StockAdjustmentService`) | **Yes** (via #27) | Branch | Via `stock-adjustments` | Via #27 | `cycle_count.created`, `recorded`, `submitted`, `cancelled`; `trg_cycle_counts_guard`, `trg_cycle_count_lines_guard` |
| 29 | **Stock Transfers & Transit Shortage Write-Offs** (`StockTransferService`) | `inventory.transfer` (1-step post, 2-step dispatch/receive) | `inventory.approve` (**2-step Transit Shortage Write-Off** & posted cancel) | Routine 1-step/2-step moves post without pre-approval; **Transit Shortage Write-Off ALWAYS** requires `inventory.approve` + mandatory reason | **Shortage: Yes** (`403`, `CreatedBy` & `PostedBy`); Routine move: No | **Shortage: Yes** *(see `RBAC-DEF-1`!)* | Source/Dest Branch | Not Wired | No | `stock_transfer.posted`, `received`, `shortage_written_off`, `cancelled`; `trg_stock_transfers_guard`, `trg_stock_transfer_receipts_append_only` |
| 30 | **Landed Cost Vouchers** (`LandedCostService`) | `inventory.adjust` | `inventory.approve` | `inventory.approve` always required to post; maker-checker enforced when `RequireStockAdjustmentApproval == true` | **Conditional** (`403`, `CreatedBy` when toggle on) | **Yes** *(see `RBAC-DEF-1`!)* | Branch | Not Wired | No | Audited create/post/cancel; `trg_landed_cost_vouchers_guard`, `trg_landed_cost_allocations_append_only` |
| 31 | **Standard Cost Release** (`StandardCostService`) | `items.manage` (roll-up/manual) | `inventory.approve` (release) | **Always** requires second-person release; refuses release if any component has `CostSource == "None"` or duplicate date | **Yes / N/A** (`422 standard_cost.self_release`, `CreatedBy`) | No | Company-wide | Web-Only (`standard-costs`) | No | `standard_cost.created`, `released`, `cancelled`; `trg_standard_costs_guard`, `trg_standard_cost_lines_guard` |
| 32 | **Quality Usage Decisions & Blocked-Stock Release** (`QualityService`) | `quality.manage` | `quality.manage` *(same permission)* | All characteristics must be recorded; accepting failed lot requires mandatory deviation note (`inspection.deviation_note`); releasing blocked stock requires mandatory reason (`inspection.release_note`) | **No** *(GAP: same QA user can record results & make usage decision / release blocked stock)* | No | Branch | N/A | No | `inspection_lot.created`, `results`, `decided`, `blocked_released`, `cancelled`; `trg_inspection_lots_guard`, `trg_inspection_characteristics_guard` |
| 33 | **Quality NCR & CAPA Closure** (`QualityService`) | `quality.manage` | `quality.manage` *(same permission)* | Closing NCR requires: root cause + disposition + ≥1 `Corrective` action + all CAPA actions `Done` | **No** *(GAP: no independent QA manager sign-off enforced on NCR closure)* | No | Branch | N/A | No | `ncr.created`, `updated`, `closed`, `cancelled`, `capa.added`, `capa.completed`; `trg_non_conformances_guard`, `trg_capa_actions_guard` |
| 34 | **PLM Engineering Change Orders (ECO)** (`EngineeringChangeService`) | `plm.manage` (draft, submit, implement) | `plm.approve` (approve/reject) | **Always** required on change-controlled BOMs; implementation checks base revision & circular BOM loops | **Yes / Yes** (`422 eco.self_approval`, `SubmittedBy`) | No | Company-wide | Web-Only (`engineering-changes`) | No | `eco.submitted`, `approved`, `rejected`, `implemented`, `cancelled`; `trg_engineering_changes_guard`, `trg_bom_revisions_guard` |
| 34a | **Production Orders** (`ManufacturingService`, since 2026-12-25) | `inventory.adjust` (submit) | `inventory.approve` | Only where an approval chain covers the planned cost (moving average, else last receipt, else released standard cost, plus overhead); otherwise the release needs no approval | **Yes / Yes** (`403`, `CreatedBy` & `SubmittedBy`) | **Yes** (planned cost) | Branch | Actionable (`production-orders`) | **Yes** | `production_order.submitted`, `approved`, `rejected`, `released` |

### 3.5 Fixed Assets & HR / Payroll (FI-AA / HR)

| # | Workflow / Document | Maker Permission | Approver Permission | Toggle / Trigger Condition | Maker-Checker (Approve / Reject) | Role Limit | Branch Scope | Inbox | Notif | Audit Events & DB Guard |
|---|---|---|---|---|---|---|---|---|---|---|
| 35 | **Fixed Asset Transactions (Capitalisation, Transfer, Impairment, Disposal, Revision)** (`AssetService`) | `assets.manage` | `assets.approve` | **Always** requires approval; blocks if draft depreciation run exists or prior-month depreciation missing | **Approve: Yes** (`422 asset_tx.self_approval`, `CreatedBy`); **Reject: No** *(gap)* | No | Branch | Actionable (`asset-transactions`) | **Yes** | `asset_transaction.posted`, `rejected`, `cancelled`; `trg_asset_book_entries_append_only` |
| 36 | **Fixed Asset Depreciation Runs** (`DepreciationService`) | `assets.manage` | `assets.approve` | **Always** requires second person to post | **Yes / N/A** (`422 depreciation.self_approval`, `CreatedBy`) | No | **Company-wide** | Web-Only (`depreciation`) | **Yes** | Audited prepare/post/reverse; `trg_depreciation_lines_guard`, `trg_asset_book_entries_append_only` |
| 37 | **Payroll Runs** (`PayrollService`) | `payroll.manage` | `payroll.approve` | **Always** requires approval; attendance month must be locked first; posts 1 accrual journal per branch | **Approve: Yes** (`422 payroll.self_approval`, `CreatedBy` & `SubmittedBy`); **Reject: No** *(gap)* | No | **Company-wide** | Actionable (`payroll`) | **Yes** | `payroll.submitted`, `approved`, `rejected`, `cancelled`; `trg_payslip_lines_guard` |
| 38 | **Employee Advances** (`PayrollService`) | `payroll.manage` | `payroll.approve` | **Always** requires approval | **Approve: Yes** (`422 advance.self_approval`, `CreatedBy`); **Reject: No** *(gap)* | No | Branch | Actionable (`advances`) | **Yes** | `advance.created`, `approved`, `rejected` |
| 39 | **Employee Reimbursements** (`PayrollService`) | `payroll.manage` | `payroll.approve` | **Always** requires approval | **Approve: Yes** (`422 reimbursement.self_approval`, `CreatedBy`); **Reject: No** (`if (approve && ...)` L319) | No | Branch | Actionable (`reimbursements`) | **Yes** | `reimbursement.created`, `approved`, `rejected` |
| 40 | **Gratuity / Leave Provisions** (`ProvisionService`) | `payroll.manage` | `payroll.approve` | **Always** requires second person to post | **Yes / N/A** (`422 provision.self_approval`, `CreatedBy`) | No | **Company-wide** | Not Wired | No | `provision_run.posted`; `trg_provision_lines_guard` |
| 41 | **Full & Final Settlements** (`SettlementService`) | `payroll.manage` | `payroll.approve` | **Always** requires approval | **Approve: Yes** (`422 settlement.self_approval`, `CreatedBy` & `SubmittedBy`); **Reject: No** *(gap)* | No | Branch | Not Wired | No | `settlement.submitted`, `approved`, `rejected`; `trg_final_settlement_lines_guard` |
| 42 | **Leave Applications** (`AttendanceService`) | `hr.attendance` | `hr.approve` | **Always** requires approval; debits append-only `leave_ledger` | **Approve: Yes** (`422 leave.self_approval`, `CreatedBy`); **Reject: No** *(gap)* | No | Branch | Actionable (`leave`) | **Yes** | `leave.applied`, `approved`, `rejected`; `trg_leave_ledger_append_only` |
| 43 | **Weekly Timesheets** (`WorkforceService`) | `hr.attendance` | `hr.approve` | **Always** requires second-person decision | **Yes / Yes** (`422 timesheet.self_approval`, `SubmittedBy`) | No | Branch | Not Wired | No | `timesheet.submitted`, `approved`, `rejected`; `trg_timesheets_guard`, `trg_timesheet_entries_guard` |

---

## 4. Approval Limits, Multi-Level Workflows & Unified Inbox Analysis

### 4.1 Role Approval Limits (`Role.ApprovalLimit`)
- Configured per company role (`UserAdminService.SaveRoleAsync`, `Role.ApprovalLimit: decimal?`, where `null` = unlimited).
- When a user holds multiple approver roles in the same company, `PermissionService.ResolveAsync` grants **unlimited** if *any* approver role has `ApprovalLimit == null`, otherwise takes `limits.Max()`.
- **Enforced on (14 workflows):** Manual Journals, Purchase Contracts, Purchase Orders, PO Amendments (`Max(New, Old)`), Supplier Invoice Match Exceptions, Supplier Debit Notes, Supplier Payments, Payment Proposals, Contra Vouchers, TDS Challans, Customer Refunds, Sales Contracts, Sales Orders, Sales Invoice Credit Holds, Customer Credit Notes, Stock Adjustments, Transit Shortage Write-Offs, Landed Cost Vouchers.
- **Known Defect (`RBAC-DEF-1`):** As documented in `docs/erp-role-permission-matrix.md` §1.4, `PermissionService.cs:34` checks only `[journal.approve, purchase.approve, payments.approve, sales.approve]` and **omits `inventory.approve`**, so custom roles granting *only* `inventory.approve` fail `EnsureWithinLimit` on Stock Adjustments, Transit Shortages, and Landed Costs.

### 4.2 Approval chains (`WorkflowService.cs`): enforced since 2026-12-25
Until 2026-12-25 chains could be set up, but nothing asked for them: a document was approved by the ordinary single approval. Now:

- **Set-up** (`/workflows`, `company.manage`): document type, amount from–to, active or not, 1–10 steps with a role and a label. An active chain is
  refused (`422 workflow.role_rights`) while a role may not open such documents, or the role of the last step lacks the approval permission or a
  high enough approval limit. The page warns when that becomes true later, or when fewer active people hold a role than it has steps.
- **Which chain** decides is worked out by the server from the document's own amount (journal: total debit; orders and bills: total; amendment: the
  larger of old and new value; production order: planned cost). Several matches: the highest minimum, then the lowest maximum, then the name.
- **Journals** means journals entered by hand. The entries that other documents post follow the approval of those documents; reversing a posted
  journal needs `journal.reverse` and no approval, as before.
- **A document under a chain waits for approval even where the company asks for none**, and takes effect only with the last step, in the same
  transaction, with the checks and postings of the ordinary approval.
- **Who decides a step**: a person who holds its role for the document's branch, may view the document, did not prepare or submit it, and decided no
  other step of it. The last step also needs the approval permission and limit of the ordinary approval. No permission or role is exempt.
- **Rejection** at any step (reason required) returns the document to its preparer; after the next submission the chain starts again.
- **Changing a chain** counts at once: waiting documents continue with the chain as it is now. An approval counts while the chain still has that role
  in that place. Switched off or out of range: the ordinary approval by one other person, whatever was approved before.
- **Evidence**: `document_approval_records` (append-only, with the label of the step) and the audit log (`workflow.step_approved`,
  `workflow.step_rejected`). Entries made before 2026-12-25 carry no label and count for nothing.
- **API**: the document's own `approve` / `reject`, the inbox, or `POST /workflows/document/{entityType}/{entityId}/decide` — all three go through
  the document's service. `GET /workflows/document/{entityType}/{entityId}` shows the chain of a document.
- **Not built**: deputies, reminders and escalation after a time limit, two people for one step at the same time, chains for other document types.

### 4.3 Unified Approval Inbox (`ApprovalInboxService.cs`) Coverage Gaps
- **17 Actionable Kinds (web + mobile):** `journals`, `purchase-requisitions`, `purchase-orders`, `po-amendments`, `supplier-invoices`, `supplier-payments`, `tds-challans`, `sales-orders`, `sales-invoices`, `customer-notes`, `stock-adjustments`, `production-orders`, `leave`, `advances`, `reimbursements`, `asset-transactions`, `payroll` (capped at `PerKind = 50` oldest-first with `Truncated` indicator).
- **10 Web-Only Count Badges:** `budgets`, `depreciation`, `supplier-debit-notes`, `contra-vouchers`, `customer-refunds`, `year-end`, `payment-proposals`, `supplier-banks`, `standard-costs`, `engineering-changes`. The dashboard and the inbox count through the same `PendingApprovalCounts`, so every kind the dashboard counts is in the inbox.
- **6 Approval Flows in neither the inbox nor the dashboard counts:** Purchase Contracts, Sales Contracts, Weekly Timesheets, Full & Final Settlements, Provision Runs, CRM Service Contracts. Approvers must currently visit each module's screen to review pending items.
- **Not Yet in `NotificationProcessor`:** those six, and Payment Proposals, Supplier Bank Account Requests, Standard Cost Releases and PLM ECOs.

---

## 5. Delegation, Escalation & Audit Trail Coverage

| Governance Capability | Current Status | Factual Evidence & Operational Impact |
|---|---|---|
| **Approval Delegation (Out-of-Office / Substitute)** | **Not Implemented** | Zero delegation entities, endpoints, or time-bounded proxy-approver tables exist anywhere in `backend/src/Rajex.Domain/` or `Services/`. Workaround: an administrator (`users.manage`) temporarily assigns the backup user to the approver role (audited via `user.roles_changed`). |
| **SLA Tracking & Auto-Escalation** | **Not Implemented** | No SLA deadline column, aging escalation timer, or background escalation job exists. (`DunningService` escalates customer overdue reminder levels 1→2→3, which is AR collections, not internal approval escalation.) |
| **Approval Request & Decision Notifications** | **Implemented (18 core flows)** | `NotificationProcessor` polls `audit_logs` every 15s (under PostgreSQL advisory lock) for 18 submission/exception events, alerts eligible non-maker approvers within branch & approval limit, auto-resolves pending alerts once decided, and notifies the maker on decision. Optional SMTP email delivery if `Email:Smtp` is configured. |
| **Immutable Audit Trail** | **Implemented (Database-Enforced)** | Every create/submit/approve/reject/post/reverse/cancel action calls `AuditWriter.Add(...)` inside the **same database transaction** as the state transition, recording `Timestamp`, `CompanyId`, `UserId`, `Action`, `EntityType`, `EntityId`, `Data` (JSON, PII/bank redacted), `CorrelationId`, and `IpAddress`. Table `audit_logs` is protected by PostgreSQL triggers `trg_audit_logs_append_only` (`BEFORE UPDATE OR DELETE`) and `trg_audit_logs_no_truncate` (`BEFORE TRUNCATE`) raising `ledger_integrity: audit_logs is append-only`. |
| **Database-Level Finality Guards** | **Implemented (124 Triggers)** | Across 64 migrations, 124 PostgreSQL triggers freeze posted/approved/closed/cancelled documents and their lines against direct SQL mutation or deletion (`ledger_integrity`), including explicit `trg_supplier_bank_accounts_guard`, `trg_document_approval_records_immutable`, `trg_po_amendments_guard`, `trg_payment_proposals_guard`, and `trg_standard_costs_guard`. |
