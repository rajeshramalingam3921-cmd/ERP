using Rajex.Domain.Common;

namespace Rajex.Domain.Sales;

public enum PickListStatus { Open, Picked, Cancelled }

/// <summary>
/// Warehouse pick list for a draft delivery challan: what to take from which bin. Once a delivery has a live pick list, the challan cannot be
/// edited and cannot be dispatched until every line has been picked in full. Pick lists are never deleted; a wrong one is cancelled.
/// </summary>
public class PickList : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid DeliveryId { get; set; }
    public Guid WarehouseId { get; set; }
    public string Number { get; set; } = "";
    public PickListStatus Status { get; set; }
    public DateTimeOffset? PickedAt { get; set; }
    public Guid? PickedBy { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public Guid? CancelledBy { get; set; }
    public string? CancelReason { get; set; }
    public string? IdempotencyKey { get; set; }
    public List<PickListLine> Lines { get; set; } = [];
}

public class PickListLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PickListId { get; set; }
    public Guid DeliveryLineId { get; set; }
    public int LineNo { get; set; }
    public Guid ItemId { get; set; }
    /// <summary>Suggested bin (the item's default bin in this warehouse), replaced by the bin actually picked from.</summary>
    public Guid? BinId { get; set; }
    public string? BatchNo { get; set; }
    /// <summary>Quantity on the challan line, in the challan's unit.</summary>
    public decimal RequiredQuantity { get; set; }
    public decimal PickedQuantity { get; set; }
}

/// <summary>A carton, pallet or bag packed for a draft delivery. Packages can be removed only while the delivery is a draft.</summary>
public class DeliveryPackage : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid DeliveryId { get; set; }
    public int PackageNo { get; set; }
    public string PackageType { get; set; } = "";
    public decimal GrossWeightKg { get; set; }
    public decimal? NetWeightKg { get; set; }
    public string? Dimensions { get; set; }
    public string? Marks { get; set; }
    public List<DeliveryPackageLine> Lines { get; set; } = [];
}

public class DeliveryPackageLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PackageId { get; set; }
    public Guid DeliveryLineId { get; set; }
    public decimal Quantity { get; set; }
}
