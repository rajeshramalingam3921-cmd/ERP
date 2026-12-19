using Rajex.Domain.Common;

namespace Rajex.Domain.Inventory;

public enum AbcClass { A, B, C }
public enum CycleCountStatus { Open, Submitted, Cancelled }

/// <summary>
/// Cycle counting policy for one warehouse: items are ranked A/B/C by the value issued from the warehouse in the last 12 months
/// (A = first 80% of value, B = next 15%, C = the rest) and fall due for counting every DaysA/DaysB/DaysC days.
/// </summary>
public class CycleCountPlan : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid WarehouseId { get; set; }
    public int DaysA { get; set; } = 30;
    public int DaysB { get; set; } = 90;
    public int DaysC { get; set; } = 180;
    public bool IsActive { get; set; } = true;
}

/// <summary>
/// A count sheet: book quantities are captured when the sheet is created, counters enter what they find, and posting turns the
/// sheet into a Count stock adjustment (which goes through the normal approval and posting rules).
/// </summary>
public class CycleCount : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid WarehouseId { get; set; }
    public string? Number { get; set; }
    public DateOnly CountDate { get; set; }
    public CycleCountStatus Status { get; set; }
    /// <summary>Hide book quantities from counters until posting (blind count).</summary>
    public bool Blind { get; set; }
    public string? Notes { get; set; }
    public string? IdempotencyKey { get; set; }
    public Guid? AdjustmentId { get; set; }
    public List<CycleCountLine> Lines { get; set; } = [];
}

public class CycleCountLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CountId { get; set; }
    public int LineNo { get; set; }
    public Guid ItemId { get; set; }
    public AbcClass AbcClass { get; set; }
    /// <summary>Book quantity when the sheet was created (the adjustment re-reads it when posted).</summary>
    public decimal BookQuantity { get; set; }
    public decimal? CountedQuantity { get; set; }
    /// <summary>Only needed for a surplus of an item that has no stock to take a cost from.</summary>
    public decimal? UnitCost { get; set; }
    public string? Note { get; set; }
}
