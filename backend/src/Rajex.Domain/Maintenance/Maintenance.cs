using Rajex.Domain.Common;

namespace Rajex.Domain.Maintenance;

public enum EquipmentCriticality { Low, Medium, High }
public enum MaintenanceType { Preventive, Breakdown, Corrective }
public enum MaintenancePriority { Low, Normal, High, Urgent }
public enum MaintenanceStatus { Open, InProgress, Completed, Cancelled }

/// <summary>A machine or installation that is maintained. May point to its work centre and its fixed-asset record.</summary>
public class Equipment : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid? WorkCentreId { get; set; }
    public Guid? FixedAssetId { get; set; }
    public string? Location { get; set; }
    public string? Manufacturer { get; set; }
    public string? Model { get; set; }
    public string? SerialNo { get; set; }
    public DateOnly? InstalledOn { get; set; }
    public EquipmentCriticality Criticality { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
}

/// <summary>Preventive maintenance at a fixed interval in days. Due work orders are generated from it.</summary>
public class MaintenancePlan : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid EquipmentId { get; set; }
    public string Name { get; set; } = "";
    public int IntervalDays { get; set; }
    public string? Tasks { get; set; }
    /// <summary>Completion date of the last preventive work order for this plan (or the start date given when the plan was set up).</summary>
    public DateOnly? LastDoneDate { get; set; }
    public bool IsActive { get; set; } = true;
}

public class MaintenanceWorkOrder : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string? Number { get; set; }
    public Guid EquipmentId { get; set; }
    public Guid? PlanId { get; set; }
    public MaintenanceType Type { get; set; }
    public MaintenancePriority Priority { get; set; }
    public string Description { get; set; } = "";
    public MaintenanceStatus Status { get; set; }
    public DateOnly PlannedDate { get; set; }
    /// <summary>For breakdowns: when the equipment stopped.</summary>
    public DateTimeOffset? BreakdownAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public DateOnly? CompletedDate { get; set; }
    public decimal DowntimeMinutes { get; set; }
    public decimal LabourHours { get; set; }
    /// <summary>Spares and outside service cost noted for reporting; spares are issued from stock with a stock issue, which carries the accounting.</summary>
    public decimal PartsCost { get; set; }
    public string? WorkDone { get; set; }
    public string? AssignedTo { get; set; }
    public string? CancelReason { get; set; }
    /// <summary>Draft (then approved and posted) journal carrying the outside parts / services and labour cost to the ledger; spares post through their stock issues.</summary>
    public Guid? CostJournalId { get; set; }
    public string? IdempotencyKey { get; set; }
}
