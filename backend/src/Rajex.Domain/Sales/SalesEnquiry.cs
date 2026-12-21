using Rajex.Domain.Common;

namespace Rajex.Domain.Sales;

public enum EnquiryStatus { Open, Quoted, Lost, Cancelled }

/// <summary>
/// A customer's or prospect's request for prices (5.2), before a quotation. A prospect not yet set up as a customer is recorded by name;
/// a customer is chosen when the quotation is prepared. Quoting links the enquiry to the quotation it produced.
/// </summary>
public class SalesEnquiry : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string? Number { get; set; }
    public DateOnly EnquiryDate { get; set; }
    public Guid? CustomerId { get; set; }
    public string? ProspectName { get; set; }
    public string? ContactName { get; set; }
    public string? ContactPhone { get; set; }
    public string? ContactEmail { get; set; }
    /// <summary>How the enquiry came in: phone, e-mail, visit, website, tender, other.</summary>
    public string Source { get; set; } = "Phone";
    public string Subject { get; set; } = "";
    public DateOnly? RequiredBy { get; set; }
    public Guid? SalespersonId { get; set; }
    public EnquiryStatus Status { get; set; }
    public Guid? QuotationId { get; set; }
    public string? CloseReason { get; set; }
    public string? Notes { get; set; }
    public string? IdempotencyKey { get; set; }
    public uint Version { get; set; }
    public List<SalesEnquiryLine> Lines { get; set; } = [];
}

public class SalesEnquiryLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid EnquiryId { get; set; }
    public int LineNo { get; set; }
    public Guid? ItemId { get; set; }
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; }
    public string Uom { get; set; } = "NOS";
    /// <summary>Price the customer is looking for, if they said; the quotation sets the real price.</summary>
    public decimal? TargetRate { get; set; }
}
