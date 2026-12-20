# VORNLO ERP — Data Model, Persistence & Integrity Specification

**Repository Baseline:** `dev/erp-master-build` at commit `bf2336f` (post PR #13 `G1–G6` and PR #14–#16 `P2.1–P2.18`)  
**Persistence Stack:** PostgreSQL 16 + EF Core 8 (`Npgsql.EntityFrameworkCore.PostgreSQL` + `UseSnakeCaseNamingConvention()`)  
**Verified Database Footprint:** **`215` PostgreSQL tables** (`214` top-level `DbSet<>` properties + `1` owned/join table `provision_rule_component`) across **`11` EF Core model files**, **`64` EF Core migrations** (`20261204081718_InitialSchema` → `20261220113505_P2MaintenanceCostJournal`, tracked in `__ef_migrations_history`), **`50` optimistic concurrency tokens (`xmin`)**, **`46` idempotency-guarded tables**, and **`127` active PostgreSQL triggers across `105` tables**.

---

## 1. Persistence Conventions & Scoping Architecture

### 1.1 Schema & Type Conventions (`RajexDbContext.cs` & `DesignTimeFactory.cs`)
- **Naming:** All table, column, index, and constraint names use PostgreSQL `snake_case` via `.UseSnakeCaseNamingConvention()`.
- **Primary Keys:** Client-generated UUIDs (`Guid Id = Guid.NewGuid()` on base class `Entity`).
- **Audit Columns:** Base class `Entity` provides `created_at`, `created_by`, `updated_at`, `updated_by`. `RajexDbContext.SaveChangesAsync` stamps `CreatedAt`/`CreatedBy` on `Added` and `UpdatedAt`/`UpdatedBy` on `Modified` from `ICurrentUserAccessor` (`HttpCurrentUserAccessor`).
- **Enums:** Persisted as readable strings (`HasConversion<string>()`, `varchar(20–40)`), never raw integers, so SQL triggers and reports read self-documenting statuses (`'Draft'`, `'Posted'`, `'Reversed'`, `'Cancelled'`).
- **Numeric Precision:** Money `numeric(18,2)`, stock/order quantities `numeric(18,3)`, unit rates/costs `numeric(18,4)`, UOM conversion factors `numeric(18,6)`, tax/discount percentages `numeric(5,2)`.
- **Referential Integrity:** `DeleteBehavior.Restrict` on all company, branch, party, account, item, and document FKs; `DeleteBehavior.Cascade` only on tightly owned child line tables while the parent is mutable (and guarded by PostgreSQL triggers once posted).

### 1.2 Multi-Tenancy, Branch Isolation & Security Scoping
- **Company Scoping (`company_id`):** **`139` of `215` tables** carry `company_id` directly (`ICompanyOwned`). The remaining `76` tables are either child/line tables inheriting tenant ownership via a required FK to a company-scoped parent (plus trigger checks like `rajex_journal_lines_guard` enforcing `line.company_id = journal.company_id`) or global identity/session tables (`companies`, `users`, `user_sessions`, `refresh_tokens`, `password_reset_tokens`, `user_two_factors`, `two_factor_challenges`, `two_factor_recovery_codes`, `role_permissions`, `notification_sources`, `user_notification_settings`).
- **Branch Scoping (`branch_id`):** **`57` of `215` tables** carry `branch_id` directly (`IBranchDocument` / branch-owned masters like `warehouses`, `employees`, `fixed_assets`, `equipment`, `work_centres`, `projects`).
- **Enforcement Mechanism & Honest Note on RLS:** Tenant and branch isolation are enforced at the **application layer** — `CompanyAccessAttribute` (filter order `-3000`, running before model validation) resolves `Actor` via `PermissionService` and returns `404 Not Found` for unauthorized company IDs (preventing tenant enumeration) and `403 module.disabled` for switched-off optional modules; every service query filters by `actor.CompanyId` and `actor.BranchScope`. **PostgreSQL Row-Level Security (RLS) is not currently enabled in the schema.**

### 1.3 Concurrency Control, Gap-Free Numbering & Idempotency
- **Optimistic Concurrency (`xmin`):** **`50` tables** map `uint Version` to PostgreSQL's system column `xmin` via `.IsRowVersion()` (reflected in `RajexDbContextModelSnapshot.cs`), raising `DbUpdateConcurrencyException` (`409 Conflict`) on lost updates.
- **Pessimistic Row & Advisory Locks (`39` services):**
  - `SELECT 1 FROM <table> WHERE id = ... FOR UPDATE` serialises concurrent approve/post/cancel/amend/clear requests.
  - `StockEngine.LockAsync` upserts missing `(item_id, warehouse_id)` rows (`ON CONFLICT DO NOTHING`) and acquires `FOR UPDATE` locks in **deterministic `(ItemId, WarehouseId)` sort order** to prevent deadlocks.
  - `SupplierAdvanceService` and `SupplierPaymentService` lock `supplier_payments` before `supplier_invoices` in deterministic order.
  - `JournalService.ResolveOpenPeriodAsync` acquires `SELECT 1 FROM accounting_periods ... FOR SHARE` on posting, serialising cleanly against `FinancialYearService.SetPeriodStatusAsync` which acquires `FOR UPDATE` on period close.
  - `EmailDispatcher` claims outbox rows with `FOR UPDATE SKIP LOCKED` for multi-instance API safety.
  - `pg_advisory_xact_lock` serialises company/year-scoped operations in `BankReconciliationService`, `BudgetService`, `MaintenanceService`, `NotificationProcessor`, `TdsService`, and `YearEndService`.
- **Gap-Free Transaction-Scoped Numbering (`SequenceService`):** Upserts `document_sequences (company_id, branch_id, financial_year_id, document_type)` inside the caller's active DB transaction (`RETURNING last_number, prefix`), formatting `{PREFIX}/{BRANCH}/{FY}/{000001}`. A rolled-back transaction releases the sequence lock with zero gaps.
- **Idempotency (`46` tables):** `46` transactional tables persist `idempotency_key` (with `final_settlements` also carrying `payment_idempotency_key`) enforced by unique `(company_id, idempotency_key)` indexes. Services check for an existing key before creation and catch `DbUpdateException` unique violations (`23505`) to replay the race winner transparently.

---

## 2. Core Cross-Module Entity Relationship Spine

```mermaid
erDiagram
    companies ||--o{ branches : owns
    companies ||--o{ financial_years : owns
    financial_years ||--o{ accounting_periods : contains
    companies ||--o{ accounts : chart_of_accounts
    companies ||--o{ journals : ledger
    journals ||--|{ journal_lines : lines
    accounts ||--o{ journal_lines : posts_to
    accounting_periods ||--o{ journals : period

    companies ||--o{ suppliers : vendors
    suppliers ||--o{ purchase_orders : orders
    purchase_orders ||--o{ purchase_order_amendments : amends
    purchase_orders ||--o{ goods_receipts : receives
    goods_receipts ||--o{ supplier_invoices : three_way_match
    supplier_invoices ||--o{ payment_allocations : settles
    supplier_payments ||--o{ payment_allocations : pays
    payment_proposals ||--o{ payment_proposal_lines : batches

    companies ||--o{ customers : buyers
    customers ||--o{ sales_orders : orders
    sales_orders ||--o{ deliveries : dispatches
    deliveries ||--o| pick_lists : picking
    deliveries ||--o{ delivery_packages : packing
    deliveries ||--o{ sales_invoices : bills
    sales_invoices ||--o{ receipt_allocations : settles
    customer_receipts ||--o{ receipt_allocations : collects

    companies ||--o{ items : sku_master
    companies ||--o{ warehouses : locations
    warehouses ||--o{ warehouse_bins : bin_hints
    items ||--o{ stock_balances : qty_val_use
    warehouses ||--o{ stock_balances : holds
    items ||--o{ stock_movements : append_only_ledger
    items ||--o{ material_reservations : hard_reserves

    items ||--o{ boms : recipe
    boms ||--o{ bom_revisions : plm_history
    boms ||--o{ production_orders : manufactures
    production_orders ||--o{ production_confirmations : shop_floor
    goods_receipts ||--o{ inspection_lots : incoming_qc
    production_orders ||--o{ inspection_lots : final_qc

    equipment ||--o{ maintenance_work_orders : repairs
    maintenance_work_orders ||--o{ stock_adjustments : spares
    maintenance_work_orders }o--o| journals : cost_journal

    companies ||--o{ employees : staff
    payroll_runs ||--|{ payslips : computes
    employees ||--o{ payslips : receives
```

---

## 3. Complete 12-Domain Schema Catalog (`215` Tables Verified)

*Legend:* `company_id` / `branch_id`: `Y` = direct column, `-` = scoped via parent FK or global auth table. `Concurrency`: `xmin` = PostgreSQL row-version optimistic lock. `Idempotency`: column name(s) backed by unique index. All tables below are verified directly against `RajexDbContextModelSnapshot.cs` and `RajexDbContext*.cs`.

### 3.1 Identity, Company & Tenant (`17` tables)

| PostgreSQL Table | EF Core `DbSet` | Domain Entity | `company_id` | `branch_id` | Concurrency | Idempotency | Unique Keys / Partial Indexes | Active Triggers |
| :--- | :--- | :--- | :---: | :---: | :---: | :--- | :--- | :--- |
| `accounting_periods` | `AccountingPeriods` | `AccountingPeriod` | Y | - | - | - | `(CompanyId, StartDate)` | - |
| `branches` | `Branches` | `Branch` | Y | - | - | - | `(CompanyId, Code)` | - |
| `companies` | `Companies` | `Company` | - | - | - | - | `(Code)` | `trg_companies_valuation` |
| `company_security_policies` | `CompanySecurityPolicies` | `CompanySecurityPolicy` | Y | - | - | - | - (PK `CompanyId`) | - |
| `departments` | `Departments` | `Department` | Y | - | - | - | `(CompanyId, Code)` | - |
| `document_sequences` | `DocumentSequences` | `DocumentSequence` | Y | Y | - | - | `(CompanyId, BranchId, FinancialYearId, DocumentType)` | - |
| `financial_years` | `FinancialYears` | `FinancialYear` | Y | - | - | - | `(CompanyId, Code)` | - |
| `password_reset_tokens` | `PasswordResetTokens` | `PasswordResetToken` | - | - | - | - | `(TokenHash)` | - |
| `refresh_tokens` | `RefreshTokens` | `RefreshToken` | - | - | - | - | `(TokenHash)` | - |
| `role_permissions` | `RolePermissions` | `RolePermission` | - | - | - | - | - (Composite PK `RoleId, Permission`) | - |
| `roles` | `Roles` | `Role` | Y | - | - | - | `(CompanyId, Name)` | - |
| `two_factor_challenges` | `TwoFactorChallenges` | `TwoFactorChallenge` | - | - | - | - | `(TokenHash)` | - |
| `two_factor_recovery_codes` | `TwoFactorRecoveryCodes` | `TwoFactorRecoveryCode` | - | - | - | - | `(CodeHash)` | - |
| `user_company_roles` | `UserCompanyRoles` | `UserCompanyRole` | Y | Y | - | - | `(UserId, CompanyId, RoleId, BranchId)` | - |
| `user_sessions` | `UserSessions` | `UserSession` | - | - | - | - | `(UserId, InstallationId)` `[revoked_at IS NULL AND installation_id IS NOT NULL]` | - |
| `user_two_factors` | `UserTwoFactors` | `UserTwoFactor` | - | - | - | - | - (PK `UserId`) | - |
| `users` | `Users` | `User` | - | - | - | - | `(NormalizedEmail)` | - |

### 3.2 GL, Journals, Accruals, Clearing, Controlling, Budgets & Fixed Assets (`22` tables)

| PostgreSQL Table | EF Core `DbSet` | Domain Entity | `company_id` | `branch_id` | Concurrency | Idempotency | Unique Keys / Partial Indexes | Active Triggers |
| :--- | :--- | :--- | :---: | :---: | :---: | :--- | :--- | :--- |
| `accounts` | `Accounts` | `Account` | Y | - | - | - | `(CompanyId, Code)` | - |
| `asset_book_entries` | `AssetBookEntries` | `AssetBookEntry` | Y | - | - | - | - | `trg_asset_book_entries_append_only` |
| `asset_categories` | `AssetCategories` | `AssetCategory` | Y | - | `xmin` | - | `(CompanyId, Code)` | - |
| `asset_category_tax_rates` | `AssetCategoryTaxRates` | `AssetCategoryTaxRate` | - | - | - | - | `(AssetCategoryId, EffectiveFrom)` | - |
| `asset_transactions` | `AssetTransactions` | `AssetTransaction` | Y | - | `xmin` | `idempotency_key` | `(AssetId)` `[status = 'Pending']`; `(CompanyId, IdempotencyKey)` `[NOT NULL]` | - |
| `asset_verification_lines` | `AssetVerificationLines` | `AssetVerificationLine` | - | - | - | - | `(VerificationId, AssetId)`; `(VerificationId, LineNo)` | `trg_asset_verification_lines_guard` |
| `asset_verifications` | `AssetVerifications` | `AssetVerification` | Y | Y | - | `idempotency_key` | `(BranchId)` `[status = 'Open']`; `(CompanyId, IdempotencyKey)` `[NOT NULL]`; `(CompanyId, Number)` | `trg_asset_verifications_guard` |
| `budget_lines` | `BudgetLines` | `BudgetLine` | - | - | - | - | `(BudgetId, AccountId, Month)` | `trg_budget_lines_guard` |
| `budgets` | `Budgets` | `Budget` | Y | Y | `xmin` | - | `(CompanyId, FinancialYearId, BranchId)` `[status IN ('Draft', 'PendingApproval')]` | `trg_budgets_guard` |
| `company_currencies` | `CompanyCurrencies` | `CompanyCurrency` | Y | - | - | - | `(CompanyId, Code)` | - |
| `cost_centres` | `CostCentres` | `CostCentre` | Y | - | - | - | `(CompanyId, Code)` | - |
| `depreciation_lines` | `DepreciationLines` | `DepreciationLine` | - | Y | - | - | `(DepreciationRunId, AssetId)` | `trg_depreciation_lines_guard` |
| `depreciation_runs` | `DepreciationRuns` | `DepreciationRun` | Y | - | `xmin` | `idempotency_key` | `(CompanyId)` `[status = 'Draft']`; `(CompanyId, IdempotencyKey)` `[NOT NULL]`; `(CompanyId, Month)` `[status <> 'Reversed']` | - |
| `exchange_rates` | `ExchangeRates` | `ExchangeRate` | Y | - | - | - | `(CompanyId, CurrencyCode, EffectiveDate)` | - |
| `fixed_assets` | `FixedAssets` | `FixedAsset` | Y | Y | `xmin` | - | `(CompanyId, Code)` | - |
| `gl_clearing_lines` | `GlClearingLines` | `GlClearingLine` | Y | - | - | - | `(JournalLineId)` `[active]` | `trg_gl_clearing_lines_guard` |
| `gl_clearings` | `GlClearings` | `GlClearing` | Y | - | - | `idempotency_key` | `(CompanyId, IdempotencyKey)` `[NOT NULL]`; `(CompanyId, Number)` | `trg_gl_clearings_guard`, `trg_gl_clearings_reversed` |
| `internal_orders` | `InternalOrders` | `InternalOrder` | Y | - | - | - | `(CompanyId, Code)` | - |
| `journal_lines` | `JournalLines` | `JournalLine` | Y | - | - | - | `(JournalId, LineNo)` | `trg_journal_lines_guard` |
| `journals` | `Journals` | `Journal` | Y | Y | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)`; `(CompanyId, Number)` | `trg_journals_guard`, `trg_journals_auto_reverse_guard` |
| `profit_centres` | `ProfitCentres` | `ProfitCentre` | Y | - | - | - | `(CompanyId, Code)` | - |
| `year_end_closings` | `YearEndClosings` | `YearEndClosing` | Y | - | `xmin` | `idempotency_key` | `(FinancialYearId)` `[status = 'PendingApproval']`; `(CompanyId, IdempotencyKey)` `[NOT NULL]` | - |

### 3.3 AP, AR, Banking, Payment Proposals & Dunning (`27` tables)

| PostgreSQL Table | EF Core `DbSet` | Domain Entity | `company_id` | `branch_id` | Concurrency | Idempotency | Unique Keys / Partial Indexes | Active Triggers |
| :--- | :--- | :--- | :---: | :---: | :---: | :--- | :--- | :--- |
| `bank_match_journal_lines` | `BankMatchJournalLines` | `BankMatchJournalLine` | - | - | - | - | `(JournalLineId)` | `trg_bank_match_journal_lines_check`, `trg_bank_match_journal_lines_guard` |
| `bank_match_statement_lines` | `BankMatchStatementLines` | `BankMatchStatementLine` | - | - | - | - | `(StatementLineId)` | `trg_bank_match_statement_lines_check`, `trg_bank_match_statement_lines_guard` |
| `bank_matches` | `BankMatches` | `BankMatch` | Y | - | - | - | - | `trg_bank_matches_check`, `trg_bank_matches_guard` |
| `bank_statement_lines` | `BankStatementLines` | `BankStatementLine` | Y | - | - | - | `(StatementId, LineNo)` | `trg_bank_statement_lines_guard` |
| `bank_statements` | `BankStatements` | `BankStatement` | Y | - | - | - | `(BankAccountId, ContentHash)` | `trg_bank_statements_guard` |
| `collection_notes` | `CollectionNotes` | `CollectionNote` | Y | - | - | - | - | `trg_collection_notes_guard` |
| `contra_vouchers` | `ContraVouchers` | `ContraVoucher` | Y | Y | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)`; `(CompanyId, Number)` | `trg_contra_vouchers_guard` |
| `customer_note_lines` | `CustomerNoteLines` | `CustomerNoteLine` | - | - | - | - | `(NoteId, LineNo)` | `trg_customer_note_lines_guard` |
| `customer_notes` | `CustomerNotes` | `CustomerNote` | Y | Y | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)`; `(CompanyId, Number)` | `trg_customer_notes_guard`, `trg_customer_notes_amount`, `trg_customer_notes_stock` |
| `customer_receipts` | `CustomerReceipts` | `CustomerReceipt` | Y | Y | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)`; `(CompanyId, Number)` | `trg_customer_receipts_guard`, `trg_customer_receipts_amount` |
| `customer_refunds` | `CustomerRefunds` | `CustomerRefund` | Y | Y | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)`; `(CompanyId, Number)` | `trg_customer_refunds_guard`, `trg_customer_refunds_amount` |
| `dunning_notice_lines` | `DunningNoticeLines` | `DunningNoticeLine` | - | - | - | - | - | `trg_dunning_notice_lines_guard` |
| `dunning_notices` | `DunningNotices` | `DunningNotice` | Y | Y | - | `idempotency_key` | `(CompanyId, IdempotencyKey)` `[NOT NULL]`; `(CompanyId, Number)`; `(CustomerId, NoticeDate)` `[status = 'Issued']` | `trg_dunning_notices_guard` |
| `payment_allocations` | `PaymentAllocations` | `PaymentAllocation` | - | - | - | - | `(PaymentId, SupplierInvoiceId)` | `trg_payment_allocations_guard` |
| `payment_proposal_lines` | `PaymentProposalLines` | `PaymentProposalLine` | - | - | - | - | `(ProposalId, SupplierInvoiceId)` | `trg_payment_proposal_lines_guard` |
| `payment_proposals` | `PaymentProposals` | `PaymentProposal` | Y | Y | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)`; `(CompanyId, Number)` | `trg_payment_proposals_guard` |
| `receipt_allocations` | `ReceiptAllocations` | `ReceiptAllocation` | - | - | - | - | `(ReceiptId, SalesInvoiceId)` | `trg_receipt_allocations_guard` |
| `sales_invoice_lines` | `SalesInvoiceLines` | `SalesInvoiceLine` | - | - | - | - | `(SalesInvoiceId, LineNo)` | `trg_sales_invoice_lines_guard` |
| `sales_invoices` | `SalesInvoices` | `SalesInvoice` | Y | Y | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)`; `(CompanyId, Irn)` `[irn IS NOT NULL]`; `(CompanyId, Number)` | `trg_sales_invoices_guard`, `trg_sales_invoices_amount` |
| `supplier_advance_adjustments` | `SupplierAdvanceAdjustments` | `SupplierAdvanceAdjustment` | Y | - | - | `idempotency_key` | `(CompanyId, IdempotencyKey)` `[NOT NULL]` | `trg_supplier_advance_adjustments_guard` |
| `supplier_debit_note_lines` | `SupplierDebitNoteLines` | `SupplierDebitNoteLine` | - | - | - | - | `(NoteId, LineNo)` | `trg_supplier_debit_note_lines_guard` |
| `supplier_debit_notes` | `SupplierDebitNotes` | `SupplierDebitNote` | Y | Y | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)`; `(CompanyId, Number)` | `trg_supplier_debit_notes_guard`, `trg_supplier_debit_notes_amount` |
| `supplier_invoice_lines` | `SupplierInvoiceLines` | `SupplierInvoiceLine` | - | - | - | - | `(SupplierInvoiceId, LineNo)` | `trg_supplier_invoice_lines_guard` |
| `supplier_invoices` | `SupplierInvoices` | `SupplierInvoice` | Y | Y | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)`; `(CompanyId, Number)`; `(CompanyId, SupplierId, NormalizedNumber)` `[status <> 'Cancelled']` | `trg_supplier_invoices_guard`, `trg_supplier_invoices_amount` |
| `supplier_payments` | `SupplierPayments` | `SupplierPayment` | Y | Y | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)`; `(CompanyId, Number)` | `trg_supplier_payments_guard`, `trg_supplier_payments_amount` |
| `vendor_reconciliations` | `VendorReconciliations` | `VendorReconciliation` | Y | - | - | `idempotency_key` | `(CompanyId, IdempotencyKey)` `[NOT NULL]`; `(CompanyId, Number)` | `trg_vendor_reconciliations_guard` |
| `vendor_statement_lines` | `VendorStatementLines` | `VendorStatementLine` | - | - | - | - | `(ReconciliationId, LineNo)`; `(ReconciliationId, MatchedJournalLineId)` `[NOT NULL]` | `trg_vendor_statement_lines_guard` |

