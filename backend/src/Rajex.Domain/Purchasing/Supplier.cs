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

/// <summary>Sub-ledger dimension on journal lines. Every line on a payables account carries the supplier.</summary>
public enum PartyType { Supplier, Customer, Employee }
