using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Assets;
using Rajex.Domain.Audit;
using Rajex.Domain.Banking;
using Rajex.Domain.Common;
using Rajex.Domain.Hr;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Domain.Manufacturing;
using Rajex.Domain.Organization;
using Rajex.Domain.Planning;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;
using Rajex.Domain.Tax;

namespace Rajex.Infrastructure.Persistence;

/// <summary>Provides the acting user for audit columns. Implemented by the API layer.</summary>
public interface ICurrentUserAccessor
{
    Guid? UserId { get; }
    string? CorrelationId { get; }
    string? IpAddress { get; }
}

public partial class RajexDbContext(DbContextOptions<RajexDbContext> options, ICurrentUserAccessor? currentUser = null) : DbContext(options)
{
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<FinancialYear> FinancialYears => Set<FinancialYear>();
    public DbSet<AccountingPeriod> AccountingPeriods => Set<AccountingPeriod>();
    public DbSet<DocumentSequence> DocumentSequences => Set<DocumentSequence>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<UserCompanyRole> UserCompanyRoles => Set<UserCompanyRole>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<UserSession> UserSessions => Set<UserSession>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<UserTwoFactor> UserTwoFactors => Set<UserTwoFactor>();
    public DbSet<TwoFactorRecoveryCode> TwoFactorRecoveryCodes => Set<TwoFactorRecoveryCode>();
    public DbSet<TwoFactorChallenge> TwoFactorChallenges => Set<TwoFactorChallenge>();
    public DbSet<CompanySecurityPolicy> CompanySecurityPolicies => Set<CompanySecurityPolicy>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<CostCentre> CostCentres => Set<CostCentre>();
    public DbSet<Journal> Journals => Set<Journal>();
    public DbSet<JournalLine> JournalLines => Set<JournalLine>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<SupplierBankAccount> SupplierBankAccounts => Set<SupplierBankAccount>();
    public DbSet<PurchaseRequisition> PurchaseRequisitions => Set<PurchaseRequisition>();
    public DbSet<PurchaseRequisitionLine> PurchaseRequisitionLines => Set<PurchaseRequisitionLine>();
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<PurchaseOrderLine> PurchaseOrderLines => Set<PurchaseOrderLine>();
    public DbSet<PurchaseOrderAmendment> PurchaseOrderAmendments => Set<PurchaseOrderAmendment>();
    public DbSet<PurchaseOrderAmendmentLine> PurchaseOrderAmendmentLines => Set<PurchaseOrderAmendmentLine>();
    public DbSet<GoodsReceipt> GoodsReceipts => Set<GoodsReceipt>();
    public DbSet<GoodsReceiptLine> GoodsReceiptLines => Set<GoodsReceiptLine>();
    public DbSet<SupplierInvoice> SupplierInvoices => Set<SupplierInvoice>();
    public DbSet<VendorReconciliation> VendorReconciliations => Set<VendorReconciliation>();
    public DbSet<GlClearing> GlClearings => Set<GlClearing>();
    public DbSet<Rfq> Rfqs => Set<Rfq>();
    public DbSet<MaterialReservation> MaterialReservations => Set<MaterialReservation>();
    public DbSet<RfqSupplier> RfqSuppliers => Set<RfqSupplier>();
    public DbSet<GlClearingLine> GlClearingLines => Set<GlClearingLine>();
    public DbSet<StandardCost> StandardCosts => Set<StandardCost>();
    public DbSet<StandardCostLine> StandardCostLines => Set<StandardCostLine>();
    public DbSet<VendorStatementLine> VendorStatementLines => Set<VendorStatementLine>();
    public DbSet<SupplierInvoiceLine> SupplierInvoiceLines => Set<SupplierInvoiceLine>();
    public DbSet<SupplierPayment> SupplierPayments => Set<SupplierPayment>();
    public DbSet<PaymentAllocation> PaymentAllocations => Set<PaymentAllocation>();
    public DbSet<SupplierAdvanceAdjustment> SupplierAdvanceAdjustments => Set<SupplierAdvanceAdjustment>();
    public DbSet<PaymentProposal> PaymentProposals => Set<PaymentProposal>();
    public DbSet<PaymentProposalLine> PaymentProposalLines => Set<PaymentProposalLine>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Salesperson> Salespersons => Set<Salesperson>();
    public DbSet<SalesQuotation> SalesQuotations => Set<SalesQuotation>();
    public DbSet<SalesQuotationLine> SalesQuotationLines => Set<SalesQuotationLine>();
    public DbSet<SalesOrder> SalesOrders => Set<SalesOrder>();
    public DbSet<SalesOrderLine> SalesOrderLines => Set<SalesOrderLine>();
    public DbSet<Delivery> Deliveries => Set<Delivery>();
    public DbSet<DeliveryLine> DeliveryLines => Set<DeliveryLine>();
    public DbSet<SalesInvoice> SalesInvoices => Set<SalesInvoice>();
    public DbSet<SalesInvoiceLine> SalesInvoiceLines => Set<SalesInvoiceLine>();
    public DbSet<CustomerReceipt> CustomerReceipts => Set<CustomerReceipt>();
    public DbSet<ReceiptAllocation> ReceiptAllocations => Set<ReceiptAllocation>();
    public DbSet<CustomerNote> CustomerNotes => Set<CustomerNote>();
    public DbSet<CustomerNoteLine> CustomerNoteLines => Set<CustomerNoteLine>();
    public DbSet<DunningNotice> DunningNotices => Set<DunningNotice>();
    public DbSet<DunningNoticeLine> DunningNoticeLines => Set<DunningNoticeLine>();
    public DbSet<PickList> PickLists => Set<PickList>();
    public DbSet<PickListLine> PickListLines => Set<PickListLine>();
    public DbSet<DeliveryPackage> DeliveryPackages => Set<DeliveryPackage>();
    public DbSet<DeliveryPackageLine> DeliveryPackageLines => Set<DeliveryPackageLine>();
    public DbSet<CollectionNote> CollectionNotes => Set<CollectionNote>();
    public DbSet<Unit> Units => Set<Unit>();
    public DbSet<ItemCategory> ItemCategories => Set<ItemCategory>();
    public DbSet<Item> Items => Set<Item>();
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<StockBalance> StockBalances => Set<StockBalance>();
    public DbSet<StockBatch> StockBatches => Set<StockBatch>();
    public DbSet<StockLayer> StockLayers => Set<StockLayer>();
    public DbSet<StockLayerConsumption> StockLayerConsumptions => Set<StockLayerConsumption>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<StockAdjustment> StockAdjustments => Set<StockAdjustment>();
    public DbSet<StockAdjustmentLine> StockAdjustmentLines => Set<StockAdjustmentLine>();
    public DbSet<StockTransfer> StockTransfers => Set<StockTransfer>();
    public DbSet<StockTransferLine> StockTransferLines => Set<StockTransferLine>();
    public DbSet<GstRateSlab> GstRateSlabs => Set<GstRateSlab>();
    public DbSet<TdsSection> TdsSections => Set<TdsSection>();
    public DbSet<TdsSectionRate> TdsSectionRates => Set<TdsSectionRate>();
    public DbSet<TdsChallan> TdsChallans => Set<TdsChallan>();
    public DbSet<Budget> Budgets => Set<Budget>();
    public DbSet<BankStatement> BankStatements => Set<BankStatement>();
    public DbSet<BankStatementLine> BankStatementLines => Set<BankStatementLine>();
    public DbSet<BankMatch> BankMatches => Set<BankMatch>();
    public DbSet<BankMatchStatementLine> BankMatchStatementLines => Set<BankMatchStatementLine>();
    public DbSet<BankMatchJournalLine> BankMatchJournalLines => Set<BankMatchJournalLine>();
    public DbSet<Rajex.Domain.Notifications.Notification> Notifications => Set<Rajex.Domain.Notifications.Notification>();
    public DbSet<Rajex.Domain.Notifications.NotificationSourceEntry> NotificationSources => Set<Rajex.Domain.Notifications.NotificationSourceEntry>();
    public DbSet<Rajex.Domain.Notifications.UserNotificationSettings> UserNotificationSettings => Set<Rajex.Domain.Notifications.UserNotificationSettings>();
    public DbSet<Rajex.Domain.Notifications.EmailMessage> EmailMessages => Set<Rajex.Domain.Notifications.EmailMessage>();
    public DbSet<Rajex.Domain.Documents.Attachment> Attachments => Set<Rajex.Domain.Documents.Attachment>();
    public DbSet<YearEndClosing> YearEndClosings => Set<YearEndClosing>();
    public DbSet<BudgetLine> BudgetLines => Set<BudgetLine>();
    public DbSet<TdsChallanLine> TdsChallanLines => Set<TdsChallanLine>();
    public DbSet<GstPortalRequest> GstPortalRequests => Set<GstPortalRequest>();
    public DbSet<Designation> Designations => Set<Designation>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<EmploymentEvent> EmploymentEvents => Set<EmploymentEvent>();
    public DbSet<Holiday> Holidays => Set<Holiday>();
    public DbSet<LeaveType> LeaveTypes => Set<LeaveType>();
    public DbSet<LeaveLedgerEntry> LeaveLedger => Set<LeaveLedgerEntry>();
    public DbSet<LeaveApplication> LeaveApplications => Set<LeaveApplication>();
    public DbSet<AttendanceEntry> AttendanceEntries => Set<AttendanceEntry>();
    public DbSet<AttendanceMonth> AttendanceMonths => Set<AttendanceMonth>();
    public DbSet<AttendanceSummary> AttendanceSummaries => Set<AttendanceSummary>();
    public DbSet<PayComponent> PayComponents => Set<PayComponent>();
    public DbSet<PayComponentBase> PayComponentBases => Set<PayComponentBase>();
    public DbSet<PayComponentRate> PayComponentRates => Set<PayComponentRate>();
    public DbSet<PayComponentSlab> PayComponentSlabs => Set<PayComponentSlab>();
    public DbSet<SalaryRevision> SalaryRevisions => Set<SalaryRevision>();
    public DbSet<SalaryRevisionLine> SalaryRevisionLines => Set<SalaryRevisionLine>();
    public DbSet<EmployeeAdvance> EmployeeAdvances => Set<EmployeeAdvance>();
    public DbSet<Reimbursement> Reimbursements => Set<Reimbursement>();
    public DbSet<PayrollRun> PayrollRuns => Set<PayrollRun>();
    public DbSet<StatutoryReturnSettings> StatutoryReturnSettings => Set<StatutoryReturnSettings>();
    public DbSet<Payslip> Payslips => Set<Payslip>();
    public DbSet<PayslipLine> PayslipLines => Set<PayslipLine>();
    public DbSet<SalaryPayment> SalaryPayments => Set<SalaryPayment>();
    public DbSet<ProvisionRule> ProvisionRules => Set<ProvisionRule>();
    public DbSet<ProvisionRun> ProvisionRuns => Set<ProvisionRun>();
    public DbSet<ProvisionLine> ProvisionLines => Set<ProvisionLine>();
    public DbSet<FinalSettlement> FinalSettlements => Set<FinalSettlement>();
    public DbSet<FinalSettlementLine> FinalSettlementLines => Set<FinalSettlementLine>();
    public DbSet<PayslipEmail> PayslipEmails => Set<PayslipEmail>();
    public DbSet<AssetCategory> AssetCategories => Set<AssetCategory>();
    public DbSet<AssetCategoryTaxRate> AssetCategoryTaxRates => Set<AssetCategoryTaxRate>();
    public DbSet<FixedAsset> FixedAssets => Set<FixedAsset>();
    public DbSet<AssetTransaction> AssetTransactions => Set<AssetTransaction>();
    public DbSet<DepreciationRun> DepreciationRuns => Set<DepreciationRun>();
    public DbSet<AssetVerification> AssetVerifications => Set<AssetVerification>();
    public DbSet<AssetVerificationLine> AssetVerificationLines => Set<AssetVerificationLine>();
    public DbSet<DepreciationLine> DepreciationLines => Set<DepreciationLine>();
    public DbSet<AssetBookEntry> AssetBookEntries => Set<AssetBookEntry>();

