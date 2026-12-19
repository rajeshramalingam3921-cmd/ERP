using Rajex.Domain.Common;

namespace Rajex.Domain.Manufacturing;

/// <summary>Why a work centre stood still. Recorded by people on confirmations; never generated.</summary>
public enum DowntimeReason { Breakdown, Changeover, MaterialShortage, QualityIssue, NoOperator, PlannedMaintenance, PowerFailure, Other }

/// <summary>A machine, line or group of people where operations are carried out.</summary>
public class WorkCentre : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid? BranchId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Machine plus labour cost per hour, used to value confirmed time in reports (not posted to the ledger).</summary>
    public decimal CostRatePerHour { get; set; }
    /// <summary>Hours the work centre is normally available per working day.</summary>
    public decimal CapacityHoursPerDay { get; set; } = 8m;
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
}

/// <summary>One step of a BOM's routing: where it is done and the standard time for it.</summary>
public class RoutingOperation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid BomId { get; set; }
    public int Sequence { get; set; }
    public Guid WorkCentreId { get; set; }
    public string Description { get; set; } = "";
    /// <summary>Once per production order.</summary>
    public decimal SetupMinutes { get; set; }
    /// <summary>Per unit of the BOM's finished item.</summary>
    public decimal RunMinutesPerUnit { get; set; }
}

/// <summary>
/// A shop-floor confirmation: what was produced, scrapped or sent for rework at one operation, and how long it took. Entered by a
/// person (or imported); this system has no machine connection. Confirmations are reporting records and do not move stock or post
/// journals: finished goods are received by completing the production order.
/// </summary>
public class ProductionConfirmation : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid ProductionOrderId { get; set; }
    public Guid? RoutingOperationId { get; set; }
    public int? OperationSequence { get; set; }
    public Guid WorkCentreId { get; set; }
    public DateOnly ConfirmationDate { get; set; }
    public string? Shift { get; set; }
    public string? Operator { get; set; }
    public decimal GoodQuantity { get; set; }
    public decimal ScrapQuantity { get; set; }
    public decimal ReworkQuantity { get; set; }
    public decimal SetupMinutes { get; set; }
    public decimal RunMinutes { get; set; }
    public decimal DowntimeMinutes { get; set; }
    public DowntimeReason? DowntimeReason { get; set; }
    public string? Notes { get; set; }
    public bool IsCancelled { get; set; }
    public string? CancelReason { get; set; }
    public string? IdempotencyKey { get; set; }
}
