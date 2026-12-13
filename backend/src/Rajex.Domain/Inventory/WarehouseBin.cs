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