    protected override void ConfigureConventions(ModelConfigurationBuilder b)
    {
        // Money is always exact decimal. Never floating point.
        b.Properties<decimal>().HavePrecision(18, 2);
        b.Properties<string>().HaveMaxLength(200);
    }

    protected override void OnModelCreating(ModelBuilder m)
    {
        SecurityModel.Configure(m);
        m.Entity<Company>(e =>
        {
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Gstin).HasMaxLength(15);
            e.Property(x => x.Pan).HasMaxLength(10);
            e.Property(x => x.StateCode).HasMaxLength(2);
            e.Property(x => x.BaseCurrency).HasMaxLength(3);
            e.Property(x => x.Address).HasMaxLength(1000);
            e.Property(x => x.PurchasePriceTolerancePercent).HasPrecision(5, 2);
            e.Property(x => x.InventoryValuationMethod).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.B2clThreshold).HasPrecision(18, 2);
            e.Property(x => x.LutNumber).HasMaxLength(50);
            e.Property(x => x.WeeklyOffDays).HasMaxLength(80);
            e.Property(x => x.DisabledModules).HasMaxLength(200).HasDefaultValue("");
            e.Property(x => x.UnmarkedAttendance).HasConversion<string>().HasMaxLength(20);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.SalaryPayableAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.EmployeeAdvanceAccountId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_companies_fy_month", "financial_year_start_month BETWEEN 1 AND 12");
                t.HasCheckConstraint("ck_companies_tolerance", "purchase_price_tolerance_percent BETWEEN 0 AND 100");
                t.HasCheckConstraint("ck_companies_hsn_digits", "min_hsn_digits IN (0, 4, 6, 8)");
                t.HasCheckConstraint("ck_companies_b2cl", "b2cl_threshold IS NULL OR b2cl_threshold > 0");
                t.HasCheckConstraint("ck_companies_lut", "lut_number IS NULL OR (lut_valid_from IS NOT NULL AND lut_valid_to IS NOT NULL AND lut_valid_to >= lut_valid_from)");
            });
        });

        m.Entity<Branch>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Gstin).HasMaxLength(15);
            e.Property(x => x.StateCode).HasMaxLength(2);
            e.Property(x => x.Address).HasMaxLength(1000);
        });

        m.Entity<Department>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        });

        m.Entity<FinancialYear>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Periods).WithOne().HasForeignKey(p => p.FinancialYearId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.ToTable(t => t.HasCheckConstraint("ck_financial_years_dates", "end_date >= start_date"));
        });

        m.Entity<AccountingPeriod>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.StartDate }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.ToTable(t => t.HasCheckConstraint("ck_accounting_periods_dates", "end_date >= start_date"));
        });

        m.Entity<DocumentSequence>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.BranchId, x.FinancialYearId, x.DocumentType }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FinancialYear>().WithMany().HasForeignKey(x => x.FinancialYearId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.DocumentType).HasMaxLength(40);
            e.Property(x => x.Prefix).HasMaxLength(20);
        });

        m.Entity<User>(e =>
        {
            e.HasIndex(x => x.NormalizedEmail).IsUnique();
            e.Property(x => x.Email).HasMaxLength(254);
            e.Property(x => x.NormalizedEmail).HasMaxLength(254);
            e.Property(x => x.PasswordHash).HasMaxLength(500);
        });

        m.Entity<Role>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Name }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Permissions).WithOne().HasForeignKey(p => p.RoleId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Description).HasMaxLength(500);
        });

        m.Entity<RolePermission>(e =>
        {
            e.HasKey(x => new { x.RoleId, x.Permission });
            e.Property(x => x.Permission).HasMaxLength(60);
        });

        m.Entity<UserCompanyRole>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.CompanyId, x.RoleId, x.BranchId }).IsUnique().AreNullsDistinct(false);
            e.HasIndex(x => new { x.CompanyId, x.UserId });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Role>().WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        });

        m.Entity<RefreshToken>(e =>
        {
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.FamilyId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.Property(x => x.CreatedByIp).HasMaxLength(64);
            e.HasOne<UserSession>().WithMany().HasForeignKey(x => x.FamilyId).OnDelete(DeleteBehavior.Cascade);
        });

        m.Entity<UserSession>(e =>
        {
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.UserId, x.RevokedAt });
            // One live session per app installation and user.
            e.HasIndex(x => new { x.UserId, x.InstallationId }).IsUnique().HasFilter("revoked_at IS NULL AND installation_id IS NOT NULL");
            e.Property(x => x.Client).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.InstallationId).HasMaxLength(64);
            e.Property(x => x.DeviceName).HasMaxLength(100);
            e.Property(x => x.Platform).HasMaxLength(20);
            e.Property(x => x.AppVersion).HasMaxLength(20);
            e.Property(x => x.LastIp).HasMaxLength(64);
            e.Property(x => x.RevokedReason).HasMaxLength(40);
        });

        m.Entity<Account>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Subtype).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.CashFlowCategory).HasConversion<string>().HasMaxLength(20);
            e.ToTable(t => t.HasCheckConstraint("ck_accounts_cash_flow", "cash_flow_category IS NULL OR type IN ('Asset', 'Liability', 'Equity')"));
        });

        m.Entity<YearEndClosing>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.FinancialYearId });
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            // One closing waiting for approval per year at a time.
            e.HasIndex(x => x.FinancialYearId).IsUnique().HasFilter("status = 'PendingApproval'").HasDatabaseName("ux_year_end_closings_pending");
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FinancialYear>().WithMany().HasForeignKey(x => x.FinancialYearId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.RetainedEarningsAccountId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.RejectionReason).HasMaxLength(500);
            e.Property(x => x.ReversalReason).HasMaxLength(500);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_year_end_closings", "(status IN ('Posted', 'Reversed')) = (posted_at IS NOT NULL)"));
        });

        m.Entity<CostCentre>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(20);
        });

        m.Entity<Journal>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.JournalDate });
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasIndex(x => new { x.CompanyId, x.SourceType, x.SourceId });
            e.HasIndex(x => new { x.CompanyId, x.AutoReverseOn }).HasDatabaseName("ix_journals_pending_auto_reversal")
                .HasFilter("auto_reverse_on IS NOT NULL AND status = 'Posted'");
            e.ToTable(t => t.HasCheckConstraint("ck_journals_auto_reverse_after_date", "auto_reverse_on IS NULL OR auto_reverse_on > journal_date"));
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FinancialYear>().WithMany().HasForeignKey(x => x.FinancialYearId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AccountingPeriod>().WithMany().HasForeignKey(x => x.PeriodId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Journal>().WithMany().HasForeignKey(x => x.ReversalOfId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Journal>().WithMany().HasForeignKey(x => x.ReversedById).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.JournalId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Narration).HasMaxLength(1000);
            e.Property(x => x.SourceType).HasMaxLength(40);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.RejectionReason).HasMaxLength(500);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_journals_totals_nonneg", "total_debit >= 0 AND total_credit >= 0");
                t.HasCheckConstraint("ck_journals_posted_balanced",
                    "status NOT IN ('Posted','Reversed') OR (total_debit = total_credit AND total_debit > 0 AND number IS NOT NULL AND period_id IS NOT NULL)");
            });
        });

        m.Entity<JournalLine>(e =>
        {
            e.HasIndex(x => new { x.JournalId, x.LineNo }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.AccountId });
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CostCentre>().WithMany().HasForeignKey(x => x.CostCentreId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.PartyType).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => new { x.CompanyId, x.PartyType, x.PartyId });
            e.ToTable(t => t.HasCheckConstraint("ck_journal_lines_one_side",
                "debit >= 0 AND credit >= 0 AND ((debit > 0 AND credit = 0) OR (credit > 0 AND debit = 0))"));
        });

        ConfigurePurchasing(m);
        ConfigureSales(m);
        ConfigureInventory(m);
        ConfigureInventoryPhase9(m);
        ConfigureTax(m);
        ConfigureP9Accounting(m);
        ConfigureEnterpriseP3(m);
        ConfigureEnterpriseP4(m);
        ConfigureEnterpriseP5(m);
        ConfigureM10To18(m);

        m.Entity<AuditLog>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Timestamp });
            e.HasIndex(x => new { x.EntityType, x.EntityId });
            e.HasIndex(x => x.Timestamp);
            e.Property(x => x.Action).HasMaxLength(80);
            e.Property(x => x.EntityType).HasMaxLength(60);
            e.Property(x => x.EntityId).HasMaxLength(60);
            e.Property(x => x.Data).HasColumnType("jsonb");
            e.Property(x => x.CorrelationId).HasMaxLength(100);
            e.Property(x => x.IpAddress).HasMaxLength(64);
        });
    }

    private static void ConfigurePurchasing(ModelBuilder m)
    {
        m.Entity<SupplierBankAccount>(e =>
        {
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.CompanyId, x.SupplierId, x.RequestedAt });
            // At most one pending request and one active account per supplier.
            e.HasIndex(x => new { x.SupplierId, x.Status }).IsUnique().HasFilter("status IN ('Pending', 'Active')");
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.AccountName).HasMaxLength(200);
            e.Property(x => x.AccountNumber).HasMaxLength(34);
            e.Property(x => x.Ifsc).HasMaxLength(11);
            e.Property(x => x.BankName).HasMaxLength(200);
            e.Property(x => x.BranchName).HasMaxLength(200);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.RejectionReason).HasMaxLength(500);
            e.ToTable(t => t.HasCheckConstraint("ck_supplier_bank_accounts",
                "ifsc ~ '^[A-Z]{4}0[A-Z0-9]{6}$' AND account_number ~ '^[0-9A-Z]{6,34}$' AND (status = 'Pending' OR (decided_by IS NOT NULL AND decided_at IS NOT NULL)) AND (decided_by IS NULL OR decided_by <> requested_by)"));
        });
        m.Entity<Supplier>(e =>
        {
            e.Property(x => x.GstTreatment).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.DeducteeType).HasConversion<string>().HasMaxLength(20);
            e.HasOne<TdsSection>().WithMany().HasForeignKey(x => x.TdsSectionId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Name });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.PayableAccountId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Gstin).HasMaxLength(15);
            e.Property(x => x.Pan).HasMaxLength(10);
            e.Property(x => x.StateCode).HasMaxLength(2);
            e.Property(x => x.Address).HasMaxLength(1000);
            e.Property(x => x.Email).HasMaxLength(254);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.ToTable(t => t.HasCheckConstraint("ck_suppliers_terms", "payment_terms_days BETWEEN 0 AND 365"));
        });

        void Doc<T>(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<T> e) where T : PurchaseDocument
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.RejectionReason).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Version).IsRowVersion();
        }

        m.Entity<PurchaseRequisition>(e =>
        {
            Doc(e);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.RequisitionId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<PurchaseRequisitionLine>(e =>
        {
            e.HasIndex(x => new { x.RequisitionId, x.LineNo }).IsUnique();
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.Uom).HasMaxLength(20);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.OrderedQuantity).HasPrecision(18, 3);
            e.Property(x => x.EstimatedRate).HasPrecision(18, 4);
            e.ToTable(t => t.HasCheckConstraint("ck_pr_lines_qty", "quantity > 0 AND ordered_quantity >= 0"));
        });

        m.Entity<PurchaseOrder>(e =>
        {
            Doc(e);
            e.HasIndex(x => new { x.CompanyId, x.SupplierId, x.Status });
            e.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Terms).HasMaxLength(2000);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.PurchaseOrderId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<PurchaseOrderAmendment>(e =>
        {
            e.HasIndex(x => new { x.PurchaseOrderId, x.AmendmentNo }).IsUnique().HasFilter("status = 'Applied'");
            // At most one amendment awaiting approval per order.
            e.HasIndex(x => x.PurchaseOrderId).IsUnique().HasFilter("status = 'PendingApproval'").HasDatabaseName("ux_po_amendments_one_pending");
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PurchaseOrder>().WithMany().HasForeignKey(x => x.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.RejectionReason).HasMaxLength(500);
            e.Property(x => x.OldTerms).HasMaxLength(2000);
            e.Property(x => x.NewTerms).HasMaxLength(2000);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.AmendmentId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_po_amendments",
                "amendment_no > 0 AND length(btrim(reason)) > 0 AND (status <> 'Applied' OR applied_txid IS NOT NULL) AND (status <> 'Rejected' OR length(btrim(coalesce(rejection_reason, ''))) > 0)"));
        });
        m.Entity<PurchaseOrderAmendmentLine>(e =>
        {
            e.HasOne<PurchaseOrderLine>().WithMany().HasForeignKey(x => x.PurchaseOrderLineId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.Uom).HasMaxLength(20);
            e.Property(x => x.OldQuantity).HasPrecision(18, 3);
            e.Property(x => x.NewQuantity).HasPrecision(18, 3);
            e.Property(x => x.UnitFactor).HasPrecision(18, 6);
            e.Property(x => x.OldRate).HasPrecision(18, 4);
            e.Property(x => x.NewRate).HasPrecision(18, 4);
            e.Property(x => x.GstRate).HasPrecision(5, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_po_amendment_lines", "new_quantity > 0 AND new_rate >= 0"));
        });
        m.Entity<PurchaseOrderLine>(e =>
        {
            e.HasIndex(x => new { x.PurchaseOrderId, x.LineNo }).IsUnique();
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PurchaseRequisitionLine>().WithMany().HasForeignKey(x => x.RequisitionLineId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.Uom).HasMaxLength(20);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.ReceivedQuantity).HasPrecision(18, 3);
            e.Property(x => x.InvoicedQuantity).HasPrecision(18, 3);
            e.Property(x => x.Rate).HasPrecision(18, 4);
            e.Property(x => x.GstRate).HasPrecision(5, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_po_lines_qty",
                "quantity > 0 AND received_quantity >= 0 AND received_quantity <= quantity AND invoiced_quantity >= 0 AND invoiced_quantity <= received_quantity AND rate >= 0 AND gst_rate BETWEEN 0 AND 100"));
        });

        m.Entity<GoodsReceipt>(e =>
        {
            Doc(e);
            e.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PurchaseOrder>().WithMany().HasForeignKey(x => x.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Journal>().WithMany().HasForeignKey(x => x.JournalId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.SupplierDeliveryNote).HasMaxLength(100);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.GoodsReceiptId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<GoodsReceiptLine>(e =>
        {
            e.HasIndex(x => new { x.GoodsReceiptId, x.LineNo }).IsUnique();
            e.HasIndex(x => x.PurchaseOrderLineId);
            e.HasOne<PurchaseOrderLine>().WithMany().HasForeignKey(x => x.PurchaseOrderLineId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.InvoicedQuantity).HasPrecision(18, 3);
            e.Property(x => x.Rate).HasPrecision(18, 4);
            e.Property(x => x.BatchNo).HasMaxLength(40);
            e.ToTable(t => t.HasCheckConstraint("ck_grn_lines_qty",
                "quantity > 0 AND invoiced_quantity >= 0 AND invoiced_quantity <= quantity AND invoiced_amount >= 0 AND invoiced_amount <= amount"));
        });

        m.Entity<SupplierInvoice>(e =>
        {
            Doc(e);
            e.HasIndex(x => new { x.CompanyId, x.SupplierId, x.NormalizedNumber }).IsUnique().HasFilter("status <> 'Cancelled'");
            e.HasIndex(x => new { x.CompanyId, x.SupplierId, x.Status });
            e.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Journal>().WithMany().HasForeignKey(x => x.JournalId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.MatchStatus).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.MatchNotes).HasMaxLength(2000);
            e.Property(x => x.SupplierInvoiceNumber).HasMaxLength(50);
            e.Property(x => x.NormalizedNumber).HasMaxLength(50);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.SupplierInvoiceId).OnDelete(DeleteBehavior.Cascade);
            e.Ignore(x => x.PayableAmount);
            e.HasOne<Rajex.Domain.Tax.TdsSection>().WithMany().HasForeignKey(x => x.TdsSectionId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.CompanyId, x.TdsSectionId, x.PostingDate });
            e.Property(x => x.TdsRate).HasPrecision(6, 3);
            e.Property(x => x.TdsWaiverReason).HasMaxLength(500);
            e.Property(x => x.SupplierGstin).HasMaxLength(15);
            e.Property(x => x.TdsNote).HasMaxLength(300);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_supplier_invoices_total", "total_amount = taxable_amount + cgst + sgst + igst AND total_amount >= 0");
                t.HasCheckConstraint("ck_supplier_invoices_tds", "tds_amount >= 0 AND tds_base >= 0 AND tds_amount <= total_amount AND (tds_amount = 0 OR tds_section_id IS NOT NULL)");
            });
        });
        m.Entity<SupplierInvoiceLine>(e =>
        {
            e.HasIndex(x => new { x.SupplierInvoiceId, x.LineNo }).IsUnique();
            e.HasIndex(x => x.GoodsReceiptLineId);
            e.HasOne<GoodsReceiptLine>().WithMany().HasForeignKey(x => x.GoodsReceiptLineId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PurchaseOrderLine>().WithMany().HasForeignKey(x => x.PurchaseOrderLineId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.Rate).HasPrecision(18, 4);
            e.Property(x => x.PoRate).HasPrecision(18, 4);
            e.Property(x => x.GstRate).HasPrecision(5, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_si_lines", "quantity > 0 AND rate >= 0 AND gst_rate BETWEEN 0 AND 100"));
        });

        m.Entity<SupplierPayment>(e =>
        {
            Doc(e);
            e.HasIndex(x => new { x.CompanyId, x.SupplierId, x.Status });
            e.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.PaidFromAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Journal>().WithMany().HasForeignKey(x => x.JournalId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Mode).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Reference).HasMaxLength(100);
            e.HasMany(x => x.Allocations).WithOne().HasForeignKey(a => a.PaymentId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_supplier_payments_amount", "amount > 0"));
        });
        m.Entity<PaymentAllocation>(e =>
        {
            e.HasIndex(x => new { x.PaymentId, x.SupplierInvoiceId }).IsUnique();
            e.HasIndex(x => x.SupplierInvoiceId);
            e.HasOne<SupplierInvoice>().WithMany().HasForeignKey(x => x.SupplierInvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_payment_allocations_amount", "amount > 0"));
        });
        m.Entity<PaymentProposal>(e =>
        {
            Doc(e);
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.PaidFromAccountId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Mode).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.ProposalId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_payment_proposals_state",
                "(status <> 'Executed' OR (executed_at IS NOT NULL AND approved_by IS NOT NULL)) AND (status <> 'Cancelled' OR cancelled_at IS NOT NULL)"));
        });
        m.Entity<PaymentProposalLine>(e =>
        {
            e.HasIndex(x => new { x.ProposalId, x.SupplierInvoiceId }).IsUnique();
            e.HasIndex(x => x.SupplierInvoiceId);
            e.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SupplierInvoice>().WithMany().HasForeignKey(x => x.SupplierInvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SupplierPayment>().WithMany().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_payment_proposal_lines_amount", "amount > 0"));
        });
        m.Entity<SupplierAdvanceAdjustment>(e =>
        {
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SupplierPayment>().WithMany().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SupplierInvoice>().WithMany().HasForeignKey(x => x.SupplierInvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.PaymentId);
            e.HasIndex(x => x.SupplierInvoiceId);
            e.HasIndex(x => new { x.CompanyId, x.SupplierId, x.AdjustmentDate });
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.ReversalReason).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.ToTable(t => t.HasCheckConstraint("ck_supplier_advance_adjustments",
                "amount > 0 AND (status = 'Active' OR (reversed_at IS NOT NULL AND length(btrim(coalesce(reversal_reason, ''))) > 0))"));
        });
    }

    private static void ConfigureSales(ModelBuilder m)
    {
        m.Entity<PickList>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            // At most one live (open or picked) pick list per delivery.
            e.HasIndex(x => x.DeliveryId).IsUnique().HasFilter("status <> 'Cancelled'").HasDatabaseName("ux_pick_lists_live");
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Delivery>().WithMany().HasForeignKey(x => x.DeliveryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.PickListId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_pick_lists",
                "(status <> 'Picked' OR (picked_at IS NOT NULL AND picked_by IS NOT NULL)) AND (status <> 'Cancelled' OR cancelled_at IS NOT NULL)"));
        });
        m.Entity<PickListLine>(e =>
        {
            e.HasIndex(x => new { x.PickListId, x.LineNo }).IsUnique();
            // No foreign key to the challan line: a cancelled pick list keeps its snapshot after the draft challan is edited.
            e.HasIndex(x => x.DeliveryLineId);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<WarehouseBin>().WithMany().HasForeignKey(x => x.BinId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.BatchNo).HasMaxLength(40);
            e.Property(x => x.RequiredQuantity).HasPrecision(18, 3);
            e.Property(x => x.PickedQuantity).HasPrecision(18, 3);
            e.ToTable(t => t.HasCheckConstraint("ck_pick_list_lines", "required_quantity > 0 AND picked_quantity >= 0 AND picked_quantity <= required_quantity"));
        });
        m.Entity<DeliveryPackage>(e =>
        {
            e.HasIndex(x => new { x.DeliveryId, x.PackageNo }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Delivery>().WithMany().HasForeignKey(x => x.DeliveryId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.PackageType).HasMaxLength(40);
            e.Property(x => x.GrossWeightKg).HasPrecision(18, 3);
            e.Property(x => x.NetWeightKg).HasPrecision(18, 3);
            e.Property(x => x.Dimensions).HasMaxLength(60);
            e.Property(x => x.Marks).HasMaxLength(200);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.PackageId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_delivery_packages",
                "package_no > 0 AND length(btrim(package_type)) > 0 AND gross_weight_kg > 0 AND (net_weight_kg IS NULL OR (net_weight_kg > 0 AND net_weight_kg <= gross_weight_kg))"));
        });
        m.Entity<DeliveryPackageLine>(e =>
        {
            e.HasIndex(x => new { x.PackageId, x.DeliveryLineId }).IsUnique();
            e.HasIndex(x => x.DeliveryLineId);
            e.HasOne<DeliveryLine>().WithMany().HasForeignKey(x => x.DeliveryLineId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.ToTable(t => t.HasCheckConstraint("ck_delivery_package_lines", "quantity > 0"));
        });
        m.Entity<DunningNotice>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            // One issued notice per customer per day: a double click or retry cannot send two.
            e.HasIndex(x => new { x.CustomerId, x.NoticeDate }).IsUnique().HasFilter("status = 'Issued'");
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(140);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.NoticeId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_dunning_notices",
                "level BETWEEN 1 AND 3 AND total_overdue > 0 AND (status = 'Issued' OR (cancelled_at IS NOT NULL AND length(btrim(coalesce(cancel_reason, ''))) > 0))"));
        });
        m.Entity<DunningNoticeLine>(e =>
        {
            e.HasIndex(x => x.SalesInvoiceId);
            e.HasOne<SalesInvoice>().WithMany().HasForeignKey(x => x.SalesInvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.InvoiceNumber).HasMaxLength(60);
            e.ToTable(t => t.HasCheckConstraint("ck_dunning_notice_lines", "outstanding > 0 AND days_overdue > 0"));
        });
        m.Entity<CollectionNote>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.CustomerId, x.NoteDate });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SalesInvoice>().WithMany().HasForeignKey(x => x.SalesInvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Note).HasMaxLength(1000);
            e.ToTable(t => t.HasCheckConstraint("ck_collection_notes",
                "length(btrim(note)) > 0 AND (kind <> 'Promise' OR (promise_date IS NOT NULL AND promise_amount > 0)) AND (promise_amount IS NULL OR promise_amount > 0)"));
        });
        m.Entity<Salesperson>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Email).HasMaxLength(254);
            e.Property(x => x.Phone).HasMaxLength(30);
        });

        m.Entity<Customer>(e =>
        {
            e.Property(x => x.GstTreatment).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Name });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ReceivableAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Salesperson>().WithMany().HasForeignKey(x => x.SalespersonId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Gstin).HasMaxLength(15);
            e.Property(x => x.Pan).HasMaxLength(10);
            e.Property(x => x.StateCode).HasMaxLength(2);
            e.Property(x => x.BillingAddress).HasMaxLength(1000);
            e.Property(x => x.ShippingAddress).HasMaxLength(1000);
            e.Property(x => x.Email).HasMaxLength(254);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.ToTable(t => t.HasCheckConstraint("ck_customers", "payment_terms_days BETWEEN 0 AND 365 AND (credit_limit IS NULL OR credit_limit >= 0)"));
        });

        void Doc<T>(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<T> e) where T : SalesDocument
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.RejectionReason).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Version).IsRowVersion();
        }
        void Priced<T>(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<T> e) where T : PricedDocument
        {
            Doc(e);
            e.HasIndex(x => new { x.CompanyId, x.CustomerId });
            e.HasOne<Salesperson>().WithMany().HasForeignKey(x => x.SalespersonId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.PlaceOfSupply).HasMaxLength(2);
        }
        void Line<T>(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<T> e, string table) where T : PricedLine
        {
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.HsnCode).HasMaxLength(10);
            e.Property(x => x.Uom).HasMaxLength(20);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.Rate).HasPrecision(18, 4);
            e.Property(x => x.DiscountPercent).HasPrecision(5, 2);
            e.Property(x => x.GstRate).HasPrecision(5, 2);
            e.ToTable(t => t.HasCheckConstraint($"ck_{table}_amounts",
                "quantity > 0 AND rate >= 0 AND discount_percent BETWEEN 0 AND 100 AND gst_rate BETWEEN 0 AND 100 AND taxable_amount >= 0 AND discount_amount >= 0"));
        }

        m.Entity<SalesQuotation>(e =>
        {
            Priced(e);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Terms).HasMaxLength(2000);
            e.Property(x => x.LostReason).HasMaxLength(500);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.QuotationId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<SalesQuotationLine>(e =>
        {
            Line(e, "sales_quotation_lines");
            e.HasIndex(x => new { x.QuotationId, x.LineNo }).IsUnique();
        });

        m.Entity<SalesOrder>(e =>
        {
            Priced(e);
            e.HasIndex(x => new { x.CompanyId, x.CustomerId, x.Status });
            e.HasOne<SalesQuotation>().WithMany().HasForeignKey(x => x.QuotationId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Terms).HasMaxLength(2000);
            e.Property(x => x.CustomerPoNumber).HasMaxLength(50);
            e.Property(x => x.CreditHoldNote).HasMaxLength(500);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.SalesOrderId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<SalesOrderLine>(e =>
        {
            Line(e, "sales_order_lines");
            e.HasIndex(x => new { x.SalesOrderId, x.LineNo }).IsUnique();
            e.HasOne<SalesQuotationLine>().WithMany().HasForeignKey(x => x.QuotationLineId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.DeliveredQuantity).HasPrecision(18, 3);
            e.Property(x => x.InvoicedQuantity).HasPrecision(18, 3);
            e.ToTable(t => t.HasCheckConstraint("ck_so_lines_progress",
                "delivered_quantity >= 0 AND delivered_quantity <= quantity AND invoiced_quantity >= 0 AND invoiced_quantity <= quantity"));
        });

        m.Entity<Delivery>(e =>
        {
            Doc(e);
            e.HasIndex(x => new { x.CompanyId, x.SalesOrderId });
            e.HasOne<SalesOrder>().WithMany().HasForeignKey(x => x.SalesOrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Journal>().WithMany().HasForeignKey(x => x.JournalId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ShippingAddress).HasMaxLength(1000);
            e.Property(x => x.Transporter).HasMaxLength(100);
            e.Property(x => x.VehicleNumber).HasMaxLength(20);
            e.Property(x => x.TrackingNumber).HasMaxLength(50);
            e.Property(x => x.ReceivedBy).HasMaxLength(100);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.DeliveryId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<DeliveryLine>(e =>
        {
            e.HasIndex(x => new { x.DeliveryId, x.LineNo }).IsUnique();
            e.HasIndex(x => x.SalesOrderLineId);
            e.HasOne<SalesOrderLine>().WithMany().HasForeignKey(x => x.SalesOrderLineId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.InvoicedQuantity).HasPrecision(18, 3);
            e.Property(x => x.BatchNo).HasMaxLength(40);
            e.ToTable(t => t.HasCheckConstraint("ck_delivery_lines_qty", "quantity > 0 AND invoiced_quantity >= 0 AND invoiced_quantity <= quantity AND cost_value >= 0"));
        });

        m.Entity<SalesInvoice>(e =>
        {
            e.Property(x => x.BuyerGstin).HasMaxLength(15);
            e.Property(x => x.BuyerGstTreatment).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.EInvoiceStatus).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.EwayBillStatus).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Irn).HasMaxLength(64);
            e.Property(x => x.IrnAckNumber).HasMaxLength(30);
            e.Property(x => x.SignedQrCode).HasMaxLength(8000);
            e.Property(x => x.EwayBillNumber).HasMaxLength(20);
            e.HasIndex(x => new { x.CompanyId, x.Irn }).IsUnique().HasFilter("irn IS NOT NULL");
            Priced(e);
            e.HasIndex(x => new { x.CompanyId, x.CustomerId, x.Status });
            e.HasOne<Journal>().WithMany().HasForeignKey(x => x.JournalId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.CustomerPoNumber).HasMaxLength(50);
            e.Property(x => x.BillingAddress).HasMaxLength(1000);
            e.Property(x => x.ShippingAddress).HasMaxLength(1000);
            e.Property(x => x.CreditHoldNote).HasMaxLength(500);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.SalesInvoiceId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_sales_invoices_total", "total_amount = taxable_amount + cgst + sgst + igst + tcs_amount AND total_amount >= 0 AND tcs_amount >= 0 AND tcs_rate >= 0"));
        });
        m.Entity<SalesInvoiceLine>(e =>
        {
            Line(e, "sales_invoice_lines");
            e.HasIndex(x => new { x.SalesInvoiceId, x.LineNo }).IsUnique();
            e.HasIndex(x => x.SalesOrderLineId);
            e.HasIndex(x => x.DeliveryLineId);
            e.HasOne<SalesOrderLine>().WithMany().HasForeignKey(x => x.SalesOrderLineId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<DeliveryLine>().WithMany().HasForeignKey(x => x.DeliveryLineId).OnDelete(DeleteBehavior.Restrict);
        });

        m.Entity<CustomerReceipt>(e =>
        {
            Doc(e);
            e.HasIndex(x => new { x.CompanyId, x.CustomerId, x.Status });
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.DepositAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Journal>().WithMany().HasForeignKey(x => x.JournalId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Mode).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Reference).HasMaxLength(100);
            e.HasMany(x => x.Allocations).WithOne().HasForeignKey(a => a.ReceiptId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.TdsSection).HasMaxLength(20);
            e.ToTable(t => t.HasCheckConstraint("ck_customer_receipts_amount", "amount > 0 AND tds_amount >= 0"));
        });
        m.Entity<ReceiptAllocation>(e =>
        {
            e.HasIndex(x => new { x.ReceiptId, x.SalesInvoiceId }).IsUnique();
            e.HasIndex(x => x.SalesInvoiceId);
            e.HasOne<SalesInvoice>().WithMany().HasForeignKey(x => x.SalesInvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_receipt_allocations_amount", "amount > 0"));
        });

        m.Entity<CustomerNote>(e =>
        {
            Doc(e);
            e.HasIndex(x => new { x.CompanyId, x.SalesInvoiceId });
            e.HasOne<SalesInvoice>().WithMany().HasForeignKey(x => x.SalesInvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Journal>().WithMany().HasForeignKey(x => x.JournalId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Reason).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ReasonText).HasMaxLength(500);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.NoteId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_customer_notes_total", "total_amount = taxable_amount + cgst + sgst + igst AND total_amount >= 0"));
        });
        m.Entity<CustomerNoteLine>(e =>
        {
            e.HasIndex(x => new { x.NoteId, x.LineNo }).IsUnique();
            e.HasIndex(x => x.SalesInvoiceLineId);
            e.HasOne<SalesInvoiceLine>().WithMany().HasForeignKey(x => x.SalesInvoiceLineId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.Rate).HasPrecision(18, 4);
            e.Property(x => x.GstRate).HasPrecision(5, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_customer_note_lines", "quantity > 0 AND rate >= 0 AND gst_rate BETWEEN 0 AND 100"));
        });
    }

    private static void ConfigureTax(ModelBuilder m)
    {
        m.Entity<GstRateSlab>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Rate, x.EffectiveFrom }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Rate).HasPrecision(5, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_gst_rate_slabs", "rate BETWEEN 0 AND 100 AND (effective_to IS NULL OR effective_to >= effective_from)"));
        });
        m.Entity<TdsSection>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.PayableAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Rates).WithOne().HasForeignKey(x => x.TdsSectionId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.ThresholdMode).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Version).IsRowVersion();
        });
        m.Entity<TdsSectionRate>(e =>
        {
            e.HasIndex(x => new { x.TdsSectionId, x.EffectiveFrom }).IsUnique();
            e.Property(x => x.RateIndividual).HasPrecision(6, 3);
            e.Property(x => x.RateOther).HasPrecision(6, 3);
            e.Property(x => x.RateNoPan).HasPrecision(6, 3);
            e.ToTable(t => t.HasCheckConstraint("ck_tds_section_rates",
                "rate_individual BETWEEN 0 AND 100 AND rate_other BETWEEN 0 AND 100 AND rate_no_pan BETWEEN 0 AND 100 " +
                "AND (single_threshold IS NULL OR single_threshold >= 0) AND (aggregate_threshold IS NULL OR aggregate_threshold >= 0) " +
                "AND (effective_to IS NULL OR effective_to >= effective_from)"));
        });
        m.Entity<TdsChallan>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique().HasFilter("number IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.PaidFromAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Journal>().WithMany().HasForeignKey(x => x.JournalId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.ChallanId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Number).HasMaxLength(40);
            e.Property(x => x.BsrCode).HasMaxLength(7);
            e.Property(x => x.ChallanSerial).HasMaxLength(5);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.RejectionReason).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_tds_challans", "amount > 0 AND extract(day from period_month) = 1"));
        });
        m.Entity<Designation>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
        });
        m.Entity<Employee>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Pan }).IsUnique().HasFilter("pan IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.BranchId, x.Status });
            e.HasIndex(x => new { x.CompanyId, x.Name });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Designation>().WithMany().HasForeignKey(x => x.DesignationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.ManagerId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.EmploymentType).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ExitReason).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Gender).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.WorkEmail).HasMaxLength(254);
            e.Property(x => x.WorkPhone).HasMaxLength(30);
            e.Property(x => x.PersonalEmail).HasMaxLength(254);
            e.Property(x => x.PersonalPhone).HasMaxLength(30);
            e.Property(x => x.Address).HasMaxLength(1000);
            e.Property(x => x.EmergencyContact).HasMaxLength(300);
            e.Property(x => x.Pan).HasMaxLength(10);
            e.Property(x => x.Uan).HasMaxLength(12);
            e.Property(x => x.EsiNumber).HasMaxLength(17);
            e.Property(x => x.BankName).HasMaxLength(100);
            e.Property(x => x.BankAccountNumber).HasMaxLength(20);
            e.Property(x => x.BankIfsc).HasMaxLength(11);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_employees_exit",
                "(status = 'Active' AND exit_date IS NULL AND exit_reason IS NULL) OR (status = 'Exited' AND exit_date IS NOT NULL AND exit_reason IS NOT NULL AND exit_date >= date_of_joining)"));
        });
        m.Entity<EmploymentEvent>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.EmployeeId, x.EffectiveDate });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Details).HasMaxLength(1000);
            e.Property(x => x.Notes).HasMaxLength(500);
        });
        m.Entity<Holiday>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Date, x.BranchId });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Name).HasMaxLength(200);
        });
        m.Entity<LeaveType>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Version).IsRowVersion();
        });
        m.Entity<LeaveLedgerEntry>(e =>
        {
            e.ToTable("leave_ledger", t => t.HasCheckConstraint("ck_leave_ledger_days", "days <> 0 AND (days * 2) = trunc(days * 2)"));
            e.HasIndex(x => new { x.EmployeeId, x.LeaveTypeId, x.Date });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<LeaveType>().WithMany().HasForeignKey(x => x.LeaveTypeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<LeaveApplication>().WithMany().HasForeignKey(x => x.LeaveApplicationId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Days).HasPrecision(7, 1);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Notes).HasMaxLength(500);
        });
        m.Entity<LeaveApplication>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Status, x.FromDate });
            e.HasIndex(x => new { x.EmployeeId, x.FromDate });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<LeaveType>().WithMany().HasForeignKey(x => x.LeaveTypeId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Days).HasPrecision(7, 1);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.DecisionNote).HasMaxLength(500);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_leave_applications", "to_date >= from_date AND days > 0"));
        });
        m.Entity<AttendanceEntry>(e =>
        {
            e.HasIndex(x => new { x.EmployeeId, x.Date }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Date });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Notes).HasMaxLength(200);
        });
        m.Entity<AttendanceMonth>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Month }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Summaries).WithOne().HasForeignKey(x => x.AttendanceMonthId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_attendance_months", "extract(day from month) = 1 AND (is_locked = (locked_at IS NOT NULL))"));
        });
        m.Entity<AttendanceSummary>(e =>
        {
            e.HasIndex(x => new { x.AttendanceMonthId, x.EmployeeId }).IsUnique();
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            foreach (var p in new[] { "WorkingDays", "NonWorkingDays", "PresentDays", "PaidLeaveDays", "UnpaidLeaveDays", "AbsentDays", "UnmarkedDays", "LopDays", "PayableDays" })
                e.Property(p).HasPrecision(5, 1);
        });
        m.Entity<PayComponent>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ExpenseAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.PayableAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Bases).WithOne().HasForeignKey(x => x.PayComponentId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Rates).WithOne().HasForeignKey(x => x.PayComponentId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Slabs).WithOne().HasForeignKey(x => x.PayComponentId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Calculation).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_pay_components_accounts",
                "(kind = 'Earning' AND expense_account_id IS NOT NULL AND payable_account_id IS NULL) OR "
                + "(kind = 'Deduction' AND payable_account_id IS NOT NULL AND expense_account_id IS NULL) OR "
                + "(kind = 'EmployerContribution' AND expense_account_id IS NOT NULL AND payable_account_id IS NOT NULL)"));
        });
        m.Entity<PayComponentBase>(e =>
        {
            e.HasIndex(x => new { x.PayComponentId, x.BaseComponentId }).IsUnique();
            e.HasOne<PayComponent>().WithMany().HasForeignKey(x => x.BaseComponentId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<PayComponentRate>(e =>
        {
            e.HasIndex(x => new { x.PayComponentId, x.EffectiveFrom }).IsUnique();
            e.Property(x => x.Rate).HasPrecision(6, 3);
            e.ToTable(t => t.HasCheckConstraint("ck_pay_component_rates", "rate > 0 AND rate <= 100"));
        });
        m.Entity<PayComponentSlab>(e =>
        {
            e.HasIndex(x => new { x.PayComponentId, x.EffectiveFrom, x.StateCode });
            e.Property(x => x.StateCode).HasMaxLength(2);
            e.ToTable(t => t.HasCheckConstraint("ck_pay_component_slabs", "min_gross >= 0 AND amount >= 0 AND (max_gross IS NULL OR max_gross >= min_gross)"));
        });
        m.Entity<SalaryRevision>(e =>
        {
            e.HasIndex(x => new { x.EmployeeId, x.EffectiveFrom }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.SalaryRevisionId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Notes).HasMaxLength(500);
            e.ToTable(t => t.HasCheckConstraint("ck_salary_revisions_month", "extract(day from effective_from) = 1"));
        });
        m.Entity<SalaryRevisionLine>(e =>
        {
            e.HasIndex(x => new { x.SalaryRevisionId, x.PayComponentId }).IsUnique();
            e.HasOne<PayComponent>().WithMany().HasForeignKey(x => x.PayComponentId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_salary_revision_lines", "amount IS NULL OR amount >= 0"));
        });
        m.Entity<EmployeeAdvance>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            e.HasIndex(x => new { x.EmployeeId, x.Status });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.PaidFromAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Journal>().WithMany().HasForeignKey(x => x.JournalId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Notes).HasMaxLength(500);
            e.Property(x => x.DecisionNote).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_employee_advances",
                "amount > 0 AND monthly_recovery > 0 AND monthly_recovery <= amount AND extract(day from recover_from) = 1 AND ((status = 'Approved') = (journal_id IS NOT NULL) OR status = 'Cancelled')"));
        });
        m.Entity<Reimbursement>(e =>
        {
            e.HasIndex(x => new { x.EmployeeId, x.Status });
            e.HasIndex(x => x.PayrollRunId);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ExpenseAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PayrollRun>().WithMany().HasForeignKey(x => x.PayrollRunId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Description).HasMaxLength(300);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.DecisionNote).HasMaxLength(500);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_reimbursements", "amount > 0 AND (payroll_run_id IS NULL OR status = 'Approved')"));
        });
        m.Entity<StatutoryReturnSettings>(e =>
        {
            e.HasIndex(x => x.CompanyId).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            foreach (var fk in new[] { nameof(Rajex.Domain.Hr.StatutoryReturnSettings.EpfEmployeeComponentId), nameof(Rajex.Domain.Hr.StatutoryReturnSettings.EpsComponentId),
                         nameof(Rajex.Domain.Hr.StatutoryReturnSettings.EpfEmployerComponentId), nameof(Rajex.Domain.Hr.StatutoryReturnSettings.EsiEmployeeComponentId),
                         nameof(Rajex.Domain.Hr.StatutoryReturnSettings.EsiEmployerComponentId) })
                e.HasOne<PayComponent>().WithMany().HasForeignKey(fk).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_statutory_return_settings", "pension_wage_ceiling IS NULL OR pension_wage_ceiling > 0"));
        });
        m.Entity<PayrollRun>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Month }).IsUnique().HasFilter("status <> 'Cancelled'");
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Payslips).WithOne().HasForeignKey(x => x.PayrollRunId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.RejectionReason).HasMaxLength(500);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_payroll_runs",
                "extract(day from month) = 1 AND net = gross - deductions - advance_recovery + reimbursements AND ((status = 'Approved') = (approved_at IS NOT NULL) OR status = 'Cancelled')"));
        });
        m.Entity<Payslip>(e =>
        {
            e.HasIndex(x => new { x.PayrollRunId, x.EmployeeId }).IsUnique();
            e.HasIndex(x => x.EmployeeId);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SalaryRevision>().WithMany().HasForeignKey(x => x.SalaryRevisionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SalaryPayment>().WithMany().HasForeignKey(x => x.SalaryPaymentId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.PayslipId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.PayableDays).HasPrecision(5, 1);
            e.Property(x => x.LopDays).HasPrecision(5, 1);
            e.ToTable(t => t.HasCheckConstraint("ck_payslips", "net >= 0 AND net = gross - deductions - advance_recovery + reimbursements"));
        });
        m.Entity<PayslipLine>(e =>
        {
            e.HasIndex(x => new { x.PayslipId, x.LineNo }).IsUnique();
            e.HasIndex(x => x.EmployeeAdvanceId);
            e.HasOne<PayComponent>().WithMany().HasForeignKey(x => x.PayComponentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<EmployeeAdvance>().WithMany().HasForeignKey(x => x.EmployeeAdvanceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Reimbursement>().WithMany().HasForeignKey(x => x.ReimbursementId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ContraAccountId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Basis).HasMaxLength(200);
            e.ToTable(t => t.HasCheckConstraint("ck_payslip_lines", "amount >= 0 AND full_amount >= 0"));
        });
        m.Entity<SalaryPayment>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            e.HasIndex(x => x.PayrollRunId);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PayrollRun>().WithMany().HasForeignKey(x => x.PayrollRunId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.PaidFromAccountId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Reference).HasMaxLength(100);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_salary_payments", "amount > 0 AND employees > 0"));
        });

        m.Entity<AssetCategory>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AssetAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccumulatedDepreciationAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.DepreciationExpenseAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.DisposalGainAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.DisposalLossAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.TaxRates).WithOne().HasForeignKey(x => x.AssetCategoryId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.DefaultMethod).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.DefaultWdvRate).HasPrecision(7, 4);
            e.Property(x => x.DefaultResidualPercent).HasPrecision(7, 4);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_asset_categories",
                "accumulated_depreciation_account_id <> asset_account_id AND default_residual_percent >= 0 AND default_residual_percent < 100 AND tax_opening_wdv >= 0"
                + " AND (default_useful_life_months IS NULL OR default_useful_life_months > 0) AND (default_wdv_rate IS NULL OR (default_wdv_rate > 0 AND default_wdv_rate <= 100))"
                + " AND (tax_half_rate_days_threshold IS NULL OR tax_half_rate_days_threshold > 0)"));
        });
        m.Entity<AssetCategoryTaxRate>(e =>
        {
            e.HasIndex(x => new { x.AssetCategoryId, x.EffectiveFrom }).IsUnique();
            e.Property(x => x.Rate).HasPrecision(7, 4);
            e.ToTable(t => t.HasCheckConstraint("ck_asset_category_tax_rates", "rate >= 0 AND rate <= 100"));
        });
        m.Entity<FixedAsset>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasIndex(x => x.CategoryId);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AssetCategory>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.CustodianId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(30);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.SerialNumber).HasMaxLength(100);
            e.Property(x => x.Location).HasMaxLength(200);
            e.Property(x => x.Method).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.WdvRate).HasPrecision(7, 4);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_fixed_assets",
                "cost >= 0 AND residual_value >= 0 AND accumulated_depreciation >= 0 AND accumulated_depreciation <= cost AND months_depreciated >= 0"
                + " AND (useful_life_months IS NULL OR useful_life_months > 0) AND (wdv_rate IS NULL OR (wdv_rate > 0 AND wdv_rate <= 100))"
                + " AND (depreciated_to IS NULL OR extract(day from depreciated_to) = 1)"
                + " AND (status = 'Draft' OR capitalisation_date IS NOT NULL) AND ((status = 'Disposed') = (disposal_date IS NOT NULL))"));
        });
        m.Entity<AssetTransaction>(e =>
        {
            e.HasIndex(x => x.AssetId).IsUnique().HasFilter("status = 'Pending'").HasDatabaseName("ix_asset_transactions_one_pending");
            e.HasIndex(x => new { x.AssetId, x.Date });
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FixedAsset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.CreditAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ProceedsAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ExpenseAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ClearingAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.ToBranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.ToCustodianId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.PartyType).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Method).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.WdvRate).HasPrecision(7, 4);
            e.Property(x => x.ToLocation).HasMaxLength(200);
            e.Property(x => x.Notes).HasMaxLength(500);
            e.Property(x => x.DecisionNote).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_asset_transactions",
                "amount >= 0 AND opening_accumulated >= 0 AND opening_months_depreciated >= 0 AND ((status = 'Posted') = (decided_at IS NOT NULL) OR status IN ('Rejected', 'Cancelled'))"));
        });
        m.Entity<StandardCost>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.ItemId, x.EffectiveFrom });
            // One released standard per item and effective date.
            e.HasIndex(x => new { x.ItemId, x.EffectiveFrom }).IsUnique().HasFilter("status = 'Released'").HasDatabaseName("ux_standard_costs_released");
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Bom>().WithMany().HasForeignKey(x => x.BomId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Source).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.LotSize).HasPrecision(18, 3);
            e.Property(x => x.MaterialCost).HasPrecision(18, 4);
            e.Property(x => x.ConversionCost).HasPrecision(18, 4);
            e.Property(x => x.OverheadCost).HasPrecision(18, 4);
            e.Property(x => x.TotalCost).HasPrecision(18, 4);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.StandardCostId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_standard_costs",
                "lot_size > 0 AND material_cost >= 0 AND conversion_cost >= 0 AND overhead_cost >= 0 AND total_cost >= 0"
                + " AND (status <> 'Released' OR (released_at IS NOT NULL AND released_by IS NOT NULL))"));
        });
        m.Entity<StandardCostLine>(e =>
        {
            e.HasIndex(x => new { x.StandardCostId, x.LineNo }).IsUnique();
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ComponentItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<WorkCentre>().WithMany().HasForeignKey(x => x.WorkCentreId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Description).HasMaxLength(300);
            e.Property(x => x.CostSource).HasMaxLength(20);
            e.Property(x => x.Quantity).HasPrecision(18, 6);
            e.Property(x => x.UnitCost).HasPrecision(18, 4);
            e.Property(x => x.Amount).HasPrecision(18, 4);
        });
        m.Entity<MaterialReservation>(e =>
        {
            // One reservation row per order and item.
            e.HasIndex(x => new { x.SourceId, x.ItemId }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.BranchId, x.ItemId }).HasFilter("status = 'Open'").HasDatabaseName("ix_material_reservations_open");
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.SourceType).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.SourceNumber).HasMaxLength(60);
            e.Property(x => x.CloseReason).HasMaxLength(500);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.IssuedQuantity).HasPrecision(18, 3);
            e.Property(x => x.RequestedQuantity).HasPrecision(18, 3);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_material_reservations",
                "quantity >= 0 AND issued_quantity >= 0 AND requested_quantity >= 0 AND issued_quantity <= quantity AND (status = 'Open' OR closed_at IS NOT NULL)"));
        });
        m.Entity<Rfq>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique().HasFilter("number IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            // One live RFQ per requisition, so responses are never split between two evaluations.
            e.HasIndex(x => x.RequisitionId).IsUnique().HasFilter("status IN ('Draft', 'Issued')").HasDatabaseName("ux_rfqs_live_per_requisition");
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PurchaseRequisition>().WithMany().HasForeignKey(x => x.RequisitionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SupplierQuotation>().WithMany().HasForeignKey(x => x.AwardedQuotationId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Terms).HasMaxLength(2000);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.AwardReason).HasMaxLength(500);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Version).IsRowVersion();
            e.HasMany(x => x.Suppliers).WithOne().HasForeignKey(l => l.RfqId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_rfqs",
                "response_due_date >= rfq_date AND technical_weight BETWEEN 0 AND 100 AND minimum_technical_score BETWEEN 0 AND 100"
                + " AND (status = 'Draft' OR status = 'Cancelled' OR (number IS NOT NULL AND issued_at IS NOT NULL))"
                + " AND (status <> 'Awarded' OR (awarded_quotation_id IS NOT NULL AND awarded_at IS NOT NULL))"));
        });
        m.Entity<RfqSupplier>(e =>
        {
            e.HasIndex(x => new { x.RfqId, x.SupplierId }).IsUnique();
            e.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.EvaluationNotes).HasMaxLength(1000);
            e.ToTable(t => t.HasCheckConstraint("ck_rfq_suppliers", "technical_score IS NULL OR technical_score BETWEEN 0 AND 100"));
        });
        m.Entity<GlClearing>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.AccountId, x.ClearingDate });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.ReversalReason).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.ClearingId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_gl_clearings",
                "amount > 0 AND (status <> 'Reversed' OR (reversed_at IS NOT NULL AND reversed_by IS NOT NULL AND reversal_reason IS NOT NULL))"));
        });
        m.Entity<GlClearingLine>(e =>
        {
            // A journal line is cleared at most once at a time.
            e.HasIndex(x => x.JournalLineId).IsUnique().HasFilter("active").HasDatabaseName("ux_gl_clearing_lines_active");
            e.HasIndex(x => x.ClearingId);
            e.HasOne<JournalLine>().WithMany().HasForeignKey(x => x.JournalLineId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_gl_clearing_lines", "amount <> 0"));
        });
        m.Entity<VendorReconciliation>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.SupplierId, x.ToDate });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.ReconciliationId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_vendor_reconciliations",
                "to_date >= from_date AND (status <> 'Completed' OR (completed_at IS NOT NULL AND completed_by IS NOT NULL))"));
        });
        m.Entity<VendorStatementLine>(e =>
        {
            e.HasIndex(x => new { x.ReconciliationId, x.LineNo }).IsUnique();
            // One of our ledger entries answers at most one statement line in a reconciliation.
            e.HasIndex(x => new { x.ReconciliationId, x.MatchedJournalLineId }).IsUnique().HasFilter("matched_journal_line_id IS NOT NULL");
            e.HasOne<JournalLine>().WithMany().HasForeignKey(x => x.MatchedJournalLineId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Reference).HasMaxLength(100);
            e.Property(x => x.Description).HasMaxLength(300);
            e.ToTable(t => t.HasCheckConstraint("ck_vendor_statement_lines",
                "debit >= 0 AND credit >= 0 AND (debit > 0) <> (credit > 0) AND (matched_journal_line_id IS NOT NULL OR NOT manual_match)"));
        });
        m.Entity<AssetVerification>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            // One open count sheet per branch at a time, so two sheets never compete for the same assets.
            e.HasIndex(x => x.BranchId).IsUnique().HasFilter("status = 'Open'").HasDatabaseName("ux_asset_verifications_open");
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Location).HasMaxLength(200);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.VerificationId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_asset_verifications",
                "(status <> 'Completed' OR (completed_at IS NOT NULL AND completed_by IS NOT NULL)) AND (status <> 'Cancelled' OR cancelled_at IS NOT NULL)"));
        });
        m.Entity<AssetVerificationLine>(e =>
        {
            e.HasIndex(x => new { x.VerificationId, x.LineNo }).IsUnique();
            e.HasIndex(x => new { x.VerificationId, x.AssetId }).IsUnique();
            e.HasIndex(x => x.AssetId);
            e.HasOne<FixedAsset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.ExpectedLocation).HasMaxLength(200);
            e.Property(x => x.FoundLocation).HasMaxLength(200);
            e.Property(x => x.Remarks).HasMaxLength(500);
            e.Property(x => x.NetBookValue).HasPrecision(18, 2);
            e.Property(x => x.Result).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Condition).HasConversion<string>().HasMaxLength(20);
            e.ToTable(t => t.HasCheckConstraint("ck_asset_verification_lines",
                "(result = 'Pending') = (checked_at IS NULL) AND (result = 'Found') = (condition IS NOT NULL)"));
        });
        m.Entity<DepreciationRun>(e =>
        {
            e.HasIndex(x => x.CompanyId).IsUnique().HasFilter("status = 'Draft'").HasDatabaseName("ix_depreciation_runs_one_draft");
            e.HasIndex(x => new { x.CompanyId, x.Month }).IsUnique().HasFilter("status <> 'Reversed'");
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.DepreciationRunId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.ReversalReason).HasMaxLength(500);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_depreciation_runs",
                "extract(day from month) = 1 AND total >= 0 AND ((status = 'Draft') = (posted_at IS NULL))"));
        });
        m.Entity<Budget>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.FinancialYearId, x.BranchId, x.Status });
            // One open draft/pending budget per year and scope (company-wide or one branch). The migration adds the matching
            // ux_budgets_approved_scope index (at most one approved budget per scope), which EF cannot model on the same columns.
            e.HasIndex(x => new { x.CompanyId, x.FinancialYearId, x.BranchId }).IsUnique().HasFilter("status IN ('Draft', 'PendingApproval')").AreNullsDistinct(false)
                .HasDatabaseName("ux_budgets_open_scope");
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FinancialYear>().WithMany().HasForeignKey(x => x.FinancialYearId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Budget>().WithMany().HasForeignKey(x => x.SupersedesId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.BudgetId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.RejectionReason).HasMaxLength(500);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_budgets", "revision >= 1 AND ((status = 'Approved' OR status = 'Superseded') = (approved_at IS NOT NULL))"));
        });
        m.Entity<BankStatement>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.BankAccountId, x.FromDate });
            e.HasIndex(x => new { x.BankAccountId, x.ContentHash }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.BankAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.StatementId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.FileName).HasMaxLength(200);
            e.Property(x => x.ContentHash).HasMaxLength(64);
            e.ToTable(t => t.HasCheckConstraint("ck_bank_statements", "to_date >= from_date"));
        });
        m.Entity<BankStatementLine>(e =>
        {
            e.HasIndex(x => new { x.StatementId, x.LineNo }).IsUnique();
            e.HasIndex(x => new { x.BankAccountId, x.TransactionDate });
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.BankAccountId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.Reference).HasMaxLength(100);
            e.ToTable(t => t.HasCheckConstraint("ck_bank_statement_lines", "amount <> 0"));
        });
        m.Entity<BankMatch>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.BankAccountId });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.BankAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.StatementLines).WithOne().HasForeignKey(l => l.MatchId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.JournalLines).WithOne().HasForeignKey(l => l.MatchId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<BankMatchStatementLine>(e =>
        {
            e.HasKey(x => new { x.MatchId, x.StatementLineId });
            e.HasIndex(x => x.StatementLineId).IsUnique();
            e.HasOne<BankStatementLine>().WithMany().HasForeignKey(x => x.StatementLineId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<BankMatchJournalLine>(e =>
        {
            e.HasKey(x => new { x.MatchId, x.JournalLineId });
            e.HasIndex(x => x.JournalLineId).IsUnique();
            e.HasOne<JournalLine>().WithMany().HasForeignKey(x => x.JournalLineId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<Rajex.Domain.Notifications.Notification>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.CompanyId, x.CreatedAt });
            e.HasIndex(x => new { x.UserId, x.DedupKey }).IsUnique().HasFilter("resolved_at IS NULL");
            e.HasIndex(x => new { x.EntityType, x.EntityId }).HasFilter("resolved_at IS NULL");
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Event).HasMaxLength(80);
            e.Property(x => x.Body).HasMaxLength(1000);
            e.Property(x => x.Link).HasMaxLength(300);
            e.Property(x => x.EntityType).HasMaxLength(60);
            e.Property(x => x.DedupKey).HasMaxLength(120);
        });
        m.Entity<Rajex.Domain.Notifications.NotificationSourceEntry>(e =>
        {
            e.ToTable("notification_sources");
            e.HasKey(x => x.AuditLogId);
            e.Property(x => x.AuditLogId).ValueGeneratedNever();
            e.HasIndex(x => x.ProcessedAt);
        });
        m.Entity<Rajex.Domain.Notifications.UserNotificationSettings>(e =>
        {
            e.HasKey(x => x.UserId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<Rajex.Domain.Notifications.EmailMessage>(e =>
        {
            e.HasIndex(x => new { x.Status, x.NextAttemptAt });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ToAddress).HasMaxLength(256);
            e.Property(x => x.Subject).HasMaxLength(250);
            e.Property(x => x.Body).HasMaxLength(4000);
            e.Property(x => x.LastError).HasMaxLength(500);
        });
        m.Entity<Rajex.Domain.Documents.Attachment>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.EntityType, x.EntityId });
            e.HasIndex(x => x.StorageKey).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UploadedBy).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.RemovedBy).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.EntityType).HasMaxLength(60);
            e.Property(x => x.FileName).HasMaxLength(160);
            e.Property(x => x.ContentType).HasMaxLength(120);
            e.Property(x => x.Sha256).HasMaxLength(64).IsFixedLength();
            e.Property(x => x.StorageKey).HasMaxLength(120);
            e.ToTable(t => t.HasCheckConstraint("ck_attachments", "size_bytes > 0 AND length(sha256) = 64 AND ((removed_at IS NULL AND removed_by IS NULL AND removal_reason IS NULL) OR (removed_at IS NOT NULL AND removed_by IS NOT NULL AND removal_reason IS NOT NULL))"));
        });
        m.Entity<BudgetLine>(e =>
        {
            e.HasIndex(x => new { x.BudgetId, x.AccountId, x.Month }).IsUnique();
            e.HasIndex(x => x.AccountId);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_budget_lines", "extract(day from month) = 1 AND amount <> 0"));
        });
        m.Entity<DepreciationLine>(e =>
        {
            e.HasIndex(x => new { x.DepreciationRunId, x.AssetId }).IsUnique();
            e.HasIndex(x => x.AssetId);
            e.HasOne<FixedAsset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_depreciation_lines", "amount >= 0 AND months >= 0 AND extract(day from from_month) = 1"));
        });
        m.Entity<AssetBookEntry>(e =>
        {
            e.HasIndex(x => new { x.AssetId, x.Date });
            e.HasIndex(x => new { x.SourceType, x.SourceId });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FixedAsset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.SourceType).HasMaxLength(50);
        });

        m.Entity<GstPortalRequest>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.SalesInvoiceId, x.CreatedAt });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SalesInvoice>().WithMany().HasForeignKey(x => x.SalesInvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Operation).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Outcome).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Provider).HasMaxLength(50);
            e.Property(x => x.Reference).HasMaxLength(64);
            e.Property(x => x.ErrorCode).HasMaxLength(50);
            e.Property(x => x.Message).HasMaxLength(1000);
        });
        m.Entity<TdsChallanLine>(e =>
        {
            e.HasIndex(x => new { x.ChallanId, x.LineNo }).IsUnique();
            e.HasOne<TdsSection>().WithMany().HasForeignKey(x => x.TdsSectionId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_tds_challan_lines", "amount > 0"));
        });
    }

    private static void ConfigureInventory(ModelBuilder m)
    {
        m.Entity<Unit>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(100);
        });
        m.Entity<ItemCategory>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(20);
        });
        m.Entity<Item>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Barcode }).IsUnique().HasFilter("barcode IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.Name });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ItemCategory>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Unit>().WithMany().HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.InventoryAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.CogsAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.IncomeAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ExpenseAccountId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Barcode).HasMaxLength(50);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.HsnCode).HasMaxLength(10);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.GstRate).HasPrecision(5, 2);
            e.Property(x => x.SalesRate).HasPrecision(18, 4);
            e.Property(x => x.PurchaseRate).HasPrecision(18, 4);
            e.Property(x => x.ReorderLevel).HasPrecision(18, 3);
            e.Property(x => x.ReorderQuantity).HasPrecision(18, 3);
            e.ToTable(t => t.HasCheckConstraint("ck_items",
                "gst_rate BETWEEN 0 AND 100 AND reorder_level >= 0 AND reorder_quantity >= 0 AND (sales_rate IS NULL OR sales_rate >= 0) " +
                "AND (purchase_rate IS NULL OR purchase_rate >= 0) AND (NOT track_expiry OR track_batch) " +
                "AND (type <> 'Stock' OR (inventory_account_id IS NOT NULL AND cogs_account_id IS NOT NULL)) " +
                "AND (type <> 'Service' OR (NOT track_batch AND inventory_account_id IS NULL AND cogs_account_id IS NULL))"));
        });
        m.Entity<Warehouse>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Address).HasMaxLength(1000);
        });

        m.Entity<StockBalance>(e =>
        {
            e.HasIndex(x => new { x.ItemId, x.WarehouseId }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.WarehouseId });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.QualityQuantity).HasPrecision(18, 3);
            e.Property(x => x.BlockedQuantity).HasPrecision(18, 3);
            e.Ignore(x => x.UnrestrictedQuantity);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_stock_balances", "quantity >= 0 AND value >= 0 AND (quantity <> 0 OR value = 0)");
                t.HasCheckConstraint("ck_stock_balances_stock_types", "quality_quantity >= 0 AND blocked_quantity >= 0 AND quality_quantity + blocked_quantity <= quantity");
            });
        });
        m.Entity<StockBatch>(e =>
        {
            e.HasIndex(x => new { x.ItemId, x.WarehouseId, x.BatchNo }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.ExpiryDate });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.BatchNo).HasMaxLength(40);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.ToTable(t => t.HasCheckConstraint("ck_stock_batches", "quantity >= 0"));
        });
        m.Entity<StockLayer>(e =>
        {
            e.HasIndex(x => new { x.ItemId, x.WarehouseId, x.LayerDate, x.Sequence });
            e.HasIndex(x => x.MovementId).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<StockMovement>().WithMany().HasForeignKey(x => x.MovementId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.RemainingQuantity).HasPrecision(18, 3);
            e.ToTable(t => t.HasCheckConstraint("ck_stock_layers",
                "quantity > 0 AND remaining_quantity >= 0 AND remaining_quantity <= quantity AND remaining_value >= 0 AND (remaining_quantity <> 0 OR remaining_value = 0)"));
        });
        m.Entity<StockLayerConsumption>(e =>
        {
            e.HasIndex(x => x.MovementId);
            e.HasIndex(x => x.LayerId);
            e.HasOne<StockMovement>().WithMany().HasForeignKey(x => x.MovementId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<StockLayer>().WithMany().HasForeignKey(x => x.LayerId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.ToTable(t => t.HasCheckConstraint("ck_stock_layer_consumptions", "quantity > 0 AND value >= 0"));
        });
        m.Entity<StockMovement>(e =>
        {
            e.Property(x => x.Sequence).UseIdentityAlwaysColumn();
            e.Property(x => x.Use).HasConversion<string>().HasMaxLength(20).HasDefaultValue(StockUse.Unrestricted);
            e.HasIndex(x => x.Sequence).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.ItemId, x.WarehouseId, x.MovementDate, x.Sequence });
            e.HasIndex(x => new { x.CompanyId, x.MovementDate });
            e.HasIndex(x => new { x.SourceType, x.SourceId });
            e.HasIndex(x => x.RelatedLineId);
            e.HasIndex(x => x.ReversalOfId).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<StockMovement>().WithMany().HasForeignKey(x => x.ReversalOfId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.UnitCost).HasPrecision(18, 4);
            e.Property(x => x.BalanceQuantity).HasPrecision(18, 3);
            e.Property(x => x.BatchNo).HasMaxLength(40);
            e.Property(x => x.SourceType).HasMaxLength(40);
            e.Property(x => x.SourceNumber).HasMaxLength(60);
            e.ToTable(t => t.HasCheckConstraint("ck_stock_movements",
                "quantity <> 0 AND unit_cost >= 0 AND sign(value) * sign(quantity) >= 0 AND balance_quantity >= 0 AND balance_value >= 0"));
        });

        m.Entity<StockAdjustment>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.OffsetAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Journal>().WithMany().HasForeignKey(x => x.JournalId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Rajex.Domain.Maintenance.MaintenanceWorkOrder>().WithMany().HasForeignKey(x => x.MaintenanceWorkOrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.MaintenanceWorkOrderId).HasFilter("maintenance_work_order_id IS NOT NULL");
            e.ToTable(t => t.HasCheckConstraint("ck_stock_adjustments_work_order", "maintenance_work_order_id IS NULL OR kind IN ('Issue', 'Receipt')"));
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.RejectionReason).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Version).IsRowVersion();
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.AdjustmentId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<StockAdjustmentLine>(e =>
        {
            e.HasIndex(x => new { x.AdjustmentId, x.LineNo }).IsUnique();
            e.HasIndex(x => x.ItemId);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.BookQuantity).HasPrecision(18, 3);
            e.Property(x => x.PostedQuantity).HasPrecision(18, 3);
            e.Property(x => x.UnitCost).HasPrecision(18, 4);
            e.Property(x => x.BatchNo).HasMaxLength(40);
            e.ToTable(t => t.HasCheckConstraint("ck_stock_adjustment_lines", "quantity >= 0 AND (unit_cost IS NULL OR unit_cost >= 0)"));
        });

        m.Entity<StockTransfer>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.FromWarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.ToWarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Version).IsRowVersion();
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.TransferId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_stock_transfers_warehouses", "from_warehouse_id <> to_warehouse_id"));
        });
        m.Entity<StockTransferLine>(e =>
        {
            e.HasIndex(x => new { x.TransferId, x.LineNo }).IsUnique();
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.BatchNo).HasMaxLength(40);
            e.ToTable(t => t.HasCheckConstraint("ck_stock_transfer_lines", "quantity > 0"));
        });

        HrSettlementModel.Configure(m);
        Phase10Model.Configure(m);
        Phase11Model.Configure(m);
        Phase12Model.Configure(m);
        EhsModel.Configure(m);
        WorkflowModel.Configure(m);
        Phase2Model.Configure(m);
        Phase2EModel.Configure(m);
        Phase3Model.Configure(m);
        Phase3CModel.Configure(m);
        AutomationModel.Configure(m);
    }

    public override Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var uid = currentUser?.UserId;
        foreach (var entry in ChangeTracker.Entries<Entity>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAt = now;
                entry.Entity.CreatedBy ??= uid;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAt = now;
                entry.Entity.UpdatedBy = uid;
            }
        }
        return base.SaveChangesAsync(ct);
    }
}
