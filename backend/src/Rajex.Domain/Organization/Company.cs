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
