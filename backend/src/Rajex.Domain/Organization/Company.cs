using Rajex.Domain.Common;

namespace Rajex.Domain.Organization;

public class Company : Entity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? LegalName { get; set; }
    public string? Gstin { get; set; }
    public string? Pan { get; set; }
    /// <summary>Two-digit GST state code of the registered office, e.g. "33" for Tamil Nadu.</summary>
    public string? StateCode { get; set; }
    public string? Address { get; set; }
    public string BaseCurrency { get; set; } = "INR";
    /// <summary>Month (1-12) in which the financial year begins. India: April (4).</summary>
    public int FinancialYearStartMonth { get; set; } = 4;
    /// <summary>When true, manual journals need a different user's approval before posting (maker-checker).</summary>
    public bool RequireJournalApproval { get; set; } = true;
    /// <summary>Requisitions and purchase orders need a different user's approval.</summary>
    public bool RequirePurchaseApproval { get; set; } = true;
    /// <summary>Supplier payments need a different user's approval before posting.</summary>
    public bool RequirePaymentApproval { get; set; } = true;
    /// <summary>Allowed difference (%) between invoice rate and PO rate before the match becomes an exception.</summary>
    public decimal PurchasePriceTolerancePercent { get; set; }
    /// <summary>Sales orders need a different user's approval (orders over a customer's credit limit always do).</summary>
    public bool RequireSalesOrderApproval { get; set; }
    /// <summary>How issues are costed. Can be changed only before the first stock movement.</summary>
    public Rajex.Domain.Inventory.ValuationMethod InventoryValuationMethod { get; set; }
    /// <summary>Stock adjustments (opening, write-offs, counts) need a different user's approval before posting.</summary>
    public bool RequireStockAdjustmentApproval { get; set; } = true;
    /// <summary>Approving a sales order hard-reserves stock in its branch; other orders cannot dispatch reserved stock.</summary>
    public bool HardStockReservations { get; set; }
    /// <summary>When on, GST rates on documents must be one of the company's rate slabs valid on the document date.</summary>
    public bool EnforceGstRates { get; set; }
    /// <summary>Minimum HSN/SAC digits required on tax invoices (0 = optional; otherwise 4, 6 or 8).</summary>
    public int MinHsnDigits { get; set; }
    /// <summary>Invoice value above which an inter-state sale to an unregistered buyer is reported as B2C-large (configurable, not assumed).</summary>
    public decimal? B2clThreshold { get; set; }
    /// <summary>Letter of undertaking for zero-rated supplies to SEZ/overseas buyers without paying IGST.</summary>
    public string? LutNumber { get; set; }
    public DateOnly? LutValidFrom { get; set; }
    public DateOnly? LutValidTo { get; set; }
    /// <summary>Round TDS to whole rupees (otherwise to paise).</summary>
    public bool TdsRoundToRupee { get; set; } = true;
    /// <summary>Weekly off days for attendance and leave, as comma-separated day names (for example "Sunday" or "Saturday,Sunday"). Empty = none.</summary>
    public string WeeklyOffDays { get; set; } = "Sunday";
    public Hr.UnmarkedAttendance UnmarkedAttendance { get; set; } = Hr.UnmarkedAttendance.Present;
    /// <summary>Liability ledger credited with net pay when payroll is approved (cleared by salary payments).</summary>
    public Guid? SalaryPayableAccountId { get; set; }
    /// <summary>Asset ledger debited when an employee advance is paid and credited as payroll recovers it.</summary>
    public Guid? EmployeeAdvanceAccountId { get; set; }
    /// <summary>Comma-separated codes of optional modules switched off (see <see cref="ModuleSwitches"/>).</summary>
    public string DisabledModules { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

public class Branch : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Gstin { get; set; }
    public string? StateCode { get; set; }
    public string? Address { get; set; }
    public bool IsHeadOffice { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Department : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

public enum FinancialYearStatus { Open, Closed }
public enum PeriodStatus { Open, Closed }

public class FinancialYear : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    /// <summary>Short code such as "2026-27"; used in document numbers.</summary>
    public string Code { get; set; } = "";
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public FinancialYearStatus Status { get; set; } = FinancialYearStatus.Open;
    public List<AccountingPeriod> Periods { get; set; } = [];
}

public class AccountingPeriod : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid FinancialYearId { get; set; }
    public string Name { get; set; } = "";
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public PeriodStatus Status { get; set; } = PeriodStatus.Open;
    public DateTimeOffset? ClosedAt { get; set; }
    public Guid? ClosedBy { get; set; }
}

/// <summary>Per company/branch/document-type/financial-year counter. Incremented atomically in the database.</summary>
public class DocumentSequence : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid FinancialYearId { get; set; }
    public string DocumentType { get; set; } = "";
    public string Prefix { get; set; } = "";
    public long LastNumber { get; set; }
}
