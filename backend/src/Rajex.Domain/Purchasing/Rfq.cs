using Rajex.Domain.Common;

namespace Rajex.Domain.Purchasing;

/// <summary>Draft (editable) → Issued (sent to suppliers; responses evaluated) → Awarded (a quotation was selected and a draft order raised) / Cancelled.</summary>
public enum RfqStatus { Draft, Issued, Awarded, Cancelled }

/// <summary>
/// Request for quotation: an approved requisition sent to several suppliers with a response date. Suppliers' answers are recorded as supplier
/// quotations against the same requisition; the RFQ scores them on technical merit (entered by the buyer) and price, and awards one, which
/// selects that quotation and raises a draft purchase order through the normal path. Nothing is posted.
/// </summary>
public class Rfq : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid RequisitionId { get; set; }
    /// <summary>Assigned when issued.</summary>
    public string? Number { get; set; }
    public DateOnly RfqDate { get; set; }
    public DateOnly ResponseDueDate { get; set; }
    public RfqStatus Status { get; set; }
    /// <summary>Weight of the technical score in the evaluation (0–100); the commercial (price) score gets the rest.</summary>
    public decimal TechnicalWeight { get; set; }
    /// <summary>Quotations scoring below this technically are disqualified.</summary>
    public decimal MinimumTechnicalScore { get; set; }
    public string? Terms { get; set; }
    public string? Notes { get; set; }
    public string? IdempotencyKey { get; set; }
    public Guid? IssuedBy { get; set; }
    public DateTimeOffset? IssuedAt { get; set; }
    public Guid? AwardedQuotationId { get; set; }
    public Guid? AwardedBy { get; set; }
    public DateTimeOffset? AwardedAt { get; set; }
    /// <summary>Required when the award does not go to the best-ranked quotation.</summary>
    public string? AwardReason { get; set; }
    public string? CancelReason { get; set; }
    public uint Version { get; set; }
    public List<RfqSupplier> Suppliers { get; set; } = [];
}

public class RfqSupplier
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RfqId { get; set; }
    public Guid SupplierId { get; set; }
    /// <summary>Buyer's technical evaluation (0–100): quality, specification compliance, past performance.</summary>
    public decimal? TechnicalScore { get; set; }
    public string? EvaluationNotes { get; set; }
    /// <summary>The supplier said it will not quote.</summary>
    public bool Declined { get; set; }
}
