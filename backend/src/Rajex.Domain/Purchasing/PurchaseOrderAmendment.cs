using Rajex.Domain.Common;

namespace Rajex.Domain.Purchasing;

public enum PurchaseOrderAmendmentStatus { PendingApproval, Applied, Rejected, Withdrawn }

/// <summary>
/// A change to an approved purchase order (quantities, rates of lines not yet received, new lines, expected date, terms), with the
/// before and after values. It is applied only once approved (by another user when the company requires purchase approval); each applied
/// amendment raises the order's amendment number. Never deleted.
/// </summary>
public class PurchaseOrderAmendment : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid PurchaseOrderId { get; set; }
    /// <summary>The order's amendment number once this is applied.</summary>
    public int AmendmentNo { get; set; }
    public string Reason { get; set; } = "";
    public PurchaseOrderAmendmentStatus Status { get; set; }
    public decimal OldTotal { get; set; }
    public decimal NewTotal { get; set; }
    public DateOnly? OldExpectedDate { get; set; }
    public DateOnly? NewExpectedDate { get; set; }
    public string? OldTerms { get; set; }
    public string? NewTerms { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? RejectionReason { get; set; }
    /// <summary>Database transaction that applied it: the purchase-order guard triggers allow the change only inside that transaction.</summary>
    public long? AppliedTxid { get; set; }
    public string? IdempotencyKey { get; set; }
    public List<PurchaseOrderAmendmentLine> Lines { get; set; } = [];
}

public class PurchaseOrderAmendmentLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AmendmentId { get; set; }
    /// <summary>The order line changed; null for a line added by the amendment.</summary>
    public Guid? PurchaseOrderLineId { get; set; }
    public int LineNo { get; set; }
    public string Description { get; set; } = "";
    public Guid? ItemId { get; set; }
    public Guid AccountId { get; set; }
    public string Uom { get; set; } = "NOS";
    public decimal UnitFactor { get; set; } = 1;
    public decimal GstRate { get; set; }
    public decimal OldQuantity { get; set; }
    public decimal NewQuantity { get; set; }
    public decimal OldRate { get; set; }
    public decimal NewRate { get; set; }
}
