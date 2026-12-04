using Rajex.Domain.Common;
using Rajex.Domain.Purchasing;

namespace Rajex.Domain.Sales;

public enum QuotationStatus { Draft, Sent, Accepted, Lost, Cancelled }
public enum SalesOrderStatus { Draft, PendingApproval, Approved, Closed, Cancelled }
public enum DeliveryStatus { Draft, Dispatched, Delivered, Cancelled }
public enum SalesInvoiceStatus { Draft, PendingApproval, Posted, Cancelled }
public enum CustomerReceiptStatus { Draft, Posted, Cancelled }
public enum NoteKind { CreditNote, DebitNote }
public enum NoteReason { SalesReturn, PriceAdjustment, Discount, Deficiency, Other }
public enum NoteStatus { Draft, PendingApproval, Posted, Cancelled }

public abstract class SalesDocument : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid CustomerId { get; set; }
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

/// <summary>Priced line shared by quotations, orders and invoices: gross − discount = taxable; GST on taxable.</summary>
public abstract class PricedLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int LineNo { get; set; }
    public string Description { get; set; } = "";
    /// <summary>HSN (goods) or SAC (services) code printed on the tax invoice.</summary>
    public string? HsnCode { get; set; }
    /// <summary>Income ledger credited when invoiced.</summary>
    public Guid AccountId { get; set; }
    public decimal Quantity { get; set; }
    public string Uom { get; set; } = "NOS";
    public decimal Rate { get; set; }
    public decimal DiscountPercent { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal GstRate { get; set; }
    public decimal Cgst { get; set; }
    public decimal Sgst { get; set; }
    public decimal Igst { get; set; }
}

public abstract class PricedDocument : SalesDocument
{
    public Guid? SalespersonId { get; set; }
    /// <summary>GST state code of the place of supply (defaults to the customer's state).</summary>
    public string? PlaceOfSupply { get; set; }
    public bool IsInterState { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal Cgst { get; set; }
    public decimal Sgst { get; set; }
    public decimal Igst { get; set; }
    public decimal TotalAmount { get; set; }
}

public class SalesQuotation : PricedDocument
{
    public DateOnly QuoteDate { get; set; }
    public DateOnly? ValidUntil { get; set; }
    public QuotationStatus Status { get; set; }
    public string? Terms { get; set; }
    public string? LostReason { get; set; }
    public List<SalesQuotationLine> Lines { get; set; } = [];
}

public class SalesQuotationLine : PricedLine
{
    public Guid QuotationId { get; set; }
}

public class SalesOrder : PricedDocument
{
    public Guid? QuotationId { get; set; }
    public DateOnly OrderDate { get; set; }
    public DateOnly? ExpectedDeliveryDate { get; set; }
    public string? CustomerPoNumber { get; set; }
    public SalesOrderStatus Status { get; set; }
    public string? Terms { get; set; }
    /// <summary>Set when the order exceeded the customer's credit limit at submission; it then needs approval.</summary>
    public string? CreditHoldNote { get; set; }
    public List<SalesOrderLine> Lines { get; set; } = [];
}

public class SalesOrderLine : PricedLine
{
    public Guid SalesOrderId { get; set; }
    public Guid? QuotationLineId { get; set; }
    public decimal DeliveredQuantity { get; set; }
    public decimal InvoicedQuantity { get; set; }
}

/// <summary>Delivery challan: goods dispatched against a sales order. No ledger entry until inventory exists (Phase 4).</summary>
public class Delivery : SalesDocument
{
    public Guid SalesOrderId { get; set; }
    public DateOnly DeliveryDate { get; set; }
    public DeliveryStatus Status { get; set; }
    public string? ShippingAddress { get; set; }
    public string? Transporter { get; set; }
    public string? VehicleNumber { get; set; }
    /// <summary>LR / AWB / docket number.</summary>
    public string? TrackingNumber { get; set; }
    public DateTimeOffset? DispatchedAt { get; set; }
    public DateOnly? DeliveredOn { get; set; }
    public string? ReceivedBy { get; set; }
    public List<DeliveryLine> Lines { get; set; } = [];
}

public class DeliveryLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DeliveryId { get; set; }
    public Guid SalesOrderLineId { get; set; }
    public int LineNo { get; set; }
    public decimal Quantity { get; set; }
    public decimal InvoicedQuantity { get; set; }
}

public class SalesInvoice : PricedDocument
{
    public DateOnly InvoiceDate { get; set; }
    public DateOnly DueDate { get; set; }
    public string? CustomerPoNumber { get; set; }
    public string? BillingAddress { get; set; }
    public string? ShippingAddress { get; set; }
    public SalesInvoiceStatus Status { get; set; }
    public string? CreditHoldNote { get; set; }
    public Guid? JournalId { get; set; }
    public List<SalesInvoiceLine> Lines { get; set; } = [];
}

public class SalesInvoiceLine : PricedLine
{
    public Guid SalesInvoiceId { get; set; }
    public Guid? SalesOrderLineId { get; set; }
    public Guid? DeliveryLineId { get; set; }
}

public class CustomerReceipt : SalesDocument
{
    public DateOnly ReceiptDate { get; set; }
    /// <summary>Bank or cash ledger the money is deposited to.</summary>
    public Guid DepositAccountId { get; set; }
    public decimal Amount { get; set; }
    public PaymentMode Mode { get; set; }
    public string? Reference { get; set; }
    public CustomerReceiptStatus Status { get; set; }
    public Guid? JournalId { get; set; }
    public List<ReceiptAllocation> Allocations { get; set; } = [];
}

/// <summary>Part of a receipt settled against one invoice. Only allocations of posted receipts count.</summary>
public class ReceiptAllocation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ReceiptId { get; set; }
    public Guid SalesInvoiceId { get; set; }
    public decimal Amount { get; set; }
}

/// <summary>Credit note (reduces the invoice: return, price reduction) or debit note (adds to it) against a posted sales invoice.</summary>
public class CustomerNote : SalesDocument
{
    public NoteKind Kind { get; set; }
    public Guid SalesInvoiceId { get; set; }
    public DateOnly NoteDate { get; set; }
    public NoteReason Reason { get; set; }
    public string? ReasonText { get; set; }
    public NoteStatus Status { get; set; }
    public bool IsInterState { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal Cgst { get; set; }
    public decimal Sgst { get; set; }
    public decimal Igst { get; set; }
    public decimal TotalAmount { get; set; }
    public Guid? JournalId { get; set; }
    public List<CustomerNoteLine> Lines { get; set; } = [];
}

public class CustomerNoteLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid NoteId { get; set; }
    public int LineNo { get; set; }
    public Guid SalesInvoiceLineId { get; set; }
    public Guid AccountId { get; set; }
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal Rate { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal GstRate { get; set; }
    public decimal Cgst { get; set; }
    public decimal Sgst { get; set; }
    public decimal Igst { get; set; }
}
