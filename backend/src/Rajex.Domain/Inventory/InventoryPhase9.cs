using Rajex.Domain.Common;

namespace Rajex.Domain.Inventory;

/// <summary>InStock: in a warehouse. InTransit: dispatched on a two-step transfer. Out: issued, delivered, or its receipt was reversed.</summary>
public enum SerialStatus { InStock, InTransit, Out }
public enum LandedCostBasis { Value, Quantity }
public enum LandedCostStatus { Draft, Posted, Cancelled }
public enum LandedCostChargeKind { Freight, Duty, Insurance, Other }

/// <summary>
/// An alternate unit an item can be bought or sold in. One alternate unit = <see cref="Factor"/> stock units (1 BOX = 12 NOS).
/// Document lines copy the factor when they are created, so later changes here never alter existing documents.
/// </summary>
public class ItemUnit : ICompanyOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid ItemId { get; set; }
    public Guid UnitId { get; set; }
    public decimal Factor { get; set; }
}

/// <summary>One serial-numbered unit of an item. Unique per item within a company; its history is the movements it is linked to.</summary>
public class SerialNumber : ICompanyOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid ItemId { get; set; }
    public string SerialNo { get; set; } = "";
    public SerialStatus Status { get; set; }
    /// <summary>Warehouse holding it (InStock), or the warehouse it left (InTransit / Out).</summary>
    public Guid? WarehouseId { get; set; }
    public Guid? LastMovementId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Which serials a stock movement moved (append-only, like the movements).</summary>
public class StockMovementSerial
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid MovementId { get; set; }
    public Guid SerialId { get; set; }
}

/// <summary>Receipt of (part of) a two-step transfer at the destination warehouse.</summary>
public class StockTransferReceipt : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid TransferId { get; set; }
    /// <summary>Branch of the destination warehouse.</summary>
    public Guid BranchId { get; set; }
    public DateOnly ReceiptDate { get; set; }
    public decimal TotalValue { get; set; }
    /// <summary>Dr inventory / Cr goods in transit, posted in the destination branch.</summary>
    public Guid? JournalId { get; set; }
    public string? Notes { get; set; }
    public string? IdempotencyKey { get; set; }
    public List<StockTransferReceiptLine> Lines { get; set; } = [];
}

public class StockTransferReceiptLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ReceiptId { get; set; }
    public Guid TransferLineId { get; set; }
    public decimal Quantity { get; set; }
    public decimal Value { get; set; }
    public List<string> SerialNos { get; set; } = [];
}

/// <summary>
/// Landed-cost voucher: freight, duty, insurance and similar charges apportioned over the stock lines of posted goods receipts.
/// The share of quantities still on hand raises their stock value; the share of quantities already issued goes to cost of goods sold.
/// Posting: Dr inventory (on-hand share) and Dr COGS (issued share) / Cr the charge clearing ledger. Cancelling reverses both.
/// </summary>
public class LandedCostVoucher : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string? Number { get; set; }
    public DateOnly VoucherDate { get; set; }
    public LandedCostStatus Status { get; set; }
    public LandedCostBasis Basis { get; set; }
    /// <summary>Ledger credited: where the charge was first booked (e.g. the landed-cost clearing ledger debited by the freight bill).</summary>
    public Guid ChargeAccountId { get; set; }
    /// <summary>Optional: the posted supplier invoice (freight/duty bill) the charges come from.</summary>
    public Guid? SupplierInvoiceId { get; set; }
    public string? Notes { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal CapitalisedAmount { get; set; }
    public decimal ExpensedAmount { get; set; }
    public Guid? JournalId { get; set; }
    public Guid? PostedBy { get; set; }
    public DateTimeOffset? PostedAt { get; set; }
    public string? CancelReason { get; set; }
    public string? IdempotencyKey { get; set; }
    public uint Version { get; set; }
    public List<LandedCostCharge> Charges { get; set; } = [];
    public List<LandedCostReceipt> Receipts { get; set; } = [];
    public List<LandedCostAllocation> Allocations { get; set; } = [];
}

public class LandedCostCharge
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid VoucherId { get; set; }
    public int LineNo { get; set; }
    public LandedCostChargeKind Kind { get; set; }
    public string Description { get; set; } = "";
    public decimal Amount { get; set; }
}

public class LandedCostReceipt
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid VoucherId { get; set; }
    public Guid GoodsReceiptId { get; set; }
}

/// <summary>The voucher's share for one goods-receipt stock line, fixed at posting.</summary>
public class LandedCostAllocation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid VoucherId { get; set; }
    public Guid GoodsReceiptLineId { get; set; }
    public Guid ItemId { get; set; }
    public Guid WarehouseId { get; set; }
    /// <summary>Quantity received on the line, in stock units.</summary>
    public decimal ReceivedQuantity { get; set; }
    /// <summary>Line amount (value basis) or stock quantity (quantity basis).</summary>
    public decimal BasisAmount { get; set; }
    public decimal Amount { get; set; }
    /// <summary>Part of the received quantity still on hand when posted.</summary>
    public decimal OnHandQuantity { get; set; }
    public decimal CapitalisedAmount { get; set; }
    public decimal ExpensedAmount { get; set; }
    /// <summary>Zero-quantity revaluation movement that carried the capitalised amount into stock.</summary>
    public Guid? MovementId { get; set; }
}