### 3.4 Tax, GST & TDS (`6` tables)

| PostgreSQL Table | EF Core `DbSet` | Domain Entity | `company_id` | `branch_id` | Concurrency | Idempotency | Unique Keys / Partial Indexes | Active Triggers |
| :--- | :--- | :--- | :---: | :---: | :---: | :--- | :--- | :--- |
| `gst_portal_requests` | `GstPortalRequests` | `GstPortalRequest` | Y | - | - | - | - | - |
| `gst_rate_slabs` | `GstRateSlabs` | `GstRateSlab` | Y | - | - | - | `(CompanyId, Rate, EffectiveFrom)` | - |
| `tds_challan_lines` | `TdsChallanLines` | `TdsChallanLine` | - | - | - | - | `(ChallanId, LineNo)` | - |
| `tds_challans` | `TdsChallans` | `TdsChallan` | Y | Y | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)` `[NOT NULL]`; `(CompanyId, Number)` `[NOT NULL]` | - |
| `tds_section_rates` | `TdsSectionRates` | `TdsSectionRate` | - | - | - | - | `(TdsSectionId, EffectiveFrom)` | - |
| `tds_sections` | `TdsSections` | `TdsSection` | Y | - | `xmin` | - | `(CompanyId, Code)` | - |

### 3.5 MM — Purchasing, PR, RFQ, PO, Amendments, GRN & Contracts (`16` tables)

| PostgreSQL Table | EF Core `DbSet` | Domain Entity | `company_id` | `branch_id` | Concurrency | Idempotency | Unique Keys / Partial Indexes | Active Triggers |
| :--- | :--- | :--- | :---: | :---: | :---: | :--- | :--- | :--- |
| `goods_receipt_lines` | `GoodsReceiptLines` | `GoodsReceiptLine` | - | - | - | - | `(GoodsReceiptId, LineNo)` | `trg_goods_receipt_lines_guard`, `trg_goods_receipt_lines_stock` |
| `goods_receipts` | `GoodsReceipts` | `GoodsReceipt` | Y | Y | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)`; `(CompanyId, Number)` | `trg_goods_receipts_guard`, `trg_goods_receipts_amount`, `trg_goods_receipts_stock` |
| `purchase_contract_lines` | `PurchaseContractLines` | `PurchaseContractLine` | - | - | - | - | `(ContractId, LineNo)` | `trg_purchase_contract_lines_guard` |
| `purchase_contracts` | `PurchaseContracts` | `PurchaseContract` | Y | Y | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)`; `(CompanyId, Number)` | `trg_purchase_contracts_guard` |
| `purchase_order_amendment_lines` | `PurchaseOrderAmendmentLines` | `PurchaseOrderAmendmentLine` | - | - | - | - | - | `trg_po_amendment_lines_guard` |
| `purchase_order_amendments` | `PurchaseOrderAmendments` | `PurchaseOrderAmendment` | Y | - | - | `idempotency_key` | `(PurchaseOrderId)` `[status = 'PendingApproval']`; `(CompanyId, IdempotencyKey)` `[NOT NULL]`; `(PurchaseOrderId, AmendmentNo)` `[status = 'Applied']` | `trg_po_amendments_guard` |
| `purchase_order_lines` | `PurchaseOrderLines` | `PurchaseOrderLine` | - | - | - | - | `(PurchaseOrderId, LineNo)` | `trg_purchase_order_lines_guard` |
| `purchase_orders` | `PurchaseOrders` | `PurchaseOrder` | Y | Y | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)`; `(CompanyId, Number)` | `trg_purchase_orders_guard` |
| `purchase_requisition_lines` | `PurchaseRequisitionLines` | `PurchaseRequisitionLine` | - | - | - | - | `(RequisitionId, LineNo)` | - |
| `purchase_requisitions` | `PurchaseRequisitions` | `PurchaseRequisition` | Y | Y | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)`; `(CompanyId, Number)` | - |
| `rfq_suppliers` | `RfqSuppliers` | `RfqSupplier` | - | - | - | - | `(RfqId, SupplierId)` | `trg_rfq_suppliers_guard` |
| `rfqs` | `Rfqs` | `Rfq` | Y | Y | `xmin` | `idempotency_key` | `(RequisitionId)` `[status IN ('Draft', 'Issued')]`; `(CompanyId, IdempotencyKey)` `[NOT NULL]`; `(CompanyId, Number)` `[NOT NULL]` | `trg_rfqs_guard` |
| `supplier_bank_accounts` | `SupplierBankAccounts` | `SupplierBankAccount` | Y | - | - | - | `(SupplierId, Status)` `[status IN ('Pending', 'Active')]` | `trg_supplier_bank_accounts_guard` |
| `supplier_quotation_lines` | `SupplierQuotationLines` | `SupplierQuotationLine` | - | - | - | - | `(QuotationId, LineNo)` | - |
| `supplier_quotations` | `SupplierQuotations` | `SupplierQuotation` | Y | Y | `xmin` | `idempotency_key` | `(RequisitionId)` `[status = 'Selected']`; `(CompanyId, IdempotencyKey)`; `(CompanyId, Number)` | - |
| `suppliers` | `Suppliers` | `Supplier` | Y | - | - | - | `(CompanyId, Code)` | - |

### 3.6 IM / WM — Stock Engine, Valuation, Reservations, Pick/Pack & Cycle Count (`32` tables)

| PostgreSQL Table | EF Core `DbSet` | Domain Entity | `company_id` | `branch_id` | Concurrency | Idempotency | Unique Keys / Partial Indexes | Active Triggers |
| :--- | :--- | :--- | :---: | :---: | :---: | :--- | :--- | :--- |
| `cycle_count_lines` | `CycleCountLines` | `CycleCountLine` | - | - | - | - | `(CountId, ItemId)`; `(CountId, LineNo)` | `trg_cycle_count_lines_guard` |
| `cycle_count_plans` | `CycleCountPlans` | `CycleCountPlan` | Y | - | - | - | `(CompanyId, WarehouseId)` | - |
| `cycle_counts` | `CycleCounts` | `CycleCount` | Y | Y | - | `idempotency_key` | `(CompanyId, IdempotencyKey)`; `(CompanyId, Number)` | `trg_cycle_counts_guard` |
| `delivery_package_lines` | `DeliveryPackageLines` | `DeliveryPackageLine` | - | - | - | - | `(PackageId, DeliveryLineId)` | `trg_delivery_package_lines_guard` |
| `delivery_packages` | `DeliveryPackages` | `DeliveryPackage` | Y | - | - | - | `(DeliveryId, PackageNo)` | `trg_delivery_packages_guard` |
| `item_categories` | `ItemCategories` | `ItemCategory` | Y | - | - | - | `(CompanyId, Code)` | - |
| `item_planning_profiles` | `ItemPlanningProfiles` | `ItemPlanningProfile` | Y | - | - | - | `(ItemId)` | - |
| `item_units` | `ItemUnits` | `ItemUnit` | Y | - | - | - | `(ItemId, UnitId)` | - |
| `items` | `Items` | `Item` | Y | - | - | - | `(CompanyId, Barcode)` `[barcode IS NOT NULL]`; `(CompanyId, Code)` | `trg_items_stock` |
| `landed_cost_allocations` | `LandedCostAllocations` | `LandedCostAllocation` | - | - | - | - | - | `trg_landed_cost_allocations_append_only` |
| `landed_cost_charges` | `LandedCostCharges` | `LandedCostCharge` | - | - | - | - | `(VoucherId, LineNo)` | `trg_landed_cost_charges_guard` |
| `landed_cost_receipts` | `LandedCostReceipts` | `LandedCostReceipt` | - | - | - | - | `(VoucherId, GoodsReceiptId)` | `trg_landed_cost_receipts_guard` |
| `landed_cost_vouchers` | `LandedCostVouchers` | `LandedCostVoucher` | Y | Y | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)`; `(CompanyId, Number)` | `trg_landed_cost_vouchers_guard` |
| `material_reservations` | `MaterialReservations` | `MaterialReservation` | Y | Y | `xmin` | - | `(SourceId, ItemId)` | `trg_material_reservations_guard` |
| `pick_list_lines` | `PickListLines` | `PickListLine` | - | - | - | - | `(PickListId, LineNo)` | `trg_pick_list_lines_guard` |
| `pick_lists` | `PickLists` | `PickList` | Y | Y | - | `idempotency_key` | `(DeliveryId)` `[status <> 'Cancelled']`; `(CompanyId, IdempotencyKey)` `[NOT NULL]`; `(CompanyId, Number)` | `trg_pick_lists_guard` |
| `serial_numbers` | `SerialNumbers` | `SerialNumber` | Y | - | - | - | `(CompanyId, ItemId, SerialNo)` | - |
| `stock_adjustment_lines` | `StockAdjustmentLines` | `StockAdjustmentLine` | - | - | - | - | `(AdjustmentId, LineNo)` | `trg_stock_adjustment_lines_guard` |
| `stock_adjustments` | `StockAdjustments` | `StockAdjustment` | Y | Y | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)`; `(CompanyId, Number)` | `trg_stock_adjustments_guard`, `trg_stock_adjustments_fields` |
| `stock_balances` | `StockBalances` | `StockBalance` | Y | - | - | - | `(ItemId, WarehouseId)` | - |
| `stock_batches` | `StockBatches` | `StockBatch` | Y | - | - | - | `(ItemId, WarehouseId, BatchNo)` | - |
| `stock_layer_consumptions` | `StockLayerConsumptions` | `StockLayerConsumption` | - | - | - | - | - | `trg_stock_layer_consumptions_append_only` |
| `stock_layers` | `StockLayers` | `StockLayer` | Y | - | - | - | `(MovementId)` | - |
| `stock_movement_serials` | `StockMovementSerials` | `StockMovementSerial` | - | - | - | - | `(MovementId, SerialId)` | `trg_stock_movement_serials_append_only` |
| `stock_movements` | `StockMovements` | `StockMovement` | Y | Y | - | - | `(ReversalOfId)`; `(Sequence)` | `trg_stock_movements_append_only` |
| `stock_transfer_lines` | `StockTransferLines` | `StockTransferLine` | - | - | - | - | `(TransferId, LineNo)` | `trg_stock_transfer_lines_guard` |
| `stock_transfer_receipt_lines` | `StockTransferReceiptLines` | `StockTransferReceiptLine` | - | - | - | - | - | `trg_stock_transfer_receipt_lines_append_only` |
| `stock_transfer_receipts` | `StockTransferReceipts` | `StockTransferReceipt` | Y | Y | - | `idempotency_key` | `(CompanyId, IdempotencyKey)` | `trg_stock_transfer_receipts_append_only` |
| `stock_transfers` | `StockTransfers` | `StockTransfer` | Y | Y | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)`; `(CompanyId, Number)` | `trg_stock_transfers_guard`, `trg_stock_transfers_fields` |
| `units` | `Units` | `Unit` | Y | - | - | - | `(CompanyId, Code)` | - |
| `warehouse_bins` | `WarehouseBins` | `WarehouseBin` | Y | - | - | - | `(WarehouseId, Code)` | - |
| `warehouses` | `Warehouses` | `Warehouse` | Y | Y | - | - | `(CompanyId, Code)` | - |

