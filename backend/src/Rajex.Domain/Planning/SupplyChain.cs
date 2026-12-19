using Rajex.Domain.Common;

namespace Rajex.Domain.Planning;

public enum SafetyStockMethod { Fixed, DaysOfDemand }

/// <summary>
/// Planning parameters of a stock item: the planned purchase lead time and the safety-stock policy. The reorder point is
/// average daily demand × lead time + safety stock; applying it writes the item's reorder level, which the low-stock alerts use.
/// </summary>
public class ItemPlanningProfile : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid ItemId { get; set; }
    public int LeadTimeDays { get; set; }
    public SafetyStockMethod SafetyMethod { get; set; }
    /// <summary>Safety stock in stock units, for the Fixed method.</summary>
    public decimal SafetyQuantity { get; set; }
    /// <summary>Days of average demand held as safety stock, for the DaysOfDemand method.</summary>
    public int SafetyDays { get; set; }
    public string? Notes { get; set; }
}
