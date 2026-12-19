using Rajex.Domain.Common;

namespace Rajex.Domain.Inventory;

public enum ItemType { Stock, Service }
public enum ValuationMethod { WeightedAverage, Fifo }
public enum StockAdjustmentKind { Opening, Receipt, Issue, Count }
public enum StockAdjustmentStatus { Draft, PendingApproval, Posted, Cancelled }
/// <summary>Posted = one-step transfer done; InTransit = two-step transfer dispatched, waiting (partly) for receipt; Received = two-step closed.</summary>
public enum StockTransferStatus { Draft, Posted, Cancelled, InTransit, Received }
/// <summary>OneStep: stock leaves and arrives at once (no journal). TwoStep: dispatch to goods in transit, then receive (journals through the transit ledger).</summary>
public enum StockTransferMode { OneStep, TwoStep }

public class Unit : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    /// <summary>Short code printed on documents, e.g. NOS, KG, LTR.</summary>
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Whether quantities may have decimals (kilograms) or must be whole numbers (pieces).</summary>
    public bool AllowsFraction { get; set; }
    public bool IsActive { get; set; } = true;
}

public class ItemCategory : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

/// <summary>Item / product master. Stock items are tracked by warehouse; service items never hold stock.</summary>
public class Item : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    /// <summary>SKU: unique per company.</summary>
    public string Code { get; set; } = "";
    public string? Barcode { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public Guid? CategoryId { get; set; }
    public Guid UnitId { get; set; }
    public ItemType Type { get; set; }
    public string? HsnCode { get; set; }
    public decimal GstRate { get; set; }
    /// <summary>Default selling rate (before discount and GST).</summary>
    public decimal? SalesRate { get; set; }
    /// <summary>Default purchase rate.</summary>
    public decimal? PurchaseRate { get; set; }
    public bool TrackBatch { get; set; }
    /// <summary>Receipts of this item (purchase and production) land in quality stock until an inspection lot's usage decision releases them.</summary>
    public bool InspectionRequired { get; set; }
    public bool TrackExpiry { get; set; }
    /// <summary>Every unit carries a serial number (whole-number unit, not combined with batch tracking).</summary>
    public bool TrackSerial { get; set; }
    public decimal ReorderLevel { get; set; }
    public decimal ReorderQuantity { get; set; }
    /// <summary>Stock items: the inventory (asset) ledger that carries their value.</summary>
    public Guid? InventoryAccountId { get; set; }
    /// <summary>Stock items: the cost-of-goods-sold ledger debited when they are dispatched.</summary>
    public Guid? CogsAccountId { get; set; }
    /// <summary>Default income ledger on sales lines.</summary>
    public Guid? IncomeAccountId { get; set; }
    /// <summary>Service items: default expense ledger on purchase lines.</summary>
    public Guid? ExpenseAccountId { get; set; }
    /// <summary>Optional default storage bin for this item.</summary>
    public Guid? DefaultBinId { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Warehouse : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Address { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Running quantity and value of one item in one warehouse. Locked FOR UPDATE while stock moves.</summary>
public class StockBalance : ICompanyOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid ItemId { get; set; }
    public Guid WarehouseId { get; set; }
    public decimal Quantity { get; set; }
    public decimal Value { get; set; }
    /// <summary>Part of <see cref="Quantity"/> awaiting a quality usage decision. Valued and counted, but not available for use.</summary>
    public decimal QualityQuantity { get; set; }
    /// <summary>Part of <see cref="Quantity"/> rejected by quality: only a supplier return, a scrap adjustment or a quality release takes it out.</summary>
    public decimal BlockedQuantity { get; set; }
    public decimal UnrestrictedQuantity => Quantity - QualityQuantity - BlockedQuantity;
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Which part of a balance a movement used: free stock, quality-inspection stock or blocked (rejected) stock.</summary>
public enum StockUse { Unrestricted = 0, Quality = 1, Blocked = 2 }

/// <summary>Quantity on hand per batch (batch-tracked items only).</summary>
public class StockBatch : ICompanyOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid ItemId { get; set; }
    public Guid WarehouseId { get; set; }
    public string BatchNo { get; set; } = "";
    public DateOnly? ExpiryDate { get; set; }
    public decimal Quantity { get; set; }
}

/// <summary>FIFO cost layer created by an inward movement and consumed oldest first.</summary>
public class StockLayer : ICompanyOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid ItemId { get; set; }
    public Guid WarehouseId { get; set; }
    public Guid MovementId { get; set; }
    public DateOnly LayerDate { get; set; }
    public long Sequence { get; set; }
    public decimal Quantity { get; set; }
    public decimal Value { get; set; }
    public decimal RemainingQuantity { get; set; }
    public decimal RemainingValue { get; set; }
}

/// <summary>Part of a FIFO layer taken by an outward movement (lets a cancellation put it back exactly).</summary>
public class StockLayerConsumption
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid MovementId { get; set; }
    public Guid LayerId { get; set; }
    public decimal Quantity { get; set; }
    public decimal Value { get; set; }
}

