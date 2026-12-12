namespace Rajex.Domain.Purchasing;

/// <summary>Received (recorded, editable and comparable) → Selected (a draft purchase order was raised from it) / NotSelected / Cancelled.</summary>
public enum SupplierQuotationStatus { Received, Selected, NotSelected, Cancelled }

/// <summary>A supplier's price offer against an approved purchase requisition. Quotations post nothing to the ledger.</summary>
public class SupplierQuotation : PurchaseDocument
{
    public Guid SupplierId { get; set; }
    public Guid RequisitionId { get; set; }
    public DateOnly QuotationDate { get; set; }
    public DateOnly ValidUntil { get; set; }
    public string? SupplierReference { get; set; }
    public SupplierQuotationStatus Status { get; set; }
    public bool IsInterState { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public string? Terms { get; set; }
    /// <summary>The draft purchase order raised from this quotation when it was selected.</summary>
    public Guid? PurchaseOrderId { get; set; }
    public List<SupplierQuotationLine> Lines { get; set; } = [];
}

public class SupplierQuotationLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid QuotationId { get; set; }
    public int LineNo { get; set; }
    public Guid RequisitionLineId { get; set; }
    public Guid? ItemId { get; set; }
    public string Description { get; set; } = "";
    /// <summary>Expense or asset ledger for non-stock lines (stock items use their inventory ledger on the order).</summary>
    public Guid? AccountId { get; set; }
    public decimal Quantity { get; set; }
    public string Uom { get; set; } = "NOS";
    public decimal Rate { get; set; }
    public decimal GstRate { get; set; }
    public decimal TaxableAmount { get; set; }
    public decimal TaxAmount { get; set; }
    public int DeliveryDays { get; set; }
}