### 3.7 SD — Customers, Price Lists, Quotes, Contracts, SO & Deliveries (`12` tables)

| PostgreSQL Table | EF Core `DbSet` | Domain Entity | `company_id` | `branch_id` | Concurrency | Idempotency | Unique Keys / Partial Indexes | Active Triggers |
| :--- | :--- | :--- | :---: | :---: | :---: | :--- | :--- | :--- |
| `customers` | `Customers` | `Customer` | Y | - | - | - | `(CompanyId, Code)` | - |
| `deliveries` | `Deliveries` | `Delivery` | Y | Y | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)`; `(CompanyId, Number)` | `trg_deliveries_guard`, `trg_deliveries_stock` |
| `delivery_lines` | `DeliveryLines` | `DeliveryLine` | - | - | - | - | `(DeliveryId, LineNo)` | `trg_delivery_lines_guard`, `trg_delivery_lines_stock` |
| `price_list_items` | `PriceListItems` | `PriceListItem` | - | - | - | - | `(PriceListId, ItemId, MinQuantity)` | - |
| `price_lists` | `PriceLists` | `PriceList` | Y | - | - | - | `(CompanyId, Code)` | - |
| `sales_contract_lines` | `SalesContractLines` | `SalesContractLine` | - | - | - | - | `(ContractId, LineNo)` | `trg_sales_contract_lines_guard` |
| `sales_contracts` | `SalesContracts` | `SalesContract` | Y | Y | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)`; `(CompanyId, Number)` | `trg_sales_contracts_guard` |
| `sales_order_lines` | `SalesOrderLines` | `SalesOrderLine` | - | - | - | - | `(SalesOrderId, LineNo)` | `trg_sales_order_lines_guard` |
| `sales_orders` | `SalesOrders` | `SalesOrder` | Y | Y | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)`; `(CompanyId, Number)` | `trg_sales_orders_guard` |
| `sales_quotation_lines` | `SalesQuotationLines` | `SalesQuotationLine` | - | - | - | - | `(QuotationId, LineNo)` | - |
| `sales_quotations` | `SalesQuotations` | `SalesQuotation` | Y | Y | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)`; `(CompanyId, Number)` | - |
| `salespersons` | `Salespersons` | `Salesperson` | Y | - | - | - | `(CompanyId, Code)` | - |

