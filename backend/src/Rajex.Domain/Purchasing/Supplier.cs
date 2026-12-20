using Rajex.Domain.Common;

namespace Rajex.Domain.Purchasing;

public class Supplier : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? LegalName { get; set; }
    public string? Gstin { get; set; }
    public string? Pan { get; set; }
    /// <summary>GST state code; decides intra-state (CGST+SGST) vs inter-state (IGST) supply.</summary>
    public string? StateCode { get; set; }
    public string? Address { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public int PaymentTermsDays { get; set; } = 30;
    /// <summary>Payables control account for this supplier (defaults to the company's trade payables ledger).</summary>
    public Guid PayableAccountId { get; set; }
    public Rajex.Domain.Tax.SupplierGstTreatment GstTreatment { get; set; }
    public Rajex.Domain.Tax.DeducteeType DeducteeType { get; set; } = Rajex.Domain.Tax.DeducteeType.Other;
    /// <summary>Default TDS section for this supplier's bills; null = no TDS by default.</summary>
    public Guid? TdsSectionId { get; set; }
    public bool IsActive { get; set; } = true;
}

public enum SupplierBankStatus { Pending, Active, Rejected, Superseded }

/// <summary>
/// A supplier's bank account. A new or changed account is a request that a second person must approve before it becomes the
/// supplier's active account (payment-fraud control). Rows are never edited or deleted: an approved account is later superseded.
/// </summary>
public class SupplierBankAccount : ICompanyOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid SupplierId { get; set; }
    public string AccountName { get; set; } = "";
    public string AccountNumber { get; set; } = "";
    public string Ifsc { get; set; } = "";
    public string? BankName { get; set; }
    public string? BranchName { get; set; }
    public SupplierBankStatus Status { get; set; }
    public string? Note { get; set; }
    public Guid? RequestedBy { get; set; }
    public DateTimeOffset RequestedAt { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? RejectionReason { get; set; }
}

/// <summary>Sub-ledger dimension on journal lines. Every line on a payables account carries the supplier.</summary>
public enum PartyType { Supplier, Customer, Employee }