/// <summary>
/// Inventory movement ledger. Append-only: every row names the source document that caused it, and a cancellation
/// appends an opposite row (ReversalOfId) instead of editing or deleting.
/// </summary>
public class StockMovement : ICompanyOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid ItemId { get; set; }
    public Guid WarehouseId { get; set; }
    /// <summary>Database-assigned posting order.</summary>
    public long Sequence { get; set; }
    public DateOnly MovementDate { get; set; }
    /// <summary>Signed: positive in, negative out.</summary>
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    /// <summary>Signed value, same sign as Quantity.</summary>
    public decimal Value { get; set; }
    public string? BatchNo { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public string SourceType { get; set; } = "";
    public Guid SourceId { get; set; }
    public Guid? SourceLineId { get; set; }
    public string? SourceNumber { get; set; }
    /// <summary>For returns: the delivery line the goods originally left on.</summary>
    public Guid? RelatedLineId { get; set; }
    public Guid? ReversalOfId { get; set; }
    /// <summary>The stock type the movement came from or went to; reversals use the same one.</summary>
    public StockUse Use { get; set; }
    public decimal BalanceQuantity { get; set; }
    public decimal BalanceValue { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
}

public class StockAdjustment : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid WarehouseId { get; set; }
    public string? Number { get; set; }
    public StockAdjustmentKind Kind { get; set; }
    public DateOnly AdjustmentDate { get; set; }
    public StockAdjustmentStatus Status { get; set; }
    /// <summary>Receipt/Issue: the ledger on the other side (e.g. samples, scrap). Opening and Count use system accounts.</summary>
    public Guid? OffsetAccountId { get; set; }
    /// <summary>Spares issued to (or returned from) a maintenance work order. Only on Issue and Receipt adjustments.</summary>
    public Guid? MaintenanceWorkOrderId { get; set; }
    public string Reason { get; set; } = "";
    public string? Notes { get; set; }
    public decimal TotalValue { get; set; }
    public Guid? JournalId { get; set; }
    public Guid? SubmittedBy { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? RejectionReason { get; set; }
    public string? IdempotencyKey { get; set; }
    public uint Version { get; set; }
    public List<StockAdjustmentLine> Lines { get; set; } = [];
}

public class StockAdjustmentLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AdjustmentId { get; set; }
    public int LineNo { get; set; }
    public Guid ItemId { get; set; }
    /// <summary>Opening/Receipt/Issue: quantity moved (positive). Count: the quantity physically counted.</summary>
    public decimal Quantity { get; set; }
    /// <summary>Inward lines: cost per unit. Count surplus falls back to the current average cost.</summary>
    public decimal? UnitCost { get; set; }
    public string? BatchNo { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    /// <summary>Serial-tracked items: one serial per unit moved (inward lines: new serials; issues: serials in stock).</summary>
    public List<string> SerialNos { get; set; } = [];
    /// <summary>Issue lines: write off blocked (quality-rejected) stock instead of free stock.</summary>
    public bool FromBlocked { get; set; }
    /// <summary>Count: book quantity when posted.</summary>
    public decimal? BookQuantity { get; set; }
    /// <summary>Signed quantity actually moved when posted.</summary>
    public decimal PostedQuantity { get; set; }
    /// <summary>Signed value actually moved when posted.</summary>
    public decimal PostedValue { get; set; }
}

/// <summary>
/// Moves stock between two warehouses at its carrying cost. Value stays in the same inventory ledger, so no journal is posted;
/// a transfer between branches therefore does not re-split the inventory balance by branch in the general ledger.
/// </summary>
public class StockTransfer : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public StockTransferMode Mode { get; set; }
    public Guid BranchId { get; set; }
    public Guid FromWarehouseId { get; set; }
    public Guid ToWarehouseId { get; set; }
    public string? Number { get; set; }
    public DateOnly TransferDate { get; set; }
    public StockTransferStatus Status { get; set; }
    public string? Notes { get; set; }
    public decimal TotalValue { get; set; }
    public Guid? PostedBy { get; set; }
    public DateTimeOffset? PostedAt { get; set; }
    /// <summary>Two-step: Dr goods in transit / Cr inventory, posted at dispatch in the source branch.</summary>
    public Guid? DispatchJournalId { get; set; }
    /// <summary>Two-step: quantity never received, written off by an approver (Dr adjustment ledger / Cr goods in transit).</summary>
    public Guid? ShortageJournalId { get; set; }
    public Guid? ShortageAccountId { get; set; }
    public decimal ShortageValue { get; set; }
    public string? ShortageReason { get; set; }
    public Guid? ShortageApprovedBy { get; set; }
    public DateTimeOffset? ShortageApprovedAt { get; set; }
    public string? IdempotencyKey { get; set; }
    public uint Version { get; set; }
    public List<StockTransferLine> Lines { get; set; } = [];
}

public class StockTransferLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TransferId { get; set; }
    public int LineNo { get; set; }
    public Guid ItemId { get; set; }
    public decimal Quantity { get; set; }
    public string? BatchNo { get; set; }
    public List<string> SerialNos { get; set; } = [];
    /// <summary>Value that left the source warehouse.</summary>
    public decimal PostedValue { get; set; }
    /// <summary>Two-step: quantity and value received at the destination so far.</summary>
    public decimal ReceivedQuantity { get; set; }
    public decimal ReceivedValue { get; set; }
    /// <summary>Two-step: quantity and value written off as lost in transit.</summary>
    public decimal ShortageQuantity { get; set; }
    public decimal ShortageValue { get; set; }
}
