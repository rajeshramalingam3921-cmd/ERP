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

public abstract class SalesDocument : Entity, IBranchDocument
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
    /// <summary>Item master entry. Stock items leave stock on dispatch and can be billed only from delivery challans.</summary>
    public Guid? ItemId { get; set; }
    public string Description { get; set; } = "";
    /// <summary>HSN (goods) or SAC (services) code printed on the tax invoice.</summary>
    public string? HsnCode { get; set; }
    /// <summary>Income ledger credited when invoiced.</summary>
    public Guid AccountId { get; set; }
    public decimal Quantity { get; set; }
    public string Uom { get; set; } = "NOS";
    /// <summary>Stock units per one <see cref="Uom"/> (1 unless the line uses an alternate unit of the item).</summary>
    public decimal UnitFactor { get; set; } = 1;
    public decimal Rate { get; set; }
    /// <summary>The rate includes GST; taxable value and tax are worked back from it (see SalesRules.Price).</summary>
    public bool PriceIncludesTax { get; set; }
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
    /// <summary>Sales contract line this order line releases quantity from.</summary>
    public Guid? ContractLineId { get; set; }
    public decimal DeliveredQuantity { get; set; }
    public decimal InvoicedQuantity { get; set; }
    /// <summary>Hard reservation (stock units) held for this line when the company reserves stock on approval.</summary>
    public decimal ReservedQuantity { get; set; }
}

/// <summary>Delivery challan: goods dispatched against a sales order. Stock items leave the warehouse at cost (Dr COGS / Cr Inventory).</summary>
public class Delivery : SalesDocument
{
    public Guid SalesOrderId { get; set; }
    /// <summary>Warehouse the goods are issued from. Required when the challan contains stock items.</summary>
    public Guid? WarehouseId { get; set; }
    /// <summary>Cost-of-goods-sold journal posted at dispatch (null when nothing of value left stock).</summary>
    public Guid? JournalId { get; set; }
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
    /// <summary>Optional batch to pick from; when empty, batches are picked first-expiry-first-out.</summary>
    public string? BatchNo { get; set; }
    /// <summary>Serial-tracked items: the in-stock serials dispatched, one per stock unit.</summary>
    public List<string> SerialNos { get; set; } = [];
    /// <summary>Cost of the goods issued, recorded at dispatch.</summary>
    public decimal CostValue { get; set; }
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
    /// <summary>Buyer's GSTIN and GST treatment as they stood when the invoice was made (for GST returns).</summary>
    public string? BuyerGstin { get; set; }
    public Rajex.Domain.Tax.CustomerGstTreatment BuyerGstTreatment { get; set; } = Rajex.Domain.Tax.CustomerGstTreatment.Unregistered;
    /// <summary>E-invoice registration (IRN) as returned by the authorised provider; never generated locally.</summary>
    public Rajex.Domain.Tax.EInvoiceStatus EInvoiceStatus { get; set; }
    public string? Irn { get; set; }
    public string? IrnAckNumber { get; set; }
    public DateTimeOffset? IrnAckDate { get; set; }
    public string? SignedQrCode { get; set; }
    public DateTimeOffset? IrnCancelledAt { get; set; }
    /// <summary>E-way bill as returned by the authorised provider.</summary>
    public Rajex.Domain.Tax.EwayBillStatus EwayBillStatus { get; set; }
    public string? EwayBillNumber { get; set; }
    public DateTimeOffset? EwayBillDate { get; set; }
    /// <summary>Tax Collected at Source (e.g. 206C(1H)), added to customer receivable and credited to TCS Payable.</summary>
    public string? TcsSection { get; set; }
    public decimal TcsRate { get; set; }
    public decimal TcsAmount { get; set; }
    /// <summary>Optional foreign currency code (null = company base currency INR).</summary>
    public string? CurrencyCode { get; set; }
    /// <summary>Exchange rate to company base currency (1 for base currency).</summary>
    public decimal ExchangeRate { get; set; } = 1m;
    public DateTimeOffset? EwayBillValidUntil { get; set; }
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
    /// <summary>TDS the customer deducted and will deposit for us (Dr TDS receivable); settles invoices with the cash.</summary>
    public decimal TdsAmount { get; set; }
    /// <summary>The customer's TDS section as stated by them (informational; claimed against Form 26AS).</summary>
    public string? TdsSection { get; set; }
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
    /// <summary>Sales returns of stock items: the warehouse the goods come back into.</summary>
    public Guid? WarehouseId { get; set; }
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
    public Guid? ItemId { get; set; }
    public Guid AccountId { get; set; }
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal Rate { get; set; }
    /// <summary>Copied from the invoice line: the note's rate includes GST like the invoice's did.</summary>
    public bool PriceIncludesTax { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal GstRate { get; set; }
    public decimal Cgst { get; set; }
    public decimal Sgst { get; set; }
    public decimal Igst { get; set; }
    /// <summary>Sales returns of stock items: cost put back into stock (the original dispatch cost).</summary>
    public decimal CostValue { get; set; }
    /// <summary>Sales returns of serial-tracked items: the serials coming back (they must have left on the invoiced delivery).</summary>
    public List<string> SerialNos { get; set; } = [];
}
