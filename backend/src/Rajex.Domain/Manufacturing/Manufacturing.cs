using Rajex.Domain.Common;

namespace Rajex.Domain.Manufacturing;

public enum ProductionOrderStatus { Draft, PendingApproval, Released, InProgress, Completed, Cancelled }

/// <summary>Bill of Materials: raw-material components required to manufacture a finished stock item.</summary>
public class Bom : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid FinishedItemId { get; set; }
    /// <summary>Finished goods quantity produced by one standard batch of this BOM.</summary>
    public decimal OutputQuantity { get; set; } = 1m;
    public string Uom { get; set; } = "NOS";
    /// <summary>Optional standard overhead per BOM output batch.</summary>
    public decimal StandardOverhead { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
    /// <summary>Product version: starts at 1 and goes up each time the components or output quantity change. Earlier versions are kept as BOM revisions.</summary>
    public int Revision { get; set; } = 1;
    /// <summary>When set, components and output quantity change only through an approved engineering change.</summary>
    public bool ChangeControlled { get; set; }
    public List<BomLine> Lines { get; set; } = [];
}

public class BomLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid BomId { get; set; }
    public int LineNo { get; set; }
    public Guid ComponentItemId { get; set; }
    /// <summary>Component stock-unit quantity required per Bom.OutputQuantity.</summary>
    public decimal Quantity { get; set; }
    /// <summary>Expected process scrap percentage (0–99.99) added on top of net quantity.</summary>
    public decimal ScrapPercent { get; set; }
    public string? Notes { get; set; }
}

/// <summary>
/// Production / Work Order: issues raw materials into Work-in-Progress (Dr 1148 WIP / Cr Inventory),
/// then receives finished goods into stock (Dr FG Inventory / Cr 1148 WIP + Overhead).
/// </summary>
public class ProductionOrder : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string? Number { get; set; }
    public Guid BomId { get; set; }
    public Guid FinishedItemId { get; set; }
    /// <summary>Warehouse from which raw materials are consumed.</summary>
    public Guid SourceWarehouseId { get; set; }
    /// <summary>Warehouse into which finished goods are received.</summary>
    public Guid TargetWarehouseId { get; set; }
    public DateOnly OrderDate { get; set; }
    public DateOnly? PlannedDate { get; set; }
    public DateOnly? CompletedDate { get; set; }
    public decimal PlannedQuantity { get; set; }
    public decimal CompletedQuantity { get; set; }
    public decimal ScrapQuantity { get; set; }
    /// <summary>Actual manufacturing overhead absorbed into finished-goods cost (credited to OverheadAccountId).</summary>
    public decimal OverheadCost { get; set; }
    public Guid? OverheadAccountId { get; set; }
    /// <summary>Actual raw-material cost issued from StockEngine.</summary>
    public decimal ActualMaterialCost { get; set; }
    public decimal TotalProductionCost { get; set; }
    public string? FinishedBatchNo { get; set; }
    public DateOnly? FinishedExpiryDate { get; set; }
    public List<string> FinishedSerialNos { get; set; } = [];
    public ProductionOrderStatus Status { get; set; }
    /// <summary>A released or in-progress order put on hold: no material issue, completion or shop-floor confirmation until resumed.</summary>
    public bool OnHold { get; set; }
    public string? HoldReason { get; set; }
    public DateTimeOffset? HeldAt { get; set; }
    public Guid? HeldBy { get; set; }
    /// <summary>How many times the planned date was moved (each move is audited with the old and new date and the reason).</summary>
    public int RescheduleCount { get; set; }
    /// <summary>Completed with backflush: components were issued automatically at completion for the quantity produced plus scrap.</summary>
    public bool Backflushed { get; set; }
    /// <summary>Set when an approval chain has to agree to the release; an order without one is released by its preparer.</summary>
    public Guid? SubmittedBy { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? RejectionReason { get; set; }
    /// <summary>Components at their cost on the day of submission, plus overhead: the amount the chain and the approval limit are checked against.</summary>
    public decimal? PlannedCost { get; set; }
    public Guid? IssueJournalId { get; set; }
    public Guid? CompletionJournalId { get; set; }
    public string? Notes { get; set; }
    public string? IdempotencyKey { get; set; }
    public uint Version { get; set; }
    public List<ProductionOrderComponent> Components { get; set; } = [];
}

public class ProductionOrderComponent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProductionOrderId { get; set; }
    public int LineNo { get; set; }
    public Guid ComponentItemId { get; set; }
    public decimal PlannedQuantity { get; set; }
    public decimal IssuedQuantity { get; set; }
    public string? BatchNo { get; set; }
    public List<string> SerialNos { get; set; } = [];
    public decimal ActualCost { get; set; }
}

public enum StandardCostStatus { Draft, Released, Cancelled }
public enum StandardCostSource { RollUp, Manual }
public enum StandardCostLineKind { Material, Operation, Overhead }

/// <summary>
/// A standard (planned) unit cost for an item from a date: a benchmark for price and production variances. It does not change how stock is
/// valued (that stays at moving average). Prepared by one user — rolled up from the BOM and routing or entered by hand — and released by
/// another; the released standard with the latest effective date on or before a day is the one that applies that day.
/// </summary>
public class StandardCost : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid ItemId { get; set; }
    public Guid? BomId { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public StandardCostStatus Status { get; set; }
    public StandardCostSource Source { get; set; }
    /// <summary>Batch size the setup time is spread over (roll-up only).</summary>
    public decimal LotSize { get; set; } = 1m;
    public decimal MaterialCost { get; set; }
    public decimal ConversionCost { get; set; }
    public decimal OverheadCost { get; set; }
    /// <summary>Per stock unit of the item.</summary>
    public decimal TotalCost { get; set; }
    public string? Notes { get; set; }
    public Guid? ReleasedBy { get; set; }
    public DateTimeOffset? ReleasedAt { get; set; }
    public List<StandardCostLine> Lines { get; set; } = [];
}

/// <summary>One element of a rolled-up standard: a component (quantity per unit × unit cost, with where that cost came from), an operation
/// (minutes per unit × work-centre rate) or the BOM's overhead.</summary>
public class StandardCostLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid StandardCostId { get; set; }
    public int LineNo { get; set; }
    public StandardCostLineKind Kind { get; set; }
    public Guid? ComponentItemId { get; set; }
    public Guid? WorkCentreId { get; set; }
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal Amount { get; set; }
    /// <summary>Standard, RollUp, MovingAverage, LastReceipt, Rate or None (no cost found — blocks release).</summary>
    public string CostSource { get; set; } = "";
}
