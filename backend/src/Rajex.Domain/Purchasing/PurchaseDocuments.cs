using Rajex.Domain.Common;

namespace Rajex.Domain.Purchasing;

public enum RequisitionStatus { Draft, PendingApproval, Approved, Rejected, Closed, Cancelled }
public enum PurchaseOrderStatus { Draft, PendingApproval, Approved, Closed, Cancelled }
public enum ReceiptStatus { Draft, Posted, Cancelled }
public enum SupplierInvoiceStatus { Draft, PendingApproval, Posted, Cancelled }
public enum MatchStatus { NotApplicable, Matched, Exception }
public enum PaymentStatus { Draft, PendingApproval, Posted, Cancelled }
public enum PaymentMode { BankTransfer, Cheque, Upi, Cash, Other }

public abstract class PurchaseDocument : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    /// <summary>Assigned from the branch sequence when the document leaves draft.</summary>
    public string? Number { get; set; }
    public string? Notes { get; set; }
    public Guid? SubmittedBy { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? RejectionReason { get; set; }
    public string? IdempotencyKey { get; set; }
    public uint Version { get; set; }
}

public class PurchaseRequisition : PurchaseDocument
{
    public DateOnly RequisitionDate { get; set; }
    public DateOnly? RequiredBy { get; set; }
    public RequisitionStatus Status { get; set; }
    public List<PurchaseRequisitionLine> Lines { get; set; } = [];
}

public class PurchaseRequisitionLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RequisitionId { get; set; }
    public int LineNo { get; set; }
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; }
    public string Uom { get; set; } = "NOS";
    public decimal EstimatedRate { get; set; }
    public Guid? AccountId { get; set; }
    /// <summary>Quantity already placed on approved purchase orders.</summary>
    public decimal OrderedQuantity { get; set; }
}

