using Rajex.Domain.Common;

namespace Rajex.Domain.Sales;

public class Customer : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? LegalName { get; set; }
    public string? Gstin { get; set; }
    public string? Pan { get; set; }
    /// <summary>GST state code; the default place of supply (intra-state CGST+SGST vs inter-state IGST).</summary>
    public string? StateCode { get; set; }
    public string? BillingAddress { get; set; }
    public string? ShippingAddress { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public int PaymentTermsDays { get; set; } = 30;
    /// <summary>Maximum receivable exposure; null means no limit. Exceeding it sends orders/invoices for approval.</summary>
    public decimal? CreditLimit { get; set; }
    /// <summary>Receivables control account for this customer (defaults to the company's trade receivables ledger).</summary>
    public Guid ReceivableAccountId { get; set; }
    public Guid? SalespersonId { get; set; }
    /// <summary>Optional default price list for this customer.</summary>
    public Guid? PriceListId { get; set; }
    public Rajex.Domain.Tax.CustomerGstTreatment GstTreatment { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Salesperson : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public bool IsActive { get; set; } = true;
}
