using Rajex.Domain.Common;

namespace Rajex.Domain.Inventory;

public enum MaterialReservationSource { ProductionOrder, MaintenanceWorkOrder }
public enum MaterialReservationStatus { Open, Closed }

/// <summary>
/// Hard reservation of an item's free stock in a branch for a production order or maintenance work order (company setting
/// <c>HardStockReservations</c>, the same as for sales orders). Sales orders, other orders and work orders cannot take stock reserved here;
/// issuing to the order consumes its reservation, and completing or cancelling the order closes what is left.
/// </summary>
public class MaterialReservation : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid ItemId { get; set; }
    public MaterialReservationSource SourceType { get; set; }
    public Guid SourceId { get; set; }
    public string? SourceNumber { get; set; }
    public DateOnly? RequiredDate { get; set; }
    /// <summary>Stock-unit quantity the order asked for in total (planned components, or the spares the work order needs).</summary>
    public decimal RequestedQuantity { get; set; }
    /// <summary>Stock-unit quantity reserved in total (including what has since been issued).</summary>
    public decimal Quantity { get; set; }
    public decimal IssuedQuantity { get; set; }
    public MaterialReservationStatus Status { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public string? CloseReason { get; set; }
    public uint Version { get; set; }
}
