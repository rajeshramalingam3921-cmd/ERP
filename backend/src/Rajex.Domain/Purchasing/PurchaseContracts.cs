namespace Rajex.Domain.Purchasing;

/// <summary>Draft → PendingApproval → Active → Closed. Draft or pending contracts, and active ones with nothing released, can be Cancelled.</summary>
public enum PurchaseContractStatus { Draft, PendingApproval, Active, Closed, Cancelled }

/// <summary>
/// A framework agreement with a supplier: agreed rates and target quantities for a validity period. Purchase orders release
/// quantity against its lines at the contract rate; the contract itself posts nothing to the ledger.
/// </summary>
public class PurchaseContract : PurchaseDocument
{
    public Guid SupplierId { get; set; }
    public DateOnly ContractDate { get; set; }
    public DateOnly ValidFrom { get; set; }
    public DateOnly ValidTo { get; set; }
    public string? SupplierReference { get; set; }
    public PurchaseContractStatus Status { get; set; }
    public string? Terms { get; set; }
    /// <summary>Sum of quantity × rate over the lines (before GST).</summary>
    public decimal TotalValue { get; set; }
    public List<PurchaseContractLine> Lines { get; set; } = [];
}

public class PurchaseContractLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ContractId { get; set; }
    public int LineNo { get; set; }
    public Guid? ItemId { get; set; }
    public string Description { get; set; } = "";
    /// <summary>Expense or asset ledger for non-stock lines; stock items use their inventory ledger on the order.</summary>
    public Guid? AccountId { get; set; }
    public string Uom { get; set; } = "NOS";
    public decimal Quantity { get; set; }
    public decimal Rate { get; set; }
    public decimal GstRate { get; set; }
    /// <summary>Quantity placed on approved purchase orders against this line.</summary>
    public decimal ReleasedQuantity { get; set; }
}
