using Rajex.Domain.Common;

namespace Rajex.Domain.Inventory;

/// <summary>Structured storage location (Zone / Aisle / Rack / Bin) inside a warehouse (SAP WM style).</summary>
public class WarehouseBin : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid WarehouseId { get; set; }
    public string Code { get; set; } = "";
    public string? Zone { get; set; }
    public string? Aisle { get; set; }
    public string? Rack { get; set; }
    public string? Bin { get; set; }
    public decimal? MaxCapacity { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
}

public enum BinMovementKind { Putaway, Transfer, Pick, Adjustment }

/// <summary>Current stock quantity of one item inside a specific warehouse bin.</summary>
public class BinStockBalance : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid WarehouseId { get; set; }
    public Guid BinId { get; set; }
    public Guid ItemId { get; set; }
    public decimal Quantity { get; set; }
}

/// <summary>Append-only ledger of bin-level putaway, bin-to-bin transfer, pick and adjustment movements.</summary>
public class BinStockMovement : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid WarehouseId { get; set; }
    public Guid ItemId { get; set; }
    public Guid? FromBinId { get; set; }
    public Guid? ToBinId { get; set; }
    public BinMovementKind Kind { get; set; }
    public decimal Quantity { get; set; }
    public DateOnly MovementDate { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
}