public class PurchaseOrder : PurchaseDocument
{
    public Guid SupplierId { get; set; }
    public DateOnly OrderDate { get; set; }
    public DateOnly? ExpectedDate { get; set; }
    public PurchaseOrderStatus Status { get; set; }
    public bool IsInterState { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public string? Terms { get; set; }
    /// <summary>Number of approved amendments applied to this order (0 = as originally approved).</summary>
    public int AmendmentNo { get; set; }
    public List<PurchaseOrderLine> Lines { get; set; } = [];
}

public class PurchaseOrderLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PurchaseOrderId { get; set; }
    public int LineNo { get; set; }
    public Guid? RequisitionLineId { get; set; }
    /// <summary>Purchase contract line this order line releases quantity against (rate, item and unit must match the contract).</summary>
    public Guid? ContractLineId { get; set; }
    /// <summary>Item master entry; for stock items the account is the item's inventory ledger and receipts add stock.</summary>
    public Guid? ItemId { get; set; }
    public string Description { get; set; } = "";
    /// <summary>Ledger debited on receipt (expense, or the item's inventory ledger for stock items).</summary>
    public Guid AccountId { get; set; }
    public decimal Quantity { get; set; }
    public string Uom { get; set; } = "NOS";
    /// <summary>Stock units per one <see cref="Uom"/> (1 unless the line uses an alternate unit of the item).</summary>
    public decimal UnitFactor { get; set; } = 1;
    public decimal Rate { get; set; }
    public decimal GstRate { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal ReceivedQuantity { get; set; }
    public decimal InvoicedQuantity { get; set; }
}

public class GoodsReceipt : PurchaseDocument
{
    public Guid SupplierId { get; set; }
    public Guid PurchaseOrderId { get; set; }
    public DateOnly ReceiptDate { get; set; }
    public string? SupplierDeliveryNote { get; set; }
    /// <summary>Where stock items are put away. Required when the receipt contains stock items.</summary>
    public Guid? WarehouseId { get; set; }
    public ReceiptStatus Status { get; set; }
    public decimal TotalAmount { get; set; }
    public Guid? JournalId { get; set; }
    public List<GoodsReceiptLine> Lines { get; set; } = [];
}

public class GoodsReceiptLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GoodsReceiptId { get; set; }
    public Guid PurchaseOrderLineId { get; set; }
    public int LineNo { get; set; }
    public decimal Quantity { get; set; }
    public string? BatchNo { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    /// <summary>Serial-tracked items: exactly one serial per stock unit received.</summary>
    public List<string> SerialNos { get; set; } = [];
    /// <summary>PO rate at receipt; GRNI is accrued at this rate.</summary>
    public decimal Rate { get; set; }
    public decimal Amount { get; set; }
    public decimal InvoicedQuantity { get; set; }
    /// <summary>Part of Amount already cleared from GRNI by posted invoices (keeps GRNI exact under partial invoicing).</summary>
    public decimal InvoicedAmount { get; set; }
}

public class SupplierInvoice : PurchaseDocument
{
    public Guid SupplierId { get; set; }
    public string SupplierInvoiceNumber { get; set; } = "";
    /// <summary>Upper-case alphanumerics without leading zeros; unique per supplier to stop duplicate bills.</summary>
    public string NormalizedNumber { get; set; } = "";
    /// <summary>Supplier's GSTIN when the bill was recorded (input tax is claimable only from registered suppliers).</summary>
    public string? SupplierGstin { get; set; }
    public DateOnly InvoiceDate { get; set; }
    public DateOnly PostingDate { get; set; }
    public DateOnly DueDate { get; set; }
    public SupplierInvoiceStatus Status { get; set; }
    public MatchStatus MatchStatus { get; set; }
    public string? MatchNotes { get; set; }
    public bool IsInterState { get; set; }
    /// <summary>When true, GST is paid directly to the government under Reverse Charge (Dr Input GST / Cr Output GST; excluded from supplier payable).</summary>
    public bool IsReverseCharge { get; set; }
    /// <summary>Optional foreign currency code (null = company base currency INR).</summary>
    public string? CurrencyCode { get; set; }
    /// <summary>Exchange rate to company base currency (1 for base currency).</summary>
    public decimal ExchangeRate { get; set; } = 1m;
    public decimal TaxableAmount { get; set; }
    public decimal Cgst { get; set; }
    public decimal Sgst { get; set; }
    public decimal Igst { get; set; }
    public decimal TotalAmount { get; set; }
    /// <summary>TDS section applied (supplier default unless overridden); null when no TDS applies.</summary>
    public Guid? TdsSectionId { get; set; }
    /// <summary>Set when TDS was deliberately not deducted although the supplier has a section; records why.</summary>
    public string? TdsWaiverReason { get; set; }
    /// <summary>Rate, base and amount fixed at posting (the year's aggregate is read under a supplier lock).</summary>
    public decimal TdsRate { get; set; }
    public decimal TdsBase { get; set; }
    public decimal TdsAmount { get; set; }
    public string? TdsNote { get; set; }
    public Guid? JournalId { get; set; }
    public List<SupplierInvoiceLine> Lines { get; set; } = [];
    /// <summary>What the supplier is owed after TDS (under Reverse Charge, GST is payable to the government instead of the supplier).</summary>
    public decimal PayableAmount => (IsReverseCharge ? TaxableAmount : TotalAmount) - TdsAmount;
}

public class SupplierInvoiceLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SupplierInvoiceId { get; set; }
    public int LineNo { get; set; }
    /// <summary>Set for PO-based lines (three-way match); null for direct expense lines.</summary>
    public Guid? GoodsReceiptLineId { get; set; }
    public Guid? PurchaseOrderLineId { get; set; }
    public Guid AccountId { get; set; }
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal Rate { get; set; }
    public decimal? PoRate { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal GstRate { get; set; }
    public decimal Cgst { get; set; }
    public decimal Sgst { get; set; }
    public decimal Igst { get; set; }
    /// <summary>GRNI amount cleared by this line when posted (recorded so cancellation restores it exactly).</summary>
    public decimal ClearedAmount { get; set; }
}

public class SupplierPayment : PurchaseDocument
{
    public Guid SupplierId { get; set; }
    public DateOnly PaymentDate { get; set; }
    /// <summary>Bank or cash ledger the money leaves from.</summary>
    public Guid PaidFromAccountId { get; set; }
    public decimal Amount { get; set; }
    public PaymentMode Mode { get; set; }
    public string? Reference { get; set; }
    public PaymentStatus Status { get; set; }
    public Guid? JournalId { get; set; }
    public List<PaymentAllocation> Allocations { get; set; } = [];
}

/// <summary>Part of a payment settled against one invoice. Only allocations of posted payments count.</summary>
public class PaymentAllocation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PaymentId { get; set; }
    public Guid SupplierInvoiceId { get; set; }
    public decimal Amount { get; set; }
}

public enum AdvanceAdjustmentStatus { Active, Reversed }

/// <summary>
/// Settles part of a posted payment's unallocated (advance) balance against a posted invoice of the same supplier, after both exist.
/// No journal: the payment and the invoice already sit on the supplier's payables sub-ledger; this only matches them. Rows are never
/// deleted; a mistaken adjustment is reversed with a reason, which re-opens both sides.
/// </summary>
public class SupplierAdvanceAdjustment : ICompanyOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid SupplierId { get; set; }
    public Guid PaymentId { get; set; }
    public Guid SupplierInvoiceId { get; set; }
    public decimal Amount { get; set; }
    public DateOnly AdjustmentDate { get; set; }
    public string? Note { get; set; }
    public AdvanceAdjustmentStatus Status { get; set; }
    public string? IdempotencyKey { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? ReversedBy { get; set; }
    public DateTimeOffset? ReversedAt { get; set; }
    public string? ReversalReason { get; set; }
}