### 3.8 PP / MES — BOM, Routing, Work Centres, Production, Standard Cost & Job Work (`12` tables)

| PostgreSQL Table | EF Core `DbSet` | Domain Entity | `company_id` | `branch_id` | Concurrency | Idempotency | Unique Keys / Partial Indexes | Active Triggers |
| :--- | :--- | :--- | :---: | :---: | :---: | :--- | :--- | :--- |
| `bom_lines` | `BomLines` | `BomLine` | - | - | - | - | `(BomId, LineNo)` | - |
| `boms` | `Boms` | `Bom` | Y | - | - | - | `(CompanyId, Code)` | - |
| `job_work_issue_lines` | `JobWorkIssueLines` | `JobWorkIssueLine` | - | - | - | - | `(JobWorkOrderId, LineNo)` | - |
| `job_work_orders` | `JobWorkOrders` | `JobWorkOrder` | Y | Y | - | - | `(CompanyId, Number)` | - |
| `job_work_receipts` | `JobWorkReceipts` | `JobWorkReceipt` | - | - | - | - | `(JobWorkOrderId, ReceiptNumber)` | - |
| `production_confirmations` | `ProductionConfirmations` | `ProductionConfirmation` | Y | Y | - | `idempotency_key` | `(CompanyId, IdempotencyKey)` | `trg_production_confirmations_guard` |
| `production_order_components` | `ProductionOrderComponents` | `ProductionOrderComponent` | - | - | - | - | `(ProductionOrderId, LineNo)` | - |
| `production_orders` | `ProductionOrders` | `ProductionOrder` | Y | Y | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)` `[NOT NULL]`; `(CompanyId, Number)` | - |
| `routing_operations` | `RoutingOperations` | `RoutingOperation` | Y | - | - | - | `(BomId, Sequence)` | - |
| `standard_cost_lines` | `StandardCostLines` | `StandardCostLine` | - | - | - | - | `(StandardCostId, LineNo)` | `trg_standard_cost_lines_guard` |
| `standard_costs` | `StandardCosts` | `StandardCost` | Y | - | - | - | `(ItemId, EffectiveFrom)` `[status = 'Released']` | `trg_standard_costs_guard` |
| `work_centres` | `WorkCentres` | `WorkCentre` | Y | Y | - | - | `(CompanyId, Code)` | - |

### 3.9 QM — Inspection Plans, Lots, NCR, CAPA & Gauges (`7` tables)

| PostgreSQL Table | EF Core `DbSet` | Domain Entity | `company_id` | `branch_id` | Concurrency | Idempotency | Unique Keys / Partial Indexes | Active Triggers |
| :--- | :--- | :--- | :---: | :---: | :---: | :--- | :--- | :--- |
| `calibration_records` | `CalibrationRecords` | `CalibrationRecord` | Y | - | - | - | - | `trg_calibration_records_guard` |
| `capa_actions` | `CapaActions` | `CapaAction` | - | - | - | - | `(NcrId, LineNo)` | `trg_capa_actions_guard` |
| `gauges` | `Gauges` | `Gauge` | Y | - | - | - | `(CompanyId, Code)` | - |
| `inspection_characteristics` | `InspectionCharacteristics` | `InspectionCharacteristic` | - | - | - | - | `(LotId, LineNo)` | `trg_inspection_characteristics_guard` |
| `inspection_lots` | `InspectionLots` | `InspectionLot` | Y | Y | - | `idempotency_key` | `(CompanyId, IdempotencyKey)`; `(CompanyId, Number)` | `trg_inspection_lots_guard` |
| `inspection_plan_characteristics` | `InspectionPlanCharacteristics` | `InspectionPlanCharacteristic` | Y | - | - | - | `(ItemId, Sequence)` | - |
| `non_conformances` | `NonConformances` | `NonConformance` | Y | Y | - | - | `(CompanyId, Number)` | `trg_non_conformances_guard` |

### 3.10 PM — Equipment, Maintenance Plans & Work Orders (`3` tables)

| PostgreSQL Table | EF Core `DbSet` | Domain Entity | `company_id` | `branch_id` | Concurrency | Idempotency | Unique Keys / Partial Indexes | Active Triggers |
| :--- | :--- | :--- | :---: | :---: | :---: | :--- | :--- | :--- |
| `equipment` | `Equipment` | `Equipment` | Y | Y | - | - | `(CompanyId, Code)` | - |
| `maintenance_plans` | `MaintenancePlans` | `MaintenancePlan` | Y | - | - | - | - | - |
| `maintenance_work_orders` | `MaintenanceWorkOrders` | `MaintenanceWorkOrder` | Y | Y | - | `idempotency_key` | `(CompanyId, IdempotencyKey)`; `(CompanyId, Number)` | `trg_maintenance_work_orders_guard` |

### 3.11 HR, Payroll, Statutory, Provisions, Settlements & Workforce (`37` tables)

| PostgreSQL Table | EF Core `DbSet` | Domain Entity | `company_id` | `branch_id` | Concurrency | Idempotency | Unique Keys / Partial Indexes | Active Triggers |
| :--- | :--- | :--- | :---: | :---: | :---: | :--- | :--- | :--- |
| `attendance_entries` | `AttendanceEntries` | `AttendanceEntry` | Y | - | - | - | `(EmployeeId, Date)` | - |
| `attendance_months` | `AttendanceMonths` | `AttendanceMonth` | Y | - | `xmin` | - | `(CompanyId, Month)` | - |
| `attendance_summaries` | `AttendanceSummaries` | `AttendanceSummary` | - | - | - | - | `(AttendanceMonthId, EmployeeId)` | - |
| `designations` | `Designations` | `Designation` | Y | - | - | - | `(CompanyId, Code)` | - |
| `employee_advances` | `EmployeeAdvances` | `EmployeeAdvance` | Y | Y | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)` `[NOT NULL]` | - |
| `employee_cost_rates` | `EmployeeCostRates` | `EmployeeCostRate` | Y | - | - | - | `(EmployeeId, EffectiveFrom)` | `trg_employee_cost_rates_guard` |
| `employees` | `Employees` | `Employee` | Y | Y | `xmin` | - | `(CompanyId, Code)`; `(CompanyId, Pan)` `[pan IS NOT NULL]` | - |
| `employment_events` | `EmploymentEvents` | `EmploymentEvent` | Y | - | - | - | - | `trg_employment_events_append_only` |
| `final_settlement_lines` | `FinalSettlementLines` | `FinalSettlementLine` | - | - | - | - | `(FinalSettlementId, LineNo)` | `trg_final_settlement_lines_guard` |
| `final_settlements` | `FinalSettlements` | `FinalSettlement` | Y | Y | `xmin` | `idempotency_key`, `payment_idempotency_key` | `(CompanyId, IdempotencyKey)` `[NOT NULL]`; `(CompanyId, PaymentIdempotencyKey)` `[NOT NULL]`; `(EmployeeId, ExitDate)` `[status <> 'Cancelled']` | - |
| `holidays` | `Holidays` | `Holiday` | Y | Y | - | - | - | - |
| `leave_applications` | `LeaveApplications` | `LeaveApplication` | Y | - | `xmin` | - | - | - |
| `leave_ledger` | `LeaveLedger` | `LeaveLedgerEntry` | Y | - | - | - | - | `trg_leave_ledger_append_only` |
| `leave_types` | `LeaveTypes` | `LeaveType` | Y | - | `xmin` | - | `(CompanyId, Code)` | - |
| `pay_component_bases` | `PayComponentBases` | `PayComponentBase` | - | - | - | - | `(PayComponentId, BaseComponentId)` | - |
| `pay_component_rates` | `PayComponentRates` | `PayComponentRate` | - | - | - | - | `(PayComponentId, EffectiveFrom)` | - |
| `pay_component_slabs` | `PayComponentSlabs` | `PayComponentSlab` | - | - | - | - | - | - |
| `pay_components` | `PayComponents` | `PayComponent` | Y | - | `xmin` | - | `(CompanyId, Code)` | - |
| `payroll_runs` | `PayrollRuns` | `PayrollRun` | Y | - | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)` `[NOT NULL]`; `(CompanyId, Month)` `[status <> 'Cancelled']` | - |
| `payslip_emails` | `PayslipEmails` | `PayslipEmail` | Y | - | - | - | `(PayslipId)` | - |
| `payslip_lines` | `PayslipLines` | `PayslipLine` | - | - | - | - | `(PayslipId, LineNo)` | `trg_payslip_lines_guard` |
| `payslips` | `Payslips` | `Payslip` | - | Y | - | - | `(PayrollRunId, EmployeeId)` | - |
| `provision_lines` | `ProvisionLines` | `ProvisionLine` | - | Y | - | - | `(ProvisionRunId, EmployeeId)` | `trg_provision_lines_guard` |
| `provision_rule_component` | *(owned join)* | `ProvisionRuleComponent` | - | - | - | - | `(ProvisionRuleId, PayComponentId)` | - |
| `provision_rules` | `ProvisionRules` | `ProvisionRule` | Y | - | `xmin` | - | `(CompanyId, Kind)` | - |
| `provision_runs` | `ProvisionRuns` | `ProvisionRun` | Y | - | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)` `[NOT NULL]`; `(CompanyId, Kind)` `[status = 'Draft']` | - |
| `reimbursements` | `Reimbursements` | `Reimbursement` | Y | - | `xmin` | - | - | - |
| `salary_payments` | `SalaryPayments` | `SalaryPayment` | Y | - | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)` `[NOT NULL]` | - |
| `salary_revision_lines` | `SalaryRevisionLines` | `SalaryRevisionLine` | - | - | - | - | `(SalaryRevisionId, PayComponentId)` | - |
| `salary_revisions` | `SalaryRevisions` | `SalaryRevision` | Y | - | - | - | `(EmployeeId, EffectiveFrom)` | - |
| `shift_assignments` | `ShiftAssignments` | `ShiftAssignment` | Y | - | - | - | `(EmployeeId, FromDate)` | - |
| `shifts` | `Shifts` | `Shift` | Y | - | - | - | `(CompanyId, Code)` | - |
| `statutory_return_settings` | `StatutoryReturnSettings` | `StatutoryReturnSettings` | Y | - | `xmin` | - | `(CompanyId)` | - |
| `timesheet_entries` | `TimesheetEntries` | `TimesheetEntry` | - | - | - | - | - | `trg_timesheet_entries_guard` |
| `timesheets` | `Timesheets` | `Timesheet` | Y | Y | `xmin` | - | `(EmployeeId, WeekStart)` | `trg_timesheets_guard` |
| `training_courses` | `TrainingCourses` | `TrainingCourse` | Y | - | - | - | `(CompanyId, Code)` | - |
| `training_records` | `TrainingRecords` | `TrainingRecord` | Y | - | - | - | - | `trg_training_records_guard` |

### 3.12 PLM, PS, TM, CRM, Workflows, Notifications, Documents & Audit (`24` tables)

| PostgreSQL Table | EF Core `DbSet` | Domain Entity | `company_id` | `branch_id` | Concurrency | Idempotency | Unique Keys / Partial Indexes | Active Triggers |
| :--- | :--- | :--- | :---: | :---: | :---: | :--- | :--- | :--- |
| `approval_workflow_steps` | `ApprovalWorkflowSteps` | `ApprovalWorkflowStep` | - | - | - | - | `(WorkflowId, StepOrder)` | - |
| `approval_workflows` | `ApprovalWorkflows` | `ApprovalWorkflow` | Y | - | - | - | `(CompanyId, DocumentType, Name)` | - |
| `attachments` | `Attachments` | `Attachment` | Y | Y | - | - | `(StorageKey)` | `trg_attachments_guard`, `trg_attachments_no_truncate` |
| `audit_logs` | `AuditLogs` | `AuditLog` | Y | - | - | - | - | `trg_audit_logs_append_only`, `trg_audit_logs_no_truncate` |
| `bom_revision_lines` | `BomRevisionLines` | `BomRevisionLine` | - | - | - | - | - | `trg_bom_revision_lines_guard` |
| `bom_revisions` | `BomRevisions` | `BomRevision` | Y | - | - | - | `(BomId, Revision)` | `trg_bom_revisions_guard` |
| `carriers` | `Carriers` | `Carrier` | Y | - | - | - | `(CompanyId, Code)` | - |
| `document_approval_records` | `DocumentApprovalRecords` | `DocumentApprovalRecord` | Y | - | - | - | - | `trg_document_approval_records_immutable` |
| `email_messages` | `EmailMessages` | `EmailMessage` | Y | - | - | - | - | - |
| `engineering_change_lines` | `EngineeringChangeLines` | `EngineeringChangeLine` | - | - | - | - | - | `trg_engineering_change_lines_guard` |
| `engineering_changes` | `EngineeringChanges` | `EngineeringChange` | Y | Y | `xmin` | - | `(CompanyId, Number)` | `trg_engineering_changes_guard` |
| `lead_activities` | `LeadActivities` | `LeadActivity` | - | - | - | - | - | - |
| `leads` | `Leads` | `Lead` | Y | - | - | - | `(CompanyId, Code)` | - |
| `notification_sources` | `NotificationSources` | `NotificationSourceEntry` | - | - | - | - | - | - |
| `notifications` | `Notifications` | `Notification` | Y | - | - | - | `(UserId, DedupKey)` `[resolved_at IS NULL]` | - |
| `project_milestones` | `ProjectMilestones` | `ProjectMilestone` | - | - | - | - | - | - |
| `projects` | `Projects` | `Project` | Y | Y | - | - | `(CompanyId, Code)` | - |
| `service_contract_items` | `ServiceContractItems` | `ServiceContractItem` | - | - | - | - | - | `trg_service_contract_items_guard` |
| `service_contracts` | `ServiceContracts` | `ServiceContract` | Y | Y | `xmin` | - | `(CompanyId, Number)` | `trg_service_contracts_guard` |
| `service_tickets` | `ServiceTickets` | `ServiceTicket` | Y | - | - | - | `(CompanyId, Number)` | - |
| `shipment_deliveries` | `ShipmentDeliveries` | `ShipmentDelivery` | - | - | - | - | `(DeliveryId)` `[active]` | `trg_shipment_deliveries_guard` |
| `shipments` | `Shipments` | `Shipment` | Y | Y | `xmin` | `idempotency_key` | `(CompanyId, IdempotencyKey)`; `(CompanyId, Number)` | `trg_shipments_guard` |
| `user_notification_settings` | `UserNotificationSettings` | `UserNotificationSettings` | - | - | - | - | - (PK `UserId`) | - |
| `wbs_elements` | `WbsElements` | `WbsElement` | Y | - | - | - | `(ProjectId, Code)` | - |

*(Domain table count verification: `17 + 22 + 27 + 6 + 16 + 32 + 12 + 12 + 7 + 3 + 37 + 24 = 215` tables — 100% coverage.)*

---

## 4. PostgreSQL Trigger & Integrity Guard Architecture (`127` Triggers across `105` Tables)

| Guard Family | Trigger / Function Pattern | Protected Tables | Enforced Invariants |
| :--- | :--- | :--- | :--- |
| **GL Ledger & Accruals** | `rajex_journals_guard`, `rajex_journal_lines_guard`, `rajex_guard_journal_auto_reverse` | `journals`, `journal_lines` | Insert as `Draft` only; posting enforces `>= 2` lines, `Dr == Cr == Header`, `Open` period & FY; `Posted → Reversed` only; `journal_lines` immutable outside `Draft`; `auto_reverse_on` locked after `Draft`. |
| **Append-Only Audit & Subledgers** | `rajex_audit_logs_append_only`, `rajex_guard_append_only`, `rajex_guard_approval_records`, `rajex_guard_collection_append_only`, `rajex_attachments_guard` | `audit_logs` (+ `NO TRUNCATE`), `attachments` (+ `NO TRUNCATE`), `stock_movements`, `stock_layer_consumptions`, `stock_movement_serials`, `stock_transfer_receipts`, `stock_transfer_receipt_lines`, `landed_cost_allocations`, `employment_events`, `leave_ledger`, `asset_book_entries`, `document_approval_records`, `dunning_notice_lines`, `collection_notes` | Blocks `UPDATE`/`DELETE` permanently (attachments permit only one-time soft-removal stamping `removed_at`/`removed_by`/`removal_reason`). |
| **Bank Reconciliation Deferred Balance** | `rajex_guard_bank_immutable`, `rajex_check_bank_match` (`DEFERRABLE INITIALLY DEFERRED`) | `bank_statements`, `bank_statement_lines`, `bank_matches`, `bank_match_statement_lines`, `bank_match_journal_lines` | Prevents updates to statements/matches and verifies at commit time that every bank match's statement lines and journal lines belong to the same bank account and sum to the exact same net amount. |
| **PO Amendment `txid_current()` Gate** | `rajex_po_amending`, `rajex_guard_purchase_order`, `rajex_guard_purchase_order_line`, `rajex_guard_po_amendment`, `rajex_guard_po_amendment_line` | `purchase_orders`, `purchase_order_lines`, `purchase_order_amendments`, `purchase_order_amendment_lines` | Approved POs and lines are immutable **except** within the single DB transaction where an amendment records `status = 'Applied' AND applied_txid = txid_current()`. Decided amendments & amendment lines are immutable. |
| **GL Clearing Auto-Reopen** | `rajex_guard_gl_clearing`, `rajex_gl_clearing_reversed` (`AFTER UPDATE`), `rajex_guard_gl_clearing_line` | `gl_clearings`, `gl_clearing_lines` | Active clearing lines are unique per `journal_line_id` (`WHERE active`); setting `gl_clearings.status = 'Reversed'` atomically flips its `gl_clearing_lines.active = false` in PostgreSQL. |
| **Pick-Pack Delivery Freeze** | `rajex_guard_pick_list`, `rajex_guard_pick_list_line`, `rajex_guard_delivery_package` | `pick_lists`, `pick_list_lines`, `delivery_packages`, `delivery_package_lines` | Pick lists cannot be deleted; lines immutable once picked; packages mutate only while parent delivery is `Draft`. |
| **Stock Configuration Freeze** | `rajex_guard_valuation_method`, `rajex_guard_item_stock` | `companies`, `items` | Blocks changing `companies.inventory_valuation_method` or `items.type`/`track_batch`/`track_serial`/`inventory_account_id` once stock movements exist. |
| **Maintenance Cost Journal Allowance** | `rajex_guard_maintenance_work_order` (updated in `P2MaintenanceCostJournal`) | `maintenance_work_orders` | Completed/cancelled work orders are immutable **except** linking/updating `cost_journal_id` (plus `updated_at`/`updated_by`) on a `Completed` WO, verified via `to_jsonb(NEW) - ARRAY[...]` equality. |
| **Document Lifecycle & Child-Line Guards** | `rajex_guard_purchase_doc`, `rajex_guard_sales_doc`, `rajex_guard_stock_doc`, `rajex_guard_contra_voucher`, `rajex_guard_landed_cost`, `rajex_guard_payment_proposal`, `rajex_guard_dunning_notice`, `rajex_guard_rfq`, `rajex_guard_material_reservation`, `rajex_guard_standard_cost`, `rajex_guard_vendor_reconciliation`, `rajex_guard_asset_verification`, `rajex_guard_inspection_lot`, `rajex_guard_non_conformance`, `rajex_guard_bom_revision`, `rajex_guard_engineering_change`, `rajex_guard_shipment`, `rajex_guard_service_contract`, `rajex_guard_timesheet`, `rajex_guard_budgets`, `rajex_guard_payslip_lines`, `rajex_guard_depreciation_lines`, `rajex_guard_provision_lines`, `rajex_guard_final_settlement_lines`, `rajex_guard_supplier_bank_account`, `rajex_guard_supplier_advance_adjustment` | `78` operational header & child line tables | Prohibits deletion of non-draft documents, locks posted amounts/parties/dates, locks child lines once parent leaves `Draft`/`Open`, and prevents reversing terminal `Cancelled` states. |

---

## 5. Proposed Additive Schema Extensions (`PROPOSED — NOT YET IN SCHEMA`)

> [!IMPORTANT]
> **None of the tables or columns in Section 5 exist in the codebase at commit `bf2336f`.** They are additive, non-destructive backlog blueprints addressing the verified functional gaps identified in `docs/erp-business-workflows.md` and `docs/erp-integration-map.md`.

### 5.1 Service Entry Sheets (`PROPOSED — NOT YET IN SCHEMA`)
To separate milestone/measurement-sheet service acceptance from physical `goods_receipts`:
- **`service_entry_sheets`:** `id`, `company_id`, `branch_id`, `supplier_id`, `purchase_order_id`, `number` (`SES`), `service_date`, `period_from`, `period_to`, `status` (`Draft`, `PendingApproval`, `Accepted`, `Cancelled`), `total_amount`, `journal_id`, `idempotency_key`, `xmin`, audit columns.
- **`service_entry_sheet_lines`:** `id`, `service_entry_sheet_id`, `purchase_order_line_id`, `line_no`, `description`, `quantity`, `rate`, `amount`, `invoiced_quantity`, `invoiced_amount`.
- **Additive column on `supplier_invoice_lines`:** nullable `service_entry_sheet_line_id` FK (`CHECK` ensuring mutually exclusive with `goods_receipt_line_id`).
- **Trigger:** `trg_service_entry_sheets_guard` mirroring `rajex_guard_purchase_doc()`.

### 5.2 Bin-Level Stock Ledger (`PROPOSED — NOT YET IN SCHEMA`)
To upgrade `warehouse_bins` from default picking hints to full WM bin-level inventory tracking without breaking existing warehouse-level queries:
- **`stock_bin_balances`:** `id`, `company_id`, `item_id`, `warehouse_id`, `bin_id`, `batch_no` (nullable), `quantity` (`>= 0`), `quality_quantity`, `blocked_quantity`, `updated_at`; unique `(item_id, warehouse_id, bin_id, coalesce(batch_no, ''))`.
- **Additive column on `stock_movements`:** nullable `bin_id` FK → `warehouse_bins(id)` (append-only).
- **Invariant:** For bin-managed warehouses, `SUM(stock_bin_balances.quantity)` equals `stock_balances.quantity` within the same `StockEngine` transaction.

### 5.3 Finite Capacity Scheduling (`PROPOSED — NOT YET IN SCHEMA`)
To extend `work_centres` and `production_orders` from retrospective OEE to forward/backward capacity planning:
- **`work_centre_calendars`:** `id`, `company_id`, `work_centre_id`, `calendar_date`, `available_minutes` (`>= 0`), `shift_count`, `notes`; unique `(work_centre_id, calendar_date)`.
- **`production_schedule_slots`:** `id`, `company_id`, `production_order_id`, `routing_operation_id`, `work_centre_id`, `scheduled_start`, `scheduled_end`, `planned_minutes`, `status` (`Planned`, `Locked`, `Completed`, `Cancelled`).

### 5.4 Static Segregation-of-Duties Policy Rules (`PROPOSED — NOT YET IN SCHEMA`)
- **`sod_conflict_rules`:** `id`, `company_id`, `code`, `permission_a`, `permission_b`, `severity` (`Warn`, `Block`), `is_active`, audit columns — lightweight rule store complementing runtime `EnsureNotMaker` checks (see Security & Compliance Architect specification for full SoD matrix).
