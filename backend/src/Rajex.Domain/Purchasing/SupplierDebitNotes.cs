namespace Rajex.Domain.Purchasing;

public enum DebitNoteReason { PurchaseReturn, PriceAdjustment, Shortage, Other }
public enum DebitNoteStatus { Draft, PendingApproval, Posted, Cancelled }

/// <summary>
/// A debit note to a supplier against one posted supplier invoice: goods returned (stock leaves the warehouse at the cost it came in)
/// or a value reduction. It reduces the supplier payable and reverses the input GST of the lines it covers, and the bill's TDS in
/// proportion. The number is assigned when it is posted.
/// </summary>
public class SupplierDebitNote : PurchaseDocument
{
    public Guid SupplierId { get; set; }
    public Guid SupplierInvoiceId { get; set; }
    public DateOnly NoteDate { get; set; }
    public DebitNoteReason Reason { get; set; }
    public string? ReasonText { get; set; }
    public DebitNoteStatus Status { get; set; }
    /// <summary>Purchase returns of stock items: the warehouse the goods leave from.</summary>
    public Guid? WarehouseId { get; set; }
    public bool IsInterState { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal Cgst { get; set; }
    public decimal Sgst { get; set; }
    public decimal Igst { get; set; }
    public decimal TotalAmount { get; set; }
    /// <summary>TDS of the bill reversed by this note (in proportion to the taxable value), fixed at posting.</summary>
    public decimal TdsAmount { get; set; }
    public decimal TdsBase { get; set; }
    public Guid? JournalId { get; set; }
    public List<SupplierDebitNoteLine> Lines { get; set; } = [];
    /// <summary>The reduction in what the supplier is owed (the bill's payable was net of TDS).</summary>
    public decimal PayableAmount => TotalAmount - TdsAmount;
}

public class SupplierDebitNoteLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid NoteId { get; set; }
    public int LineNo { get; set; }
    public Guid SupplierInvoiceLineId { get; set; }
    public Guid? GoodsReceiptLineId { get; set; }
    public Guid? ItemId { get; set; }
    /// <summary>Ledger the bill line debited (the item's inventory ledger for stock items).</summary>
    public Guid AccountId { get; set; }
    public string Description { get; set; } = "";
    /// <summary>Purchase returns of serial-tracked items: the serials that go back, one per stock unit.</summary>
    public List<string> SerialNos { get; set; } = [];
    public decimal Quantity { get; set; }
    public decimal Rate { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal GstRate { get; set; }
    public decimal Cgst { get; set; }
    public decimal Sgst { get; set; }
    public decimal Igst { get; set; }
    /// <summary>Purchase returns of stock items: stock value taken out of the warehouse.</summary>
    public decimal CostValue { get; set; }
}
