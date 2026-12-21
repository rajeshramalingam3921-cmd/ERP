using Rajex.Domain.Common;

namespace Rajex.Domain.Purchasing;

public enum ServiceEntryStatus { Draft, Submitted, Approved, Cancelled }

/// <summary>
/// A service entry sheet (3.8): the services a supplier performed against the service lines of an approved purchase order, for a period,
/// entered by the person who received them and approved by someone else. Approval posts an ordinary goods receipt for those lines, so the
/// accrual (Dr expense / Cr GRNI) and three-way matching of the supplier's bill are exactly as for any receipt. A rejected sheet goes back
/// to draft with the reason.
/// </summary>
public class ServiceEntrySheet : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string? Number { get; set; }
    public Guid PurchaseOrderId { get; set; }
    public Guid SupplierId { get; set; }
    public DateOnly EntryDate { get; set; }
    public DateOnly PeriodFrom { get; set; }
    public DateOnly PeriodTo { get; set; }
    public string WorkDone { get; set; } = "";
    public string? SupplierReference { get; set; }
    public ServiceEntryStatus Status { get; set; }
    public decimal TotalAmount { get; set; }
    public Guid? SubmittedBy { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? RejectionReason { get; set; }
    public string? CancelReason { get; set; }
    /// <summary>The goods receipt posted on approval.</summary>
    public Guid? GoodsReceiptId { get; set; }
    public string? IdempotencyKey { get; set; }
    public uint Version { get; set; }
    public List<ServiceEntryLine> Lines { get; set; } = [];
}

public class ServiceEntryLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SheetId { get; set; }
    public Guid PurchaseOrderLineId { get; set; }
    public int LineNo { get; set; }
    public decimal Quantity { get; set; }
    /// <summary>The order line's rate when the sheet was saved; the receipt uses the order rate.</summary>
    public decimal Rate { get; set; }
    public decimal Amount { get; set; }
    public string? Remarks { get; set; }
}
